using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>
/// Technical transport spool for the PostgreSQL side. Receipts prove an event was handed to the
/// transport at least once; they never claim consumer delivery.
/// The receipt row is added to the ambient DbContext and committed by the caller in the same
/// EF Core transaction as the Wolverine outbox enqueue (no orphan receipt on rollback).
/// </summary>
public sealed class TransportReceiptStore(CatalogDbContext db) : ITransportOutbox
{
    public Task<bool> ReceiptExistsAsync(Guid eventId, CancellationToken ct)
        => db.TransportHandoffReceipts.AnyAsync(r => r.EventId == eventId, ct);

    public async Task RecordReceiptAsync(Guid eventId, string payloadHash, CancellationToken ct)
    {
        var existing = await db.TransportHandoffReceipts
            .FirstOrDefaultAsync(r => r.EventId == eventId, ct);

        if (existing is not null)
        {
            // Idempotent repeat with the same hash is a success; a different hash is a
            // hash conflict and must not silently succeed (envelope immutability).
            if (!string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Transport receipt for event {eventId} already exists with a different payload hash.");
            }

            return;
        }

        // Add to the ambient change tracker only. The caller (dispatcher) saves and
        // commits it together with the Wolverine spool row; rollback discards it.
        db.TransportHandoffReceipts.Add(new TransportHandoffReceiptRow
        {
            EventId = eventId,
            HandedOffAt = DateTime.UtcNow,
            PayloadHash = payloadHash
        });
    }
}