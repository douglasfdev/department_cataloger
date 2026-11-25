using Asp.Versioning;
using LozefMessageCatalogService.Core.Application.Ports;
using LozefMessageCatalogService.Core.Application.Queries;
using LozefMessageCatalogService.Core.Domain.Contacts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/operator/contact-reviews")]
[Authorize(Roles = "operator")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ContactReviewsController(
    IIdentityProvider identity, IContactReviewQuery query, GetCatalog catalog) : ApiControllerBase(identity)
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool pendingOnly = true,
        [FromQuery] string? cursor = null, CancellationToken ct = default)
    {
        EnsureOperator();
        var page = await catalog.ListAsync(CurrentIdentity,
            new CatalogFilter(null, null, null, pendingOnly ? ContactStatus.PendingReview : null,
                null, null, null, null), 25, cursor, ct);
        return new OkObjectResult(page);
    }

    [HttpGet("categories")]
    public async Task<IActionResult> Categories(CancellationToken ct)
    {
        EnsureOperator();
        return new OkObjectResult(await query.GetCategoriesAsync(ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        EnsureOperator();
        var details = await query.GetAsync(id, ct);
        if (details is null) return NotFound();
        SetETag(details.Version);
        return new OkObjectResult(details);
    }
}
