using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

/// <summary>
/// Consumer-side receipt tracking for exactly-once processing guarantees.
/// Records that a consumer has processed an event, preventing duplicate processing.
/// </summary>
public sealed class ConsumerReceiptRepository(CatalogDbContext db) : IConsumerReceiptRepository
{
    public async Task RecordAsync(string consumerName, Guid eventId, Guid contactId, CancellationToken ct)
    {
        if (await db.ConsumerReceipts.AnyAsync(r => r.ConsumerName == consumerName && r.EventId == eventId, ct))
            return;

        db.ConsumerReceipts.Add(new ConsumerReceiptRow
        {
            ConsumerName = consumerName,
            EventId = eventId,
            ContactId = contactId,
            AppliedAt = DateTime.UtcNow,
            Result = "processed"
        });
        await Task.CompletedTask;
    }
}