using LozefMessageCatalogService.Adapter.WebAPI.Contracts;
using LozefMessageCatalogService.Adapter.WebAPI.Infrastructure;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Queries;
using LozefMessageCatalogService.Core.Application.UseCases;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Endpoints;

public static class ContactsEndpoints
{
    public static IEndpointRouteBuilder MapContactsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/contacts")
            .WithTags("Contacts")
            .RequireAuthorization();

        group.MapPost("/", ReceiveAsync)
            .Produces<ReceiveContactResponse>(StatusCodes.Status202Accepted)
            .Produces<ReceiveContactResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/", ListAsync)
            .Produces<CatalogPageResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{id:guid}", GetAsync)
            .Produces<ContactDetailsResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}/history", GetHistoryAsync)
            .Produces<HistoryPageResponse>()
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/{id:guid}/review", ReviewAsync)
            .Produces<ReviewContactResponse>()
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/reprocess", ReprocessAsync)
            .Produces<ReprocessContactResponse>(StatusCodes.Status202Accepted)
            .Produces<ReprocessContactResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> ReceiveAsync(
        [FromBody] ReceiveContactRequest request,
        IIdentityProvider identityProvider,
        ReceiveContact receiveContact,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var identity = identityProvider.GetCurrent();
        if (string.IsNullOrWhiteSpace(identity.CustomerId))
            throw new ForbiddenException("customer_identity_required",
                "A customer identity is required to submit a message.");

        var result = await receiveContact.ExecuteAsync(
            new ReceiveContactCommand(identity.CustomerId, request.Channel, request.SourceMessageId, request.Content), ct);

        var body = new ReceiveContactResponse(result.ContactId, result.Status.ToWire(), result.ReceivedAt);
        var location = $"/api/v1/contacts/{result.ContactId}";

        return result.Created
            ? Results.Accepted(location, body)
            : Results.Ok(body);
    }

    private static async Task<IResult> ListAsync(
        [FromServices] GetCatalog getCatalog,
        [FromServices] IIdentityProvider identityProvider,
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
        var identity = identityProvider.GetCurrent();

        var filter = new CatalogFilter(
            departmentId,
            category,
            ApiMapping.ParsePriority(priority),
            ApiMapping.ParseStatus(status),
            receivedFrom,
            receivedTo,
            null,
            null);

        var page = await getCatalog.ListAsync(identity, filter, pageSize ?? 25, cursor, ct);

        return Results.Ok(new CatalogPageResponse(
            page.Items.Select(i => new CatalogListItemResponse(
                i.Id, i.DepartmentId, i.CategoryCode, i.Priority?.ToWire(), i.Subject,
                i.Status.ToWire(), i.ReceivedAt)).ToList(),
            page.NextCursor));
    }

    private static async Task<IResult> GetAsync(
        Guid id,
        [FromServices] GetCatalog getCatalog,
        [FromServices] IIdentityProvider identityProvider,
        HttpContext httpContext,
        CancellationToken ct)
    {
        var identity = identityProvider.GetCurrent();
        var details = await getCatalog.GetDetailsAsync(identity, id, ct);

        httpContext.Response.Headers.ETag = $"\"{details.Version}\"";

        var classification = details.Classification is null
            ? null
            : new ClassificationResponse(
                details.Classification.Category,
                details.Classification.Priority.ToWire(),
                details.Classification.Subject,
                details.Classification.DateTime ?? details.ReceivedAt,
                details.Classification.ClassifiedAt,
                details.Classification.Source);

        return Results.Ok(new ContactDetailsResponse(
            details.Id,
            details.Content,
            details.ReceivedAt,
            details.Status.ToWire(),
            details.Version,
            classification,
            details.DepartmentId,
            details.FailureCode));
    }

    private static async Task<IResult> GetHistoryAsync(
        Guid id,
        [FromServices] GetContactHistory getHistory,
        [FromServices] IIdentityProvider identityProvider,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        CancellationToken ct)
    {
        var identity = identityProvider.GetCurrent();
        ulong? after = null;
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!ulong.TryParse(cursor, out var parsed))
                throw new ValidationException("invalid_cursor", "Cursor is invalid.");
            after = parsed;
        }

        var page = await getHistory.ExecuteAsync(identity, id, pageSize ?? 25, after, ct);

        return Results.Ok(new HistoryPageResponse(
            page.Items.Select(i => new HistoryItemResponse(
                i.EventId, i.Type, i.Sequence, i.OccurredAt, i.Details)).ToList(),
            page.NextSequenceCursor?.ToString(),
            page.HistoryPending));
    }

    private static async Task<IResult> ReviewAsync(
        Guid id,
        [FromBody] ReviewContactRequest request,
        [FromServices] ReviewContact reviewContact,
        [FromServices] IIdentityProvider identityProvider,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (!httpContext.Request.Headers.TryGetValue("If-Match", out var ifMatch))
            throw new PreconditionRequiredException();

        ulong expected = IfMatch.Parse(ifMatch.ToString());

        var identity = identityProvider.GetCurrent();
        if (!identity.IsOperator)
            throw new ForbiddenException("operator_required", "Human review requires the operator role.");

        var priority = ApiMapping.ParsePriority(request.Priority)
            ?? throw new ValidationException("priority_invalid", "Priority must be low, normal, high or urgent.");

        var result = await reviewContact.ExecuteAsync(new ReviewContactCommand(
            id, request.OperationId, expected, request.Category, priority, request.Subject,
            request.Justification, identity.SubjectId), ct);

        httpContext.Response.Headers.ETag = $"\"{result.Version}\"";
        return Results.Ok(new ReviewContactResponse(result.ContactId, result.Status.ToWire(), result.Version));
    }

    private static async Task<IResult> ReprocessAsync(
        Guid id,
        [FromBody] ReprocessContactRequest request,
        [FromServices] ReprocessContact reprocessContact,
        [FromServices] IIdentityProvider identityProvider,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (!httpContext.Request.Headers.TryGetValue("If-Match", out var ifMatch))
            throw new PreconditionRequiredException();

        ulong expected = IfMatch.Parse(ifMatch.ToString());

        var identity = identityProvider.GetCurrent();
        if (!identity.IsOperator)
            throw new ForbiddenException("operator_required", "Reprocessing requires the operator role.");

        var result = await reprocessContact.ExecuteAsync(new ReprocessContactCommand(
            id, request.OperationId, expected, request.Justification, identity.SubjectId), ct);

        var body = new ReprocessContactResponse(result.ContactId, result.OperationId, result.Status.ToWire());
        return result.AlreadyApplied
            ? Results.Ok(body)
            : Results.Accepted($"/api/v1/contacts/{result.ContactId}", body);
    }
}

internal static class IfMatch
{
    public static ulong Parse(string? value)
    {
        var raw = (value ?? string.Empty).Trim();
        if (raw.StartsWith("W/", StringComparison.OrdinalIgnoreCase)) raw = raw[2..];
        raw = raw.Trim('"');

        if (!ulong.TryParse(raw, out var version))
            throw new ValidationException("invalid_if_match", "If-Match must contain the contact version.");

        return version;
    }
}

/// <summary>428 when a conditional header is mandatory but absent.</summary>
public sealed class PreconditionRequiredException() : Exception("If-Match is required.");
