using System.Text.Json;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Policies;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Domain.Classification;
using LozefMessageCatalogService.Core.Domain.Contacts;
using LozefMessageCatalogService.Core.Domain.Departments;
using LozefMessageCatalogService.Core.Domain.Events;

namespace LozefMessageCatalogService.Core.Application.UseCases;

public sealed record ReviewContactCommand(
    Guid ContactId,
    Guid OperationId,
    ulong ExpectedVersion,
    string CategoryCode,
    Priority Priority,
    string Subject,
    string Justification,
    string ActorId);

public sealed record ReviewContactResult(Guid ContactId, ContactStatus Status, ulong Version, bool AlreadyApplied);

public sealed class ReviewContact(
    IContactRepository contacts,
    IDepartmentRepository departments,
    IDispatchRepository dispatches,
    IReviewRepository reviews,
    IEventHandoffStore handoffs,
    HumanReviewPolicy reviewPolicy,
    IUnitOfWork unitOfWork,
    IClock clock)
{
    public async Task<ReviewContactResult> ExecuteAsync(ReviewContactCommand command, CancellationToken ct)
    {
        var previous = await reviews.GetByOperationIdAsync(command.OperationId, ct);
        if (previous is not null)
        {
            var currentHash = ComputeRequestHash(command);
            if (!string.Equals(previous.RequestHash, currentHash, StringComparison.Ordinal))
                throw new ConflictException("operation_conflict", "OperationId was used with different parameters.");

            var reloaded = await contacts.GetByIdAsync(previous.ContactId, ct)
                ?? throw new NotFoundException("Contact not found.");
            return new ReviewContactResult(reloaded.Id, reloaded.Status, reloaded.Version, AlreadyApplied: true);
        }

        var contact = await contacts.GetByIdAsync(command.ContactId, ct)
            ?? throw new NotFoundException("Contact not found.");

        reviewPolicy.EnsureReviewable(contact);

        if (contact.Version != command.ExpectedVersion)
            throw new PreconditionFailedException("Contact version does not match If-Match.");

        var category = await departments.GetCategoryAsync(command.CategoryCode, ct)
            ?? throw new ValidationException("category_invalid", "Category does not exist.");
        var department = await departments.GetByIdAsync(category.DepartmentId, ct);
        reviewPolicy.EnsureCategoryActive(category.Code, category.Enabled, department?.Active ?? false);

        var now = clock.UtcNow;
        var review = Review.Create(
            Guid.NewGuid(), contact.Id, command.ActorId, command.Justification,
            contact.CategoryCode, contact.Priority, contact.Subject,
            category.Code, command.Priority, command.Subject,
            command.OperationId, ComputeRequestHash(command), now);

        await unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var expectedContactVersion = contact.Version;
            contact.ApplyClassification(category.Code, command.Priority, command.Subject, "manual", department!.Id, now);
            await contacts.TryUpdateAsync(contact, expectedContactVersion, ct);

            var dispatch = await dispatches.GetByContactAsync(contact.Id, ct);
            if (dispatch is null)
            {
                dispatch = Dispatch.Create(Guid.NewGuid(), contact.Id, department.Id, contact.Version);
                await dispatches.AddAsync(dispatch, ct);
            }
            else
            {
                dispatch.UpdateDestination(department.Id, contact.Version);
                await dispatches.TryUpdateAsync(dispatch, dispatch.Version, ct);
            }

            await reviews.AddAsync(review, ct);

            var seq = await contacts.NextSequenceAsync(contact.Id, ct);
            await handoffs.CreatePendingAsync(Build(contact.Id, seq, CatalogEventTypes.ManualReviewCompleted, now,
                new { categoryCode = category.Code, priority = command.Priority.ToString(), subject = command.Subject }), ct);
            await handoffs.CreatePendingAsync(Build(contact.Id, seq + 1, CatalogEventTypes.DispatchRequested, now,
                new { dispatchId = dispatch.Id, departmentId = department.Id, categoryCode = category.Code }), ct);

            await unitOfWork.CommitAsync(ct);
            return new ReviewContactResult(contact.Id, contact.Status, contact.Version, AlreadyApplied: false);
        }
        catch
        {
            await unitOfWork.RollbackAsync(ct);
            throw;
        }
    }

    private static string ComputeRequestHash(ReviewContactCommand c)
    {
        string canonical = $"{c.ContactId}|{c.CategoryCode}|{c.Priority}|{c.Subject?.Trim()}|{c.ExpectedVersion}";
        return Contact.ComputeHash(canonical);
    }

    private static OutboundEvent Build(Guid contactId, ulong sequence, string type, DateTime now, object payload) =>
        new(Guid.NewGuid(), contactId, sequence, type, CatalogEvent.CurrentSchemaVersion, now, contactId, null,
            JsonSerializer.SerializeToElement(payload), string.Empty);
}