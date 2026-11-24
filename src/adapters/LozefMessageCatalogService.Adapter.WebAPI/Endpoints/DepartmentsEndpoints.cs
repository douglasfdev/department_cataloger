using LozefMesageCatalogService.Adapter.Infrastructure.Security;
using LozefMessageCatalogService.Adapter.WebAPI.Contracts;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Endpoints;

public static class DepartmentsEndpoints
{
    public static IEndpointRouteBuilder MapDepartmentsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/departments/{id:guid}/work-items", ListWorkItemsAsync)
            .WithTags("Departments")
            .RequireAuthorization()
            .Produces<WorkItemsPageResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }

    private static async Task<IResult> ListWorkItemsAsync(
        Guid id,
        [FromServices] IDepartmentInbox inbox,
        [FromServices] IIdentityProvider identityProvider,
        [FromServices] CursorCodec cursorCodec,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        CancellationToken ct)
    {
        var identity = identityProvider.GetCurrent();

        if (!identity.IsOperator && !identity.DepartmentIds.Contains(id.ToString(), StringComparer.Ordinal))
            throw new ForbiddenException("department_forbidden", "This department is outside your scope.");

        int size = Math.Clamp(pageSize ?? 25, 1, 100);

        CursorPayload? decoded;
        try { decoded = cursorCodec.TryDecode(cursor); }
        catch { throw new ValidationException("invalid_cursor", "Cursor is invalid."); }

        var items = await inbox.ListAsync(id, size + 1, decoded?.ReceivedAt, decoded?.Id, ct);

        bool hasMore = items.Count > size;
        var page = hasMore ? items.Take(size).ToList() : items.ToList();

        string? next = hasMore && page.Count > 0
            ? cursorCodec.Encode(new CursorPayload(page[^1].AvailableAt, page[^1].Id))
            : null;

        return Results.Ok(new WorkItemsPageResponse(
            page.Select(w => new WorkItemResponse(
                w.DispatchId,
                w.ContactId,
                w.AvailableAt,
                new ClassificationResponse(
                    w.CategoryCode,
                    w.Priority.ToWire(),
                    w.Subject,
                    w.AvailableAt,
                    null,
                    "automatic"),
                w.Read)).ToList(),
            next));
    }
}
