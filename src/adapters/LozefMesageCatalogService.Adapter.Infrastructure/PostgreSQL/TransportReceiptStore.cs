using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>
/// Technical transport spool for the PostgreSQL side. Receipts prove an event was handed to the
/// transport at least once; they never claim consumer delivery.
/// </summary>
public sealed class TransportReceiptStore(CatalogDbContext db) : ITransportOutbox
{
    public Task<bool> ReceiptExistsAsync(Guid eventId, CancellationToken ct)
        => db.TransportHandoffReceipts.AnyAsync(r => r.EventId == eventId, ct);

    public async Task RecordReceiptAsync(Guid eventId, string payloadHash, CancellationToken ct)
    {
        if (await db.TransportHandoffReceipts.AnyAsync(r => r.EventId == eventId, ct))
            return;

        db.TransportHandoffReceipts.Add(new TransportHandoffReceiptRow
        {
            EventId = eventId,
            HandedOffAt = DateTime.UtcNow,
            PayloadHash = payloadHash
        });
        await Task.CompletedTask;
    }
}