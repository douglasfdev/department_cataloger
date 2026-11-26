using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL.Repositories;

/// <summary>
/// Computes AI classification metrics from committed contacts and operational occurrences.
/// </summary>
public sealed class AiMetricsQueryRepository : IAiMetricsQuery
{
    private readonly CatalogDbContext _dbContext;

    public AiMetricsQueryRepository(CatalogDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<AiClassificationMetrics> GetAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        // Get contacts that were classified in the time window
        // We'll use OperationalOccurrences with Kind=ApplyCompleted (successful classification)
        // and also contacts with ClassifiedAt in range
        
        var classifiedOccurrences = await _dbContext.OperationalOccurrences
            .AsNoTracking()
            .Where(x => x.Stage == OperationalStage.Classify
                        && x.Kind == OperationalKind.ApplyCompleted
                        && x.OccurredAt >= from && x.OccurredAt < to)
            .Select(x => new { x.ContactId, x.OccurredAt, x.SafeReasonCode, x.DurationSeconds })
            .ToListAsync(ct);

        var contactIds = classifiedOccurrences.Select(x => x.ContactId).Distinct().ToList();

        // Get contact details with AI analysis
        var contacts = await _dbContext.Contacts
            .AsNoTracking()
            .Where(c => contactIds.Contains(c.Id))
            .Select(c => new
            {
                c.Id,
                c.CategoryCode,
                c.DepartmentId,
                c.ClassifiedAt,
                c.CatalogVersion,
                c.AiAnalysisJson,
                c.Status,
                c.Priority
            })
            .ToListAsync(ct);

        // Get department names
        var departmentIds = contacts.Where(c => c.DepartmentId != null).Select(c => c.DepartmentId!.Value).Distinct().ToList();
        var departments = await _dbContext.Departments
            .AsNoTracking()
            .Where(d => departmentIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.Code, ct);

        // Parse AI analysis for each contact
        var parsedResults = new List<(Guid ContactId, AiClassificationResult? Result, DateTime? ClassifiedAt, string? DepartmentCode, string? CatalogVersion, string? CategoryCode)>();
        
        foreach (var c in contacts)
        {
            var result = AiClassificationResult.TryParse(c.AiAnalysisJson);
            var deptCode = c.DepartmentId.HasValue && departments.TryGetValue(c.DepartmentId.Value, out var dc) ? dc : null;
            parsedResults.Add((c.Id, result, c.ClassifiedAt, deptCode, c.CatalogVersion, c.CategoryCode));
        }

        // Compute metrics
        var totalContacts = await _dbContext.Contacts
            .AsNoTracking()
            .CountAsync(c => c.ReceivedAt >= from && c.ReceivedAt < to, ct);

        var classifiedContacts = parsedResults.Count;
        var autoRouted = parsedResults.Count(x => x.Result?.NeedsReview == false);
        var reviewContacts = parsedResults.Count(x => x.Result?.NeedsReview == true);
        var catalogGap = parsedResults.Count(x => x.Result?.ReasonCode == "catalog_gap");

        // By department
        var byDept = parsedResults
            .Where(x => x.DepartmentCode != null)
            .GroupBy(x => x.DepartmentCode!)
            .ToDictionary(g => g.Key, g => (long)g.Count());

        var autoByDept = parsedResults
            .Where(x => x.Result?.NeedsReview == false && x.DepartmentCode != null)
            .GroupBy(x => x.DepartmentCode!)
            .ToDictionary(g => g.Key, g => (long)g.Count());

        var reviewByDept = parsedResults
            .Where(x => x.Result?.NeedsReview == true && x.DepartmentCode != null)
            .GroupBy(x => x.DepartmentCode!)
            .ToDictionary(g => g.Key, g => (long)g.Count());

        // Reason code breakdown
        var reasonBreakdown = parsedResults
            .Where(x => x.Result != null)
            .GroupBy(x => x.Result!.ReasonCode)
            .ToDictionary(g => g.Key, g => (long)g.Count());

        // Confidence distribution
        var confidences = parsedResults
            .Where(x => x.Result != null)
            .Select(x => x.Result!.Confidence)
            .ToList();

        var confDist = new ConfidenceDistribution(
            confidences.Count(c => c < 0.5),
            confidences.Count(c => c >= 0.5 && c < 0.65),
            confidences.Count(c => c >= 0.65 && c < 0.8),
            confidences.Count(c => c >= 0.8 && c < 0.9),
            confidences.Count(c => c >= 0.9)
        );

        // Average classification time
        var durations = classifiedOccurrences
            .Where(x => x.DurationSeconds.HasValue)
            .Select(x => (double)x.DurationSeconds!.Value)
            .ToList();
        var avgTime = durations.Count > 0 ? durations.Average() : 0d;

        // By catalog version
        var byCatalogVersion = parsedResults
            .Where(x => x.CatalogVersion != null)
            .GroupBy(x => x.CatalogVersion!)
            .ToDictionary(g => g.Key, g => (long)g.Count());

        return new AiClassificationMetrics(
            from, to,
            totalContacts,
            classifiedContacts,
            autoRouted,
            reviewContacts,
            catalogGap,
            byDept,
            autoByDept,
            reviewByDept,
            reasonBreakdown,
            confDist,
            avgTime,
            byCatalogVersion);
    }
}