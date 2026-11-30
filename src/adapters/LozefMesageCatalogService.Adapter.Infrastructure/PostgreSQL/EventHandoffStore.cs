using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

public sealed class EventHandoffStore(CatalogDbContext db) : IEventHandoffStore
{
    public async Task<Guid?> CreatePendingAsync(OutboundEvent evt, CancellationToken ct)
    {
        if (await db.EventHandoffs.AnyAsync(h => h.EventId == evt.EventId, ct))
            return evt.EventId;

        var payloadJson = evt.Payload.GetRawText();
        var hash = Hash(payloadJson);

        db.EventHandoffs.Add(new EventHandoffRow
        {
            EventId = evt.EventId,
            ContactId = evt.ContactId,
            Sequence = (long)evt.Sequence,
            EventType = evt.EventType,
            SchemaVersion = evt.SchemaVersion,
            OccurredAt = evt.OccurredAt,
            CorrelationId = evt.CorrelationId,
            CausationId = evt.CausationId,
            PayloadJson = payloadJson,
            PayloadHash = hash,
            Status = "pending",
            NextAttemptAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync(ct);
        return evt.EventId;
    }

    public async Task<IReadOnlyList<HandoffRecord>> ClaimBatchAsync(int batchSize, string leaseOwner, TimeSpan lease, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var rows = await db.EventHandoffs
            .Where(h => h.Status == "pending" && (h.NextAttemptAt == null || h.NextAttemptAt <= now)
                        && (h.LeaseUntil == null || h.LeaseUntil <= now))
            .OrderBy(h => h.NextAttemptAt)
            .Take(batchSize)
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            row.Attempts += 1;
            row.LeaseOwner = leaseOwner;
            row.LeaseUntil = now.Add(lease);
        }

        await db.SaveChangesAsync(ct);

        return rows.Select(r => new HandoffRecord(
            r.EventId, r.ContactId, (ulong)r.Sequence, r.EventType, r.SchemaVersion, r.OccurredAt,
            r.CorrelationId, r.CausationId,
            JsonSerializer.Deserialize<JsonElement>(r.PayloadJson),
            r.PayloadHash, r.Attempts)).ToList();
    }

    public async Task MarkTransferredAsync(Guid eventId, string leaseOwner, CancellationToken ct)
    {
        var row = await db.EventHandoffs.FirstOrDefaultAsync(h => h.EventId == eventId, ct);
        if (row is null) return;
        row.Status = "transferred";
        row.TransferredAt = DateTime.UtcNow;
        row.LeaseOwner = null;
        row.LeaseUntil = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task RescheduleAsync(Guid eventId, string leaseOwner, DateTime nextAttemptAtUtc, int attempts, CancellationToken ct)
    {
        var row = await db.EventHandoffs.FirstOrDefaultAsync(h => h.EventId == eventId, ct);
        if (row is null) return;
        row.Attempts = attempts;
        row.NextAttemptAt = nextAttemptAtUtc;
        row.LeaseOwner = null;
        row.LeaseUntil = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task SuspendAsync(Guid eventId, string leaseOwner, string reason, CancellationToken ct)
    {
        var row = await db.EventHandoffs.FirstOrDefaultAsync(h => h.EventId == eventId, ct);
        if (row is null) return;
        row.Status = "suspended";
        row.LeaseOwner = null;
        row.LeaseUntil = null;
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> PurgeTransferredBeforeAsync(DateTime beforeUtc, CancellationToken ct)
    {
        var rows = await db.EventHandoffs
            .Where(h => h.Status == "transferred" && h.TransferredAt != null && h.TransferredAt < beforeUtc)
            .ToListAsync(ct);
        db.EventHandoffs.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    internal static string Hash(string payload)
        => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload)));
}