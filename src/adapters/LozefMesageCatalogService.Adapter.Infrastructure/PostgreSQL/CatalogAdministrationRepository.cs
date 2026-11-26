using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Common;
using LozefMessageCatalogService.Core.Domain.Departments;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>Draft content is validated before persistence; published content is frozen by revision.</summary>
public sealed class CatalogAdministrationRepository(
    CatalogDbContext dbContext,
    CatalogCandidateRepository candidateRepository) : ICatalogAdministrationPort
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<CatalogRevision> CreateDraftRevisionAsync(string version, string actor, string? justification, CancellationToken ct = default)
    {
        var previous = await dbContext.CatalogRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.State == CatalogRevisionState.Published, ct);
        var revision = CatalogRevision.CreateDraft(version, actor, justification, previous?.Id);
        dbContext.CatalogRevisions.Add(revision);
        dbContext.CatalogDraftContents.Add(new CatalogDraftContentRow
        {
            RevisionId = revision.Id, PayloadJson = Serialize(new CatalogRevisionContent([], [])), Version = 1
        });
        Audit(revision, "DraftCreated", actor, null, "{}", justification);
        await dbContext.SaveChangesAsync(ct);
        return revision;
    }

    public Task<CatalogRevision?> GetDraftRevisionAsync(Guid revisionId, CancellationToken ct = default) =>
        dbContext.CatalogRevisions.FirstOrDefaultAsync(r => r.Id == revisionId && r.State == CatalogRevisionState.Draft, ct);

    public async Task UpdateDraftRevisionAsync(Guid revisionId, CatalogRevisionContent content, string actor, CancellationToken ct = default)
    {
        var revision = await RequireDraft(revisionId, ct);
        var before = await GetDraftContent(revisionId, ct);
        var errors = await ValidateContent(content, ct);
        if (errors.Count > 0) throw new InvalidOperationException(string.Join("; ", errors.Select(e => e.Message)));

        var row = await dbContext.CatalogDraftContents.FirstOrDefaultAsync(x => x.RevisionId == revisionId, ct)
            ?? throw new InvalidOperationException("Draft content not found.");
        row.PayloadJson = Serialize(content);
        revision.TouchDraft();
        Audit(revision, "DraftUpdated", actor, Serialize(before), row.PayloadJson, null);
        await dbContext.SaveChangesAsync(ct);
    }

    public async Task<CatalogRevision> PublishRevisionAsync(Guid revisionId, string actor, string justification, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(justification)) throw new InvalidOperationException("Justification is required.");
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await dbContext.Database.BeginTransactionAsync(ct);
            // Serialize publication; also creates the singleton on first use.
            var pointer = await dbContext.CatalogPublications.FromSqlRaw("SELECT * FROM catalog_publication WHERE id = 1 FOR UPDATE").FirstOrDefaultAsync(ct);
            if (pointer is null)
            {
                pointer = new CatalogPublicationRow { Id = 1, Version = 1 };
                dbContext.CatalogPublications.Add(pointer);
                await dbContext.SaveChangesAsync(ct);
            }
            var revision = await RequireDraft(revisionId, ct);
            var content = await GetDraftContent(revisionId, ct);
            var errors = await ValidateContent(content, ct);
            if (errors.Count > 0) throw new InvalidOperationException(string.Join("; ", errors.Select(e => e.Message)));

            var current = pointer.RevisionId is { } currentId
                ? await dbContext.CatalogRevisions.FirstOrDefaultAsync(r => r.Id == currentId && r.State == CatalogRevisionState.Published, ct)
                : null;
            if (current is not null)
            {
                current.Supersede();
                Audit(current, "Superseded", actor, null, "{\"state\":\"Superseded\"}", justification);
                await dbContext.SaveChangesAsync(ct); // UNIQUE partial index permits only one Published.
            }

            revision.SetPublicationJustification(justification);
            revision.Publish(actor);
            var activeDepartments = await dbContext.Departments.AsNoTracking().Where(d => d.Active).ToListAsync(ct);
            var snapshot = BuildSnapshot(revision, content, activeDepartments);
            var payload = Serialize(snapshot);
            dbContext.CatalogRevisionSnapshots.Add(new CatalogRevisionSnapshotRow
            {
                RevisionId = revision.Id, PayloadJson = payload, PayloadHash = Hash(payload), CreatedAt = DateTime.UtcNow
            });
            pointer.RevisionId = revision.Id;
            pointer.Version++;
            Audit(revision, "Published", actor, null, payload, justification);
            await dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            // Invalidate candidate cache for the new published version
            candidateRepository.InvalidateCache(revision.SemanticVersion);

            return revision;
        });
    }

    public async Task ArchiveRevisionAsync(Guid revisionId, string actor, CancellationToken ct = default)
    {
        var revision = await dbContext.CatalogRevisions.FirstOrDefaultAsync(r => r.Id == revisionId, ct)
            ?? throw new InvalidOperationException("Revision not found.");
        revision.Archive(actor);
        Audit(revision, "Archived", actor, null, "{\"state\":\"Archived\"}", null);
        await dbContext.SaveChangesAsync(ct);
    }

    public async Task<CatalogValidationResult> ValidateRevisionAsync(Guid revisionId, CancellationToken ct = default)
    {
        var revision = await dbContext.CatalogRevisions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == revisionId, ct);
        if (revision is null) return new(false, [new("revision_not_found", "Revision not found.", nameof(CatalogRevision), revisionId.ToString())]);
        return new(true, await ValidateContent(await GetDraftContent(revisionId, ct), ct));
    }

    public async Task<CatalogImportResult> ImportAsync(JsonElement payload, string actor, bool dryRun, CancellationToken ct = default)
    {
        try
        {
            var version = payload.GetProperty("version").GetString();
            // Validate identity/version even for dry-run, without persisting anything.
            CatalogRevision.CreateDraft(version!, actor);
            var content = ParseContent(payload);
            var errors = await ValidateContent(content, ct);
            if (errors.Count > 0) return new(false, null, errors, []);
            if (dryRun) return new(true, null, [], ["dry-run: no catalog changes"]);
            var revision = await CreateDraftRevisionAsync(version!, actor, payload.TryGetProperty("justification", out var j) ? j.GetString() : null, ct);
            await UpdateDraftRevisionAsync(revision.Id, content, actor, ct);
            return new(true, revision.Id, [], ["draft created; publication is a separate operation"]);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or DomainException)
        {
            return new(false, null, [new("import_failed", ex.Message, "Import", null)], []);
        }
    }

    private async Task<CatalogRevision> RequireDraft(Guid id, CancellationToken ct) =>
        await dbContext.CatalogRevisions.FirstOrDefaultAsync(r => r.Id == id && r.State == CatalogRevisionState.Draft, ct)
        ?? throw new InvalidOperationException("Draft revision not found or no longer editable.");

    private async Task<CatalogRevisionContent> GetDraftContent(Guid id, CancellationToken ct)
    {
        var row = await dbContext.CatalogDraftContents.AsNoTracking().FirstOrDefaultAsync(x => x.RevisionId == id, ct);
        return row is null ? new([], []) : Deserialize(row.PayloadJson);
    }

    private async Task<List<CatalogValidationError>> ValidateContent(CatalogRevisionContent content, CancellationToken ct)
    {
        var errors = new List<CatalogValidationError>();
        if (content.Categories.Select(c => c.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != content.Categories.Count)
            errors.Add(new("category_duplicate", "Category codes must be unique.", "Category", null));
        if (content.Problems.Select(p => p.Id).Distinct().Count() != content.Problems.Count)
            errors.Add(new("problem_duplicate", "Problem IDs must be unique.", "CatalogProblem", null));
        var categories = content.Categories.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
        var departments = await dbContext.Departments.AsNoTracking().Where(d => d.Active).ToDictionaryAsync(d => d.Id, ct);
        foreach (var category in content.Categories)
        {
            if (!departments.ContainsKey(category.DepartmentId))
                errors.Add(new("department_inactive", $"Category {category.Code} has no active department.", "Category", category.Code));
            try
            {
                // Category fields are validated by the domain, not only the department link.
                Category.Create(category.Code, category.Name, category.Description, category.DepartmentId, category.Enabled);
            }
            catch (Exception ex) when (ex is DomainException)
            {
                errors.Add(new("category_invalid", ex.Message, "Category", category.Code));
            }
        }
        foreach (var p in content.Problems)
        {
            if (!categories.TryGetValue(p.CategoryCode, out var category))
                errors.Add(new("category_not_found", $"Problem {p.Id} references unknown category.", "CatalogProblem", p.Id.ToString()));
            try
            {
                CatalogProblem.Create(p.CategoryCode, p.Name, p.Description, p.Synonyms, p.PositiveExamples,
                    p.NegativeExamples, p.Inclusions, p.Exclusions, p.ProductScopes, p.Enabled, p.DisplayOrder);
            }
            catch (Exception ex) when (ex is DomainException)
            {
                errors.Add(new("problem_invalid", ex.Message, "CatalogProblem", p.Id.ToString()));
            }
        }
        return errors;
    }

    private static CatalogRevisionContent ParseContent(JsonElement payload)
    {
        var categories = payload.TryGetProperty("categories", out var cs)
            ? cs.Deserialize<List<CategoryContent>>(Json) ?? []
            : [];
        var problems = payload.TryGetProperty("problems", out var ps)
            ? ps.Deserialize<List<ProblemContent>>(Json) ?? []
            : [];
        return new(categories, problems);
    }

    private static CatalogSnapshot BuildSnapshot(CatalogRevision revision, CatalogRevisionContent content, IReadOnlyList<Department> departments)
    {
        var departmentById = departments.ToDictionary(d => d.Id);
        var used = content.Categories.Select(c => c.DepartmentId).Distinct()
            .Where(departmentById.ContainsKey)
            .Select(id => new DepartmentSnapshot(id, departmentById[id].Code, departmentById[id].Name, departmentById[id].Active))
            .ToList();
        var categorySnapshots = content.Categories.Select(c => new CategorySnapshot(c.Code, c.Name, c.Description,
            c.DepartmentId, departmentById.GetValueOrDefault(c.DepartmentId)?.Code ?? "", departmentById.GetValueOrDefault(c.DepartmentId)?.Name ?? "", c.Enabled,
            content.Problems.Where(p => p.CategoryCode.Equals(c.Code, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.DisplayOrder).ThenBy(p => p.Id)
                .Select(p => new ProblemSnapshot(p.Id, p.CategoryCode, p.Name, p.Description, p.Synonyms,
                    p.PositiveExamples, p.NegativeExamples, p.Inclusions, p.Exclusions, p.ProductScopes, p.DisplayOrder, p.Enabled))
                .ToList())).ToList();
        return new(revision.Id, revision.SemanticVersion, revision.PublishedAt ?? DateTime.UtcNow, categorySnapshots, used);
    }

    private void Audit(CatalogRevision revision, string action, string actor, string? before, string? after, string? justification) =>
        dbContext.CatalogAudits.Add(new CatalogAuditRow
        {
            Id = Guid.NewGuid(), RevisionId = revision.Id, Action = action, Actor = actor,
            OccurredAt = DateTime.UtcNow, Justification = justification, BeforeJson = before, AfterJson = after,
            RevisionVersion = unchecked((long)revision.Version)
        });

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
    private static CatalogRevisionContent Deserialize(string json) => JsonSerializer.Deserialize<CatalogRevisionContent>(json, Json) ?? new([], []);
    private static string Hash(string payload) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
}
