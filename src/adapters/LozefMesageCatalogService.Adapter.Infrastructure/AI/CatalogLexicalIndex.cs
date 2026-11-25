using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;

namespace LozefMesageCatalogService.Adapter.Infrastructure.AI;

/// <summary>Revision-local inverted index. Scores retrieve evidence, never establish truth.</summary>
public sealed class CatalogLexicalIndex
{
    private readonly Dictionary<string, HashSet<int>> _postings = new(StringComparer.Ordinal);
    private readonly List<CatalogCandidate> _documents = [];
    private readonly List<NormalizedFields> _fields = [];
    private readonly ITextNormalizer _normalizer;
    private readonly CatalogSnapshot _snapshot;

    private sealed record NormalizedFields(string Name, string[] Synonyms, string[] Positives,
        string[] Inclusions, string[] Negatives, string[] Exclusions);

    public CatalogLexicalIndex(CatalogSnapshot snapshot, ITextNormalizer normalizer)
    {
        _snapshot = snapshot;
        _normalizer = normalizer;
        foreach (var category in snapshot.Categories.Where(c => c.Enabled))
        {
            var department = snapshot.Departments.FirstOrDefault(d => d.Id == category.DepartmentId && d.Active);
            if (department is null) continue;
            foreach (var p in category.Problems.Where(p => p.Enabled &&
                string.Equals(p.CategoryCode, category.Code, StringComparison.OrdinalIgnoreCase)))
            {
                var id = _documents.Count;
                _documents.Add(new(p, category, department, 0, MatchReason.Lexical));
                _fields.Add(new(Norm(p.Name), Norm(p.Synonyms), Norm(p.PositiveExamples), Norm(p.Inclusions),
                    Norm(p.NegativeExamples), Norm(p.Exclusions)));
                var text = string.Join(' ', new[] { p.Name, p.Description ?? "" }.Concat(p.Synonyms)
                    .Concat(p.PositiveExamples).Concat(p.Inclusions).Concat(p.ProductScopes));
                foreach (var term in Terms(text))
                {
                    if (!_postings.TryGetValue(term, out var posting)) _postings[term] = posting = [];
                    posting.Add(id);
                }
            }
        }
    }

    private string Norm(string text) => _normalizer.Normalize(text).Normalized;
    private string[] Norm(IEnumerable<string> values) => values.Select(Norm).Where(v => v.Length > 0).ToArray();
    private IEnumerable<string> Terms(string text) => Norm(text).Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(t => t.Length > 2).Distinct();

    public CandidateResult Search(string text, string? scope, int count, int chars, int tokens)
    {
        var normalized = Norm(text);
        var scores = new Dictionary<int, double>();
        foreach (var term in Terms(normalized))
            if (_postings.TryGetValue(term, out var posting))
                foreach (var id in posting)
                    scores[id] = scores.GetValueOrDefault(id) + Math.Log(1 + (double)_documents.Count / posting.Count);

        var ranked = scores.Where(x => _documents[x.Key].Problem.AppliesToProduct(scope))
            .Select(x => (Id: x.Key, Score: x.Value + Boost(normalized, _fields[x.Key]) +
                    (Negative(normalized, _fields[x.Key]) ? -5 : 0),
                Reason: Reason(normalized, _fields[x.Key])))
            .OrderByDescending(x => x.Score).ThenBy(x => _documents[x.Id].Problem.ProblemId).ToArray();
        var selected = new List<CatalogCandidate>();
        var remaining = Math.Min((long)chars, (long)tokens * 4);
        foreach (var match in ranked)
        {
            var candidate = _documents[match.Id] with { LexicalScore = match.Score, MatchReason = match.Reason };
            // Charge JSON escaping, all contextual fields, and metadata; never return oversized records.
            var size = JsonSerializer.Serialize(candidate.Problem).Length + 256;
            if (selected.Count >= count) break;
            if (size > remaining) continue;
            selected.Add(candidate);
            remaining -= size;
        }
        var truncated = selected.Count < ranked.Length;
        return new(selected, ranked.Length, truncated, truncated ? "context_budget" : null,
            _snapshot.CatalogVersion, _snapshot.RevisionId);
    }

    private static double Boost(string text, NormalizedFields fields) =>
        fields.Positives.Any(text.Contains) ? 4
        : fields.Synonyms.Any(text.Contains) ? 3
        : fields.Inclusions.Any(text.Contains) ? 2
        : fields.Name.Length > 0 && text.Contains(fields.Name) ? 2
        : 0;

    private static bool Negative(string text, NormalizedFields fields) =>
        fields.Negatives.Any(text.Contains) || fields.Exclusions.Any(text.Contains);

    private static MatchReason Reason(string text, NormalizedFields fields) =>
        fields.Positives.Any(text.Contains) ? MatchReason.PositiveExample
        : fields.Synonyms.Any(text.Contains) ? MatchReason.Synonym
        : fields.Inclusions.Any(text.Contains) ? MatchReason.Inclusion
        : MatchReason.Lexical;
}
