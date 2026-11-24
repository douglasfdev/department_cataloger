using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.EntityFrameworkCore;

namespace LozefMesageCatalogService.Adapter.Infrastructure.PostgreSQL;

public sealed class ContactRepository(CatalogDbContext db) : IContactRepository
{
    public Task<Contact?> FindByIdentityAsync(string customerId, string channel, string sourceMessageId, CancellationToken ct)
        => db.Contacts.FirstOrDefaultAsync(
            c => c.CustomerId == customerId && c.Channel == channel && c.SourceMessageId == sourceMessageId, ct);

    public Task<Contact?> GetByIdAsync(Guid id, CancellationToken ct)
        => db.Contacts.FirstOrDefaultAsync(c => c.Id == id, ct);

    public async Task<CreateContactResult> CreateAsync(Contact contact, CancellationToken ct)
    {
        // Check for existing contact with same identity first
        var existing = await FindByIdentityAsync(contact.CustomerId, contact.Channel, contact.SourceMessageId, ct);
        if (existing is not null)
        {
            // Verify content hash matches
            if (!string.Equals(existing.ContentHash, contact.ContentHash, StringComparison.Ordinal))
                throw new InvalidOperationException("Content hash mismatch for existing identity.");
            
            return new CreateContactResult(existing, false);
        }

        db.Contacts.Add(contact);
        try
        {
            await db.SaveChangesAsync(ct);
            return new CreateContactResult(contact, true);
        }
        catch (DbUpdateException)
        {
            db.Entry(contact).State = EntityState.Detached;
            // Race condition: another request inserted the same identity
            var winner = await FindByIdentityAsync(contact.CustomerId, contact.Channel, contact.SourceMessageId, ct);
            if (winner is null)
                throw;
            if (!string.Equals(winner.ContentHash, contact.ContentHash, StringComparison.Ordinal))
                throw new InvalidOperationException("Content hash mismatch for existing identity.");
            return new CreateContactResult(winner, false);
        }
    }

    public async Task<bool> TryUpdateAsync(Contact contact, ulong expectedVersion, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    public async Task<ulong> NextSequenceAsync(Guid contactId, CancellationToken ct)
    {
        long max = await db.EventHandoffs
            .Where(h => h.ContactId == contactId)
            .Select(h => (long?)h.Sequence)
            .MaxAsync(ct) ?? 0;
        return (ulong)(max + 1);
    }
}