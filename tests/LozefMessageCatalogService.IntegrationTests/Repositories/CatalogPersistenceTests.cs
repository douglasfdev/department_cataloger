using System.Text.Json;
using Microsoft.Extensions.Logging;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using Xunit;

namespace LozefMessageCatalogService.IntegrationTests.Repositories;

public sealed class CatalogPersistenceTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder().WithImage("postgres:17.6-alpine").Build();
    private CatalogDbContext Db() => new(new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql(container.GetConnectionString()).Options);
    private static CatalogCandidateRepository CandidateRepo(CatalogDbContext db) =>
        new(db, Microsoft.Extensions.Logging.Abstractions.NullLogger<CatalogCandidateRepository>.Instance);
    private static CatalogAdministrationRepository AdminRepo(CatalogDbContext db) =>
        new(db, CandidateRepo(db));
    public async Task InitializeAsync() { await container.StartAsync(); await using var db = Db(); await db.Database.MigrateAsync(); }
    public Task DisposeAsync() => container.DisposeAsync().AsTask();

    [Fact]
    public async Task Published_content_is_frozen_and_audited()
    {
        await using var db = Db();
        var admin = AdminRepo(db);
        var draft = await admin.CreateDraftRevisionAsync("1.0.0", "creator", "test");
        await admin.UpdateDraftRevisionAsync(draft.Id, new CatalogRevisionContent([], []), "editor");
        await admin.PublishRevisionAsync(draft.Id, "publisher", "approved test data");
        Assert.Equal("creator", draft.CreatedBy);
        var snapshots = new CatalogSnapshotRepository(db);
        var before = JsonSerializer.Serialize(await snapshots.GetSnapshotAsync(draft.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => admin.UpdateDraftRevisionAsync(draft.Id, new([], []), "editor"));
        Assert.Throws<DomainException>(() => draft.Archive("actor"));
        var second = await admin.CreateDraftRevisionAsync("1.0.1", "creator", "test");
        await admin.UpdateDraftRevisionAsync(second.Id, new([], []), "editor");
        await admin.PublishRevisionAsync(second.Id, "publisher", "next");
        Assert.Equal(before, JsonSerializer.Serialize(await snapshots.GetSnapshotAsync(draft.Id)));
        Assert.Equal(second.Id, (await snapshots.GetPublishedSnapshotAsync())!.RevisionId);
        Assert.True(await db.CatalogAudits.CountAsync() >= 6);
    }

    [Fact]
    public async Task Invalid_import_and_dry_run_do_not_write()
    {
        await using var db = Db();
        var admin = AdminRepo(db);
        var count = await db.CatalogRevisions.CountAsync();
        using var invalid = JsonDocument.Parse("{\"version\":\"bad\"}");
        Assert.False((await admin.ImportAsync(invalid.RootElement, "actor", true)).Success);
        Assert.False((await admin.ImportAsync(invalid.RootElement, "actor", false)).Success);
        Assert.Equal(count, await db.CatalogRevisions.CountAsync());
    }

    [Fact]
    public async Task Snapshot_uses_frozen_content_not_mutable_tables()
    {
        var departmentId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var problem = new ProblemContent(Guid.NewGuid(), "TECH", "Portal login", null, ["login"], ["cannot login"], [], [], [], [], true, 0);
        var content = new CatalogRevisionContent([new("TECH", "Technical Issues", null, departmentId, true, [problem.Id])], [problem]);
        await using var db = Db();
        var admin = AdminRepo(db);
        var revision = await admin.CreateDraftRevisionAsync("2.0.0", "creator", "approved");
        await admin.UpdateDraftRevisionAsync(revision.Id, content, "editor");
        await admin.PublishRevisionAsync(revision.Id, "publisher", "approved");

        var snapshotRepository = new CatalogSnapshotRepository(db);
        var before = await snapshotRepository.GetSnapshotAsync(revision.Id);
        Assert.NotNull(before);
        Assert.Single(before!.Categories[0].Problems);
        Assert.Equal("SUP", before.Categories[0].DepartmentCode);

        var category = await db.Categories.SingleAsync(c => c.Code == "TECH");
        category.Disable();
        await db.SaveChangesAsync();
        var after = await snapshotRepository.GetSnapshotAsync(revision.Id);
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(after));
        var candidates = await snapshotRepository.GetCandidatesAsync("cannot login", null, 10, 8000, 2000);
        Assert.Single(candidates.Candidates);
        Assert.Equal("2.0.0", candidates.CatalogVersion);
    }

    [Fact]
    public async Task Concurrent_publications_leave_exactly_one_pointer_and_published_revision()
    {
        var departmentId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        await using (var seedDb = Db())
        {
            var seed = AdminRepo(seedDb);
            await seed.CreateDraftRevisionAsync("3.0.0", "creator", "first");
            await seed.CreateDraftRevisionAsync("3.0.1", "creator", "second");
        }
        Guid[] ids;
        await using (var readDb = Db())
            ids = await readDb.CatalogRevisions.Where(r => r.State == CatalogRevisionState.Draft)
                .OrderBy(r => r.SemanticVersion).Select(r => r.Id).ToArrayAsync();

        var results = await Task.WhenAll(ids.Select(async id =>
        {
            await using var db = Db();
            try { await AdminRepo(db).PublishRevisionAsync(id, "publisher", "race"); return true; }
            catch { return false; }
        }));
        Assert.Contains(true, results);
        await using var verify = Db();
        Assert.Single(await verify.CatalogRevisions.Where(r => r.State == CatalogRevisionState.Published).ToListAsync());
        Assert.Single(await verify.CatalogPublications.ToListAsync());
        Assert.NotNull(await verify.CatalogPublications.Select(p => p.RevisionId).SingleAsync());
    }

    [Fact]
    public async Task Import_commit_persists_content_without_publishing()
    {
        var departmentId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var problemId = Guid.NewGuid();
        var json = JsonSerializer.Serialize(new
        {
            version = "4.0.0", justification = "imported data",
            categories = new[] { new { code = "TECH", name = "Technical", description = (string?)null, departmentId, enabled = true, problemIds = new[] { problemId } } },
            problems = new[] { new { id = problemId, categoryCode = "TECH", name = "Login", description = (string?)null, synonyms = new[] { "signin" }, positiveExamples = new[] { "cannot sign in" }, negativeExamples = Array.Empty<string>(), inclusions = Array.Empty<string>(), exclusions = Array.Empty<string>(), productScopes = Array.Empty<string>(), enabled = true, displayOrder = 0 } }
        });
        using var document = JsonDocument.Parse(json);
        await using var db = Db();
        var admin = AdminRepo(db);
        var result = await admin.ImportAsync(document.RootElement, "importer", false);
        Assert.True(result.Success, string.Join(";", result.Errors.Select(e => e.Message)));
        Assert.NotNull(result.RevisionId);
        var draft = await db.CatalogRevisions.SingleAsync(r => r.Id == result.RevisionId);
        Assert.Equal(CatalogRevisionState.Draft, draft.State);
        var stored = await db.CatalogDraftContents.SingleAsync(c => c.RevisionId == result.RevisionId);
        Assert.Contains("cannot sign in", stored.PayloadJson);
        Assert.Null(await db.CatalogPublications.Select(p => p.RevisionId).SingleAsync());
    }

    [Fact]
    public async Task Invalid_draft_update_leaves_stored_content_unchanged()
    {
        await using var db = Db();
        var admin = AdminRepo(db);
        var revision = await admin.CreateDraftRevisionAsync("5.0.0", "creator", null);
        var before = (await db.CatalogDraftContents.SingleAsync(c => c.RevisionId == revision.Id)).PayloadJson;
        await Assert.ThrowsAsync<InvalidOperationException>(() => admin.UpdateDraftRevisionAsync(revision.Id,
            new([new("TECH", "x", null, Guid.NewGuid(), true, [])], []), "editor"));
        Assert.Equal(before, (await db.CatalogDraftContents.SingleAsync(c => c.RevisionId == revision.Id)).PayloadJson);
    }

    [Fact]
    public void Invalid_problem_update_does_not_partially_mutate()
    {
        var p = CatalogProblem.Create("cat", "original", null, positiveExamples: ["yes"]);
        Assert.Throws<DomainException>(() => p.Update(name: "changed", negativeExamples: ["yes"]));
        Assert.Equal("original", p.Name);
        Assert.Empty(p.NegativeExamples);
        Assert.Throws<DomainException>(() => CatalogProblem.Create("cat", "name", null, synonyms: [" "]));
    }
}
