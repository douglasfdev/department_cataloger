using System.Text.Json;
using LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Departments;
using Microsoft.EntityFrameworkCore;

namespace CatalogSeed;

/// <summary>
/// Idempotent local catalog seeder. Applies departments (fixed IDs) and imports/publishes the
/// versioned catalog JSON through the real administration port, so validation and snapshot
/// freezing follow production rules instead of duplicating them in SQL.
/// </summary>
public static class Program
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly (Guid Id, string Code, string Name)[] Departments =
    [
        (Guid.Parse("11111111-1111-1111-1111-111111111111"), "SUP", "Suporte Técnico"),
        (Guid.Parse("22222222-2222-2222-2222-222222222222"), "FIN", "Financeiro"),
        (Guid.Parse("33333333-3333-3333-3333-333333333333"), "CS", "Customer Success")
    ];

    public static async Task<int> Main(string[] args)
    {
        var options = ParseArgs(args);
        if (options is null)
        {
            Console.Error.WriteLine("usage: CatalogSeed --connection-string <postgres> [--seed <path>] [--actor <actor>]");
            return 2;
        }

        var seedPath = options.Value.SeedPath;
        if (!File.Exists(seedPath))
        {
            Console.Error.WriteLine($"seed file not found: {seedPath}");
            return 2;
        }

        var json = await File.ReadAllTextAsync(seedPath);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var version = root.GetProperty("version").GetString()
            ?? throw new InvalidOperationException("seed.version is required.");
        var justification = root.TryGetProperty("justification", out var j) ? j.GetString() : null;
        var actor = options.Value.Actor;

        var dbOptions = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseNpgsql(options.Value.ConnectionString)
            .Options;

        await using var db = new CatalogDbContext(dbOptions);
        var candidateRepo = new CatalogCandidateRepository(db, Microsoft.Extensions.Logging.Abstractions.NullLogger<CatalogCandidateRepository>.Instance);
        var repository = new CatalogAdministrationRepository(db, candidateRepo);

        await EnsureDepartmentsAsync(db);

        var existing = await db.CatalogRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.SemanticVersion == version);

        if (existing is { State: CatalogRevisionState.Published or CatalogRevisionState.Superseded })
        {
            Console.WriteLine($"catalog version {version} already published/superseded; nothing to do.");
            return 0;
        }

        Guid revisionId;
        if (existing is { State: CatalogRevisionState.Draft })
        {
            var content = DeserializeContent(root);
            await repository.UpdateDraftRevisionAsync(existing.Id, content, actor);
            revisionId = existing.Id;
            Console.WriteLine($"updated existing draft {revisionId} for version {version}.");
        }
        else
        {
            var import = await repository.ImportAsync(root.Clone(), actor, dryRun: false);
            if (!import.Success || import.RevisionId is null)
            {
                Console.Error.WriteLine("import failed:");
                foreach (var error in import.Errors)
                    Console.Error.WriteLine($"  {error.Code}: {error.Message}");
                return 1;
            }

            revisionId = import.RevisionId.Value;
            Console.WriteLine($"imported draft {revisionId} for version {version}.");
        }

        var published = await repository.PublishRevisionAsync(
            revisionId, actor, justification ?? $"seed catalog {version}");
        Console.WriteLine($"published revision {published.Id} version {published.SemanticVersion}.");
        return 0;
    }

    private static async Task EnsureDepartmentsAsync(CatalogDbContext db)
    {
        foreach (var (id, code, name) in Departments)
        {
            var exists = await db.Departments.AnyAsync(d => d.Id == id || d.Code == code);
            if (exists) continue;
            db.Departments.Add(Department.Create(id, code, name));
            Console.WriteLine($"department {code} ({id}) created.");
        }

        await db.SaveChangesAsync();
    }

    private static CatalogRevisionContent DeserializeContent(JsonElement root)
    {
        var categories = root.TryGetProperty("categories", out var cs)
            ? cs.Deserialize<List<CategoryContent>>(Json) ?? []
            : [];
        var problems = root.TryGetProperty("problems", out var ps)
            ? ps.Deserialize<List<ProblemContent>>(Json) ?? []
            : [];
        return new CatalogRevisionContent(categories, problems);
    }

    private static (string ConnectionString, string SeedPath, string Actor)? ParseArgs(string[] args)
    {
        string? connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__PostgreSQL")
            ?? Environment.GetEnvironmentVariable("CATALOG_POSTGRES_CONNECTION");
        string seedPath = Path.Combine("scripts", "data", "catalog.seed.json");
        string actor = "seed-script";

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--connection-string" when i + 1 < args.Length:
                    connectionString = args[++i];
                    break;
                case "--seed" when i + 1 < args.Length:
                    seedPath = args[++i];
                    break;
                case "--actor" when i + 1 < args.Length:
                    actor = args[++i];
                    break;
                default:
                    return null;
            }
        }

        return connectionString is null ? null : (connectionString, seedPath, actor);
    }
}
