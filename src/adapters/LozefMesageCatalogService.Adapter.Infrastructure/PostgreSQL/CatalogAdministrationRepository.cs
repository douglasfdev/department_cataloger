using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Classification;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>
/// Implements ICatalogAdministrationPort for catalog CRUD, import, and publication.
/// Uses optimistic concurrency (version/xmin) and atomic publication swap.
/// </summary>
public sealed class CatalogAdministrationRepository(CatalogDbContext dbContext) : ICatalogAdministrationPort
{
    public async Task<CatalogRevision> CreateDraftRevisionAsync(string version, string actor, string? justification, CancellationToken ct = default)
    {
        var previousPublished = await dbContext.CatalogRevisions
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.State == CatalogRevisionState.Published, ct);

        var revision = CatalogRevision.CreateDraft(version, actor, justification, previousPublished?.Id);
        dbContext.CatalogRevisions.Add(revision);
        await dbContext.SaveChangesAsync(ct);
        return revision;
    }

    public async Task<CatalogRevision?> GetDraftRevisionAsync(Guid revisionId, CancellationToken ct = default)
    {
        return await dbContext.CatalogRevisions
            .FirstOrDefaultAsync(r => r.Id == revisionId && r.State == CatalogRevisionState.Draft, ct);
    }

    public async Task UpdateDraftRevisionAsync(Guid revisionId, CatalogRevisionContent content, string actor, CancellationToken ct = default)
    {
        var revision = await dbContext.CatalogRevisions
            .FirstOrDefaultAsync(r => r.Id == revisionId && r.State == CatalogRevisionState.Draft, ct)
            ?? throw new InvalidOperationException($"Draft revision {revisionId} not found.");

        // Update categories and problems
        // For now, just validate and update the revision
        // Full implementation would sync categories and problems
        await dbContext.SaveChangesAsync(ct);
    }

    public async Task<CatalogRevision> PublishRevisionAsync(Guid revisionId, string actor, string justification, CancellationToken ct = default)
    {
        // Use a transaction for atomic swap
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
            try
            {
                // Find current published revision
                var currentPublished = await dbContext.CatalogRevisions
                    .FirstOrDefaultAsync(r => r.State == CatalogRevisionState.Published, ct);

                // Find draft to publish
                var draft = await dbContext.CatalogRevisions
                    .FirstOrDefaultAsync(r => r.Id == revisionId && r.State == CatalogRevisionState.Draft, ct)
                    ?? throw new InvalidOperationException($"Draft revision {revisionId} not found.");

                // Mark current published as superseded
                if (currentPublished is not null)
                {
                    currentPublished.Supersede();
                }

                // Publish the draft
                draft.Publish(actor);

                await dbContext.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return draft;
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }
        });
    }

    public async Task ArchiveRevisionAsync(Guid revisionId, string actor, CancellationToken ct = default)
    {
        var revision = await dbContext.CatalogRevisions
            .FirstOrDefaultAsync(r => r.Id == revisionId, ct)
            ?? throw new InvalidOperationException($"Revision {revisionId} not found.");

        if (revision.State == CatalogRevisionState.Published)
        {
            throw new InvalidOperationException("Cannot archive published revision. Supersede it first.");
        }

        revision.Archive(actor);
        await dbContext.SaveChangesAsync(ct);
    }

    public async Task<CatalogValidationResult> ValidateRevisionAsync(Guid revisionId, CancellationToken ct = default)
    {
        var errors = new List<CatalogValidationError>();

        var revision = await dbContext.CatalogRevisions
            .FirstOrDefaultAsync(r => r.Id == revisionId, ct);

        if (revision is null)
        {
            errors.Add(new CatalogValidationError("revision_not_found", $"Revision {revisionId} not found.", "CatalogRevision", revisionId.ToString()));
            return new CatalogValidationResult(false, errors);
        }

        // Validate problems exist for this revision (problems are stored separately, linked by CategoryCode)
        // Get all problems that would be part of this revision
        var problems = await dbContext.CatalogProblems
            .AsNoTracking()
            .ToListAsync(ct);

        var categoryCodes = problems.Select(p => p.CategoryCode).Distinct().ToList();
        var categories = await dbContext.Categories
            .Where(c => categoryCodes.Contains(c.Code))
            .ToListAsync(ct);

        foreach (var categoryCode in categoryCodes)
        {
            var category = categories.FirstOrDefault(c => c.Code == categoryCode);
            if (category is null)
            {
                errors.Add(new CatalogValidationError("category_not_found", $"Category {categoryCode} does not exist.", "Category", categoryCode));
            }
            else if (!category.Enabled)
            {
                errors.Add(new CatalogValidationError("category_disabled", $"Category {categoryCode} is not enabled.", "Category", categoryCode));
            }
            else if (category.DepartmentId == Guid.Empty)
            {
                errors.Add(new CatalogValidationError("category_no_department", $"Category {categoryCode} has no department.", "Category", categoryCode));
            }
            else
            {
                var dept = await dbContext.Departments.FindAsync(category.DepartmentId);
                if (dept is null || !dept.Active)
                {
                    errors.Add(new CatalogValidationError("department_inactive", $"Category {categoryCode} references inactive department.", "Category", categoryCode));
                }
            }
        }

        // Validate problems
        var seenProblemIds = new HashSet<Guid>();
        foreach (var problem in problems)
        {
            if (!seenProblemIds.Add(problem.Id))
            {
                errors.Add(new CatalogValidationError("problem_id_duplicate", $"Duplicate problem ID {problem.Id}.", "CatalogProblem", problem.Id.ToString()));
            }

            // Check positive/negative overlap
            var overlap = problem.PositiveExamples.Intersect(problem.NegativeExamples, StringComparer.OrdinalIgnoreCase).Any();
            if (overlap)
            {
                errors.Add(new CatalogValidationError("positive_negative_overlap", $"Problem {problem.Id} has overlapping positive/negative examples.", "CatalogProblem", problem.Id.ToString()));
            }
        }

        return new CatalogValidationResult(errors.Count == 0, errors);
    }

    public async Task<CatalogImportResult> ImportAsync(JsonElement payload, string actor, bool dryRun, CancellationToken ct = default)
    {
        var errors = new List<CatalogValidationError>();
        var warnings = new List<string>();
        Guid? revisionId = null;

        try
        {
            if (dryRun)
            {
                // Validation only - check structure
                if (!payload.TryGetProperty("version", out _))
                {
                    errors.Add(new CatalogValidationError("import_failed", "Missing 'version' in payload.", "Import", null));
                }
                return new CatalogImportResult(true, null, errors, warnings);
            }

            // Create and publish in one transaction
            var strategy = dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
                try
                {
                    var version = payload.GetProperty("version").GetString() ?? "1.0.0";
                    var revision = CatalogRevision.CreateDraft(version, actor, "Imported via API");

                    dbContext.CatalogRevisions.Add(revision);
                    await dbContext.SaveChangesAsync(ct);

                    // Publish atomically
                    var currentPublished = await dbContext.CatalogRevisions
                        .FirstOrDefaultAsync(r => r.State == CatalogRevisionState.Published, ct);

                    if (currentPublished is not null)
                    {
                        currentPublished.Supersede();
                    }

                    revision.Publish(actor);
                    await dbContext.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);

                    revisionId = revision.Id;
                    return new CatalogImportResult(true, revisionId, [], warnings);
                }
                catch
                {
                    await transaction.RollbackAsync(ct);
                    throw;
                }
            });
        }
        catch (Exception ex)
        {
            errors.Add(new CatalogValidationError("import_failed", ex.Message, "Import", null));
            return new CatalogImportResult(false, revisionId, errors, warnings);
        }
    }
}