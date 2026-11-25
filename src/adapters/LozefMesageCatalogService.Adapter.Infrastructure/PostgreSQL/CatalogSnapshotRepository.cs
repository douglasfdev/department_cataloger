using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMesageCatalogService.Adapter.Infrastructure.AI;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>Reads immutable content frozen at publication; never joins current catalog tables.</summary>
public sealed class CatalogSnapshotRepository(CatalogDbContext dbContext, ITextNormalizer normalizer) : ICatalogSnapshotPort
{
    public CatalogSnapshotRepository(CatalogDbContext dbContext) : this(dbContext,
        new LozefMessageCatalogService.Core.Application.Policies.CatalogTextNormalizer(new NormalizationPolicy("1.0", true, true, true, true, []))) { }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private CatalogLexicalIndex? _index;
    private Guid? _indexedRevision;

    public async Task<CatalogSnapshot?> GetPublishedSnapshotAsync(CancellationToken ct = default)
    {
        var revisionId = await dbContext.CatalogPublications.AsNoTracking()
            .Where(p => p.Id == 1).Select(p => p.RevisionId).FirstOrDefaultAsync(ct);
        return revisionId is null ? null : await GetSnapshotAsync(revisionId.Value, ct);
    }

    public async Task<CatalogSnapshot?> GetSnapshotAsync(Guid revisionId, CancellationToken ct = default)
    {
        var payload = await dbContext.CatalogRevisionSnapshots.AsNoTracking()
            .Where(s => s.RevisionId == revisionId).Select(s => s.PayloadJson).FirstOrDefaultAsync(ct);
        return payload is null ? null : JsonSerializer.Deserialize<CatalogSnapshot>(payload, Json);
    }

    public async Task<CandidateResult> GetCandidatesAsync(string normalizedText, string? productScope,
        int maxCandidates, int maxTotalChars, int maxTotalTokens, CancellationToken ct = default)
    {
        var snapshot = await GetPublishedSnapshotAsync(ct);
        if (snapshot is null) return new([], 0, false, null, "", Guid.Empty);
        ct.ThrowIfCancellationRequested();
        if (_index is null || _indexedRevision != snapshot.RevisionId)
        {
            _index = new CatalogLexicalIndex(snapshot, normalizer);
            _indexedRevision = snapshot.RevisionId;
        }
        return _index.Search(normalizedText, productScope, maxCandidates, maxTotalChars, maxTotalTokens);
    }
}
