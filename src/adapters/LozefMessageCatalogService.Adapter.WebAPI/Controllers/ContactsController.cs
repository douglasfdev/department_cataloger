using Asp.Versioning;
using LozefMessageCatalogService.Adapter.WebAPI.Infrastructure;
using LozefMessageCatalogService.Core.Application.Common;
using LozefMessageCatalogService.Core.Application.Contracts;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Queries;
using LozefMessageCatalogService.Core.Application.UseCases;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Controllers;

/// <summary>
/// Contact management endpoints.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/contacts")]
[ApiVersion("1.0")]
[Produces("application/json")]
[Tags("Contacts")]
public sealed class ContactsController : ApiControllerBase
{
    private readonly ReceiveContact _receiveContact;
    private readonly GetCatalog _getCatalog;
    private readonly GetContactHistory _getHistory;
    private readonly ReviewContact _reviewContact;
    private readonly ReprocessContact _reprocessContact;
    private readonly IContactObservationQuery _observation;
    private readonly IContactDetailsRepository _contactDetails;

    public ContactsController(
        IIdentityProvider identityProvider,
        ReceiveContact receiveContact,
        GetCatalog getCatalog,
        GetContactHistory getHistory,
        ReviewContact reviewContact,
        ReprocessContact reprocessContact,
        IContactObservationQuery observation,
        IContactDetailsRepository contactDetails)
        : base(identityProvider)
    {
        _receiveContact = receiveContact;
        _getCatalog = getCatalog;
        _getHistory = getHistory;
        _reviewContact = reviewContact;
        _reprocessContact = reprocessContact;
        _observation = observation;
        _contactDetails = contactDetails;
    }

    /// <summary>
    /// Receives a new contact/message from a customer.
    /// Idempotent: same customerId+channel+sourceMessageId returns existing contact.
    /// </summary>
    /// <param name="request">Contact details.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Contact protocol (ID) and status. 202 if newly created, 200 if duplicate.</returns>
    /// <response code="202">Contact accepted and created.</response>
    /// <response code="200">Contact already existed (duplicate).</response>
    /// <response code="409">Conflict: same identity but different content.</response>
    /// <response code="422">Validation failed.</response>
    /// <response code="403">Customer identity required.</response>
    [HttpPost]
    [ProducesResponseType<ReceiveContactResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ReceiveContactResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReceiveContactResponse>> Receive(
        [FromBody] ReceiveContactRequest request,
        CancellationToken ct)
    {
        EnsureCustomerIdentity();

        var result = await _receiveContact.ExecuteAsync(
            new ReceiveContactCommand(CurrentIdentity.CustomerId!, request.Channel, request.SourceMessageId, request.Content), ct);

        var response = new ReceiveContactResponse(result.ContactId, result.Status.ToWire(), result.ReceivedAt);
        var location = $"/api/v1/contacts/{result.ContactId}";

        Response.Headers.Location = location;

        return result.Created
            ? Accepted(location, response)
            : Ok(response);
    }

    /// <summary>
    /// Lists contacts with filtering and cursor-based pagination.
    /// </summary>
    /// <param name="departmentId">Filter by department.</param>
    /// <param name="category">Filter by category code.</param>
    /// <param name="priority">Filter by priority: low, normal, high, urgent.</param>
    /// <param name="status">Filter by status: received, analyzing, awaitingDispatch, pendingReview, forwarded, failed.</param>
    /// <param name="receivedFrom">Filter: received at or after (inclusive, UTC).</param>
    /// <param name="receivedTo">Filter: received before (exclusive, UTC).</param>
    /// <param name="pageSize">Page size (1-100, default 25).</param>
    /// <param name="cursor">Opaque cursor for pagination.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Paginated list of contacts.</returns>
    /// <response code="200">Page of contacts.</response>
    /// <response code="403">Access denied.</response>
    [HttpGet]
    [ProducesResponseType<CatalogPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CatalogPageResponse>> List(
        [FromQuery] Guid? departmentId,
        [FromQuery] string? category,
        [FromQuery] string? priority,
        [FromQuery] string? status,
        [FromQuery] DateTime? receivedFrom,
        [FromQuery] DateTime? receivedTo,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        CancellationToken ct)
    {
        var filter = new CatalogFilter(
            departmentId,
            category,
            ApiMapping.ParsePriority(priority),
            ApiMapping.ParseStatus(status),
            receivedFrom,
            receivedTo,
            null,
            null);

        var page = await _getCatalog.ListAsync(CurrentIdentity, filter, Math.Clamp(pageSize ?? 25, 1, 100), cursor, ct);

        return Ok(new CatalogPageResponse(
            page.Items.Select(i => new CatalogListItemResponse(
                i.Id, i.DepartmentId, i.CategoryCode, i.Priority?.ToWire(), i.Subject,
                i.Status.ToWire(), i.ReceivedAt)).ToList(),
            page.NextCursor));
    }

    /// <summary>
    /// Gets detailed contact information by ID.
    /// </summary>
    /// <param name="id">Contact identifier.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Full contact details including classification if available.</returns>
    /// <response code="200">Contact details with ETag header.</response>
    /// <response code="404">Contact not found or not accessible.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ContactDetailsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ContactDetailsResponse>> Get(
        Guid id,
        CancellationToken ct)
    {
        var details = await _getCatalog.GetDetailsAsync(CurrentIdentity, id, ct);

        SetETag(details.Version);

        var classification = details.Classification is null
            ? null
            : new ClassificationResponse(
                details.Classification.Category,
                details.Classification.Priority.ToWire(),
                details.Classification.Subject,
                details.Classification.DateTime ?? details.ReceivedAt,
                details.Classification.ClassifiedAt,
                details.Classification.Source);

        return Ok(new ContactDetailsResponse(
            details.Id,
            details.Content,
            details.ReceivedAt,
            details.Status.ToWire(),
            details.Version,
            classification,
            details.DepartmentId,
            details.FailureCode));
    }

    /// <summary>
    /// Gets contact history (events) with cursor-based pagination.
    /// </summary>
    /// <param name="id">Contact identifier.</param>
    /// <param name="pageSize">Page size (1-100, default 25).</param>
    /// <param name="cursor">Opaque cursor (sequence number) for pagination.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Paginated history events.</returns>
    /// <response code="200">Page of history events.</response>
    /// <response code="503">History service temporarily unavailable (MongoDB down).</response>
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType<HistoryPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<HistoryPageResponse>> GetHistory(
        Guid id,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        CancellationToken ct)
    {
        var after = ParseCursor(cursor);

        var page = await _getHistory.ExecuteAsync(CurrentIdentity, id, Math.Clamp(pageSize ?? 25, 1, 100), after, ct);

        return Ok(new HistoryPageResponse(
            page.Items.Select(i => new HistoryItemResponse(
                i.EventId, i.Type, i.Sequence, i.OccurredAt, i.Details)).ToList(),
            page.NextSequenceCursor?.ToString(),
            page.HistoryPending));
    }

    /// <summary>
    /// Performs human review on a pending classification.
    /// Requires operator role and If-Match header for concurrency control.
    /// </summary>
    /// <param name="id">Contact identifier.</param>
    /// <param name="request">Review details with idempotency key.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Updated contact status and version.</returns>
    /// <response code="200">Review applied successfully.</response>
    /// <response code="409">Conflict: operationId already used with different parameters.</response>
    /// <response code="412">Precondition failed: version mismatch.</response>
    /// <response code="428">If-Match header required.</response>
    /// <response code="403">Operator role required.</response>
    [HttpPost("{id:guid}/review")]
    [Microsoft.AspNetCore.Authorization.Authorize(Roles = "operator")]
    [ProducesResponseType<ReviewContactResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReviewContactResponse>> Review(
        Guid id,
        [FromBody] ReviewContactRequest request,
        CancellationToken ct)
    {
        var expectedVersion = ParseIfMatch();
        EnsureOperator();

        var priority = ApiMapping.ParsePriority(request.Priority)
            ?? throw new ValidationException("priority_invalid", "Priority must be low, normal, high or urgent.");

        var result = await _reviewContact.ExecuteAsync(new ReviewContactCommand(
            id, request.OperationId, expectedVersion, request.Category, priority, request.Subject,
            request.Justification, CurrentIdentity.SubjectId), ct);

        SetETag(result.Version);

        return Ok(new ReviewContactResponse(result.ContactId, result.Status.ToWire(), result.Version));
    }

    /// <summary>
    /// Requests reprocessing of a failed contact.
    /// Requires operator role and If-Match header for concurrency control.
    /// Idempotent: same operationId returns same result.
    /// </summary>
    /// <param name="id">Contact identifier.</param>
    /// <param name="request">Reprocess request with idempotency key.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Contact status after reprocess. 202 if newly queued, 200 if already applied.</returns>
    /// <response code="202">Reprocess queued (new operation).</response>
    /// <response code="200">Already applied (duplicate operationId).</response>
    /// <response code="409">Conflict: operationId used with different parameters, or contact not in failed state.</response>
    /// <response code="412">Precondition failed: version mismatch.</response>
    /// <response code="428">If-Match header required.</response>
    /// <response code="403">Operator role required.</response>
    [HttpPost("{id:guid}/reprocess")]
    [ProducesResponseType<ReprocessContactResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ReprocessContactResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(StatusCodes.Status428PreconditionRequired)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReprocessContactResponse>> Reprocess(
        Guid id,
        [FromBody] ReprocessContactRequest request,
        CancellationToken ct)
    {
        var expectedVersion = ParseIfMatch();
        EnsureOperator();

        var result = await _reprocessContact.ExecuteAsync(new ReprocessContactCommand(
            id, request.OperationId, expectedVersion, request.Justification, CurrentIdentity.SubjectId), ct);

        var response = new ReprocessContactResponse(result.ContactId, result.OperationId, result.Status.ToWire());

        return result.AlreadyApplied
            ? Ok(response)
            : Accepted($"/api/v1/contacts/{result.ContactId}", response);
    }

    /// <summary>
    /// Operational observation of a contact: states, occurrence timeline and dispatch/failure.
    /// Owner (customer) or authorized operator only; unknown or out-of-scope ids always 404.
    /// </summary>
    [HttpGet("{id:guid}/observation")]
    [ProducesResponseType<ContactObservationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ContactObservationResponse>> GetObservation(
        Guid id,
        [FromQuery] long? afterSequence,
        [FromQuery] int? pageSize,
        CancellationToken ct)
    {
        var identity = CurrentIdentity;

        var details = await _contactDetails.GetAsync(id, ct);
        var isOwner = identity.CustomerId is not null
                      && details is not null
                      && string.Equals(identity.CustomerId, details.CustomerId, StringComparison.Ordinal);
        if (details is null || (!identity.IsOperator && !isOwner))
            return NotFound();

        var snapshot = await _observation.GetAsync(id, Math.Max(0, afterSequence ?? 0), Math.Clamp(pageSize ?? 100, 1, 200), ct);
        if (snapshot is null)
            return NotFound();

        Response.Headers.CacheControl = "no-store";

        return Ok(new ContactObservationResponse(
            snapshot.ContactId,
            snapshot.Revision,
            snapshot.BusinessStatus.ToWire(),
            snapshot.CategoryCode is null ? null : new ObservationClassification(
                snapshot.CategoryCode, snapshot.Priority, snapshot.Subject),
            Review: new ObservationReview(snapshot.BusinessStatus == ContactStatus.PendingReview, null),
            Dispatch: new ObservationDispatch(snapshot.DispatchStatus, snapshot.DepartmentId, snapshot.DepartmentCode),
            Failure: snapshot.FailureCode is null ? null : new ObservationFailure(snapshot.FailureCode, snapshot.SafeReasonCode),
            Occurrences: snapshot.Occurrences.Select(o => new ObservationOccurrence(
                o.Sequence,
                o.Stage.ToString(),
                o.Kind.ToString(),
                o.OccurredAt,
                o.DurationSeconds,
                o.SafeReasonCode)).ToList(),
            TelemetryEvidence: "notRequested"));
    }
}

/// <summary>Contact observation snapshot.</summary>
public sealed record ContactObservationResponse(
    Guid ContactId,
    long Revision,
    string BusinessStatus,
    ObservationClassification? Classification,
    ObservationReview Review,
    ObservationDispatch Dispatch,
    ObservationFailure? Failure,
    IReadOnlyList<ObservationOccurrence> Occurrences,
    string TelemetryEvidence);

public sealed record ObservationClassification(string Category, string? Priority, string? Subject);

public sealed record ObservationReview(bool Required, string? Reason);

public sealed record ObservationDispatch(string? Status, Guid? DepartmentId, string? DepartmentCode);

public sealed record ObservationFailure(string Code, string? SafeReason);

public sealed record ObservationOccurrence(
    long Sequence,
    string Stage,
    string Kind,
    DateTime OccurredAt,
    int? DurationSeconds,
    string? SafeReasonCode);