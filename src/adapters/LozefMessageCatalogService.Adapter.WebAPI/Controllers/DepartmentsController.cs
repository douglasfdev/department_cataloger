using Asp.Versioning;
using LozefMesageCatalogService.Adapter.Infrastructure.Security;
using LozefMessageCatalogService.Adapter.WebAPI.Infrastructure;
using LozefMessageCatalogService.Core.Application.Contracts;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Controllers;

/// <summary>
/// Department inbox/work-items endpoints.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/departments")]
[ApiVersion("1.0")]
[Produces("application/json")]
[Tags("Departments")]
public sealed class DepartmentsController : ApiControllerBase
{
    private readonly IDepartmentInbox _inbox;
    private readonly CursorCodec _cursorCodec;

    public DepartmentsController(
        IIdentityProvider identityProvider,
        IDepartmentInbox inbox,
        CursorCodec cursorCodec)
        : base(identityProvider)
    {
        _inbox = inbox;
        _cursorCodec = cursorCodec;
    }

    /// <summary>
    /// Lists work items for a department with cursor-based pagination.
    /// </summary>
    /// <param name="id">Department identifier.</param>
    /// <param name="pageSize">Page size (1-100, default 25).</param>
    /// <param name="cursor">Opaque cursor for pagination.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Paginated work items.</returns>
    /// <response code="200">Page of work items.</response>
    /// <response code="403">Access denied (not operator and not member of department).</response>
    /// <response code="422">Invalid cursor.</response>
    [HttpGet("{id:guid}/work-items")]
    [ProducesResponseType<WorkItemsPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<WorkItemsPageResponse>> ListWorkItems(
        Guid id,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        CancellationToken ct)
    {
        EnsureDepartmentAccess(id);

        int size = Math.Clamp(pageSize ?? 25, 1, 100);

        CursorPayload? decoded;
        try { decoded = _cursorCodec.TryDecode(cursor); }
        catch { throw new ValidationException("invalid_cursor", "Cursor is invalid."); }

        var items = await _inbox.ListAsync(id, size + 1, decoded?.ReceivedAt, decoded?.Id, ct);

        bool hasMore = items.Count > size;
        var page = hasMore ? items.Take(size).ToList() : items.ToList();

        string? next = hasMore && page.Count > 0
            ? _cursorCodec.Encode(new CursorPayload(page[^1].AvailableAt, page[^1].Id))
            : null;

        return Ok(new WorkItemsPageResponse(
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