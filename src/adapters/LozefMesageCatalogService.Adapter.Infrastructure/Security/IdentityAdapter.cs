using System.Security.Claims;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.AspNetCore.Http;

namespace LozefMesageCatalogService.Adapter.Infrastructure.Security;

/// <summary>
/// Builds the authenticated identity from trusted JWT claims. The customer id is never taken from
/// the request body. Roles and departments come from the token issued by the trusted issuer.
/// </summary>
public sealed class HttpContextIdentityProvider(IHttpContextAccessor accessor) : IIdentityProvider
{
    public AuthenticatedIdentity GetCurrent()
    {
        var principal = accessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("Authentication is required.");

        string subject = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                         ?? principal.FindFirstValue("sub")
                         ?? throw new UnauthorizedAccessException("Missing subject claim.");

        string? customerId = principal.FindFirstValue("customer_id");

        var roles = principal.FindAll(ClaimTypes.Role)
            .Concat(principal.FindAll("role"))
            .Select(c => c.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var departments = principal.FindAll("department_ids")
            .SelectMany(c => c.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new AuthenticatedIdentity(subject, customerId, roles, departments);
    }
}

/// <summary>Anonymous identity provider used only by tests or explicitly authorized callers.</summary>
public sealed class StaticIdentityProvider(AuthenticatedIdentity identity) : IIdentityProvider
{
    public AuthenticatedIdentity GetCurrent() => identity;
}