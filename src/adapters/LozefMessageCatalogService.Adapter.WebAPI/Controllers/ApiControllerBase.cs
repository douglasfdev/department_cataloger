using Asp.Versioning;
using LozefMessageCatalogService.Adapter.WebAPI.Infrastructure;
using LozefMessageCatalogService.Core.Application.Contracts;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Application.Ports;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Controllers;

/// <summary>
/// Base API controller with common functionality: identity access, ETag handling, cursor parsing.
/// </summary>
[ApiController]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiVersion("1.0")]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    private readonly IIdentityProvider _identityProvider;

    protected ApiControllerBase(IIdentityProvider identityProvider)
    {
        _identityProvider = identityProvider;
    }

    /// <summary>Gets the current authenticated identity.</summary>
    protected AuthenticatedIdentity CurrentIdentity => _identityProvider.GetCurrent();

    /// <summary>Ensures the current identity has a customer ID (for client operations).</summary>
    protected void EnsureCustomerIdentity()
    {
        if (string.IsNullOrWhiteSpace(CurrentIdentity.CustomerId))
            throw new ForbiddenException("customer_identity_required", "A customer identity is required to submit a message.");
    }

    /// <summary>Ensures the current identity has operator role.</summary>
    protected void EnsureOperator()
    {
        if (!CurrentIdentity.IsOperator)
            throw new ForbiddenException("operator_required", "This operation requires the operator role.");
    }

    /// <summary>Ensures the current identity has access to the specified department.</summary>
    protected void EnsureDepartmentAccess(Guid departmentId)
    {
        if (!CurrentIdentity.IsOperator && !CurrentIdentity.DepartmentIds.Contains(departmentId.ToString(), StringComparer.Ordinal))
            throw new ForbiddenException("department_forbidden", "This department is outside your scope.");
    }

    /// <summary>Sets ETag header from entity version.</summary>
    protected void SetETag(ulong version) => Response.Headers.ETag = $"\"{version}\"";

    /// <summary>Parses If-Match header, throws PreconditionRequiredException if missing, ValidationException if invalid.</summary>
    protected ulong ParseIfMatch()
    {
        if (!Request.Headers.TryGetValue("If-Match", out var ifMatch))
            throw new PreconditionRequiredException();

        var raw = ifMatch.ToString().Trim();
        if (raw.StartsWith("W/", StringComparison.OrdinalIgnoreCase)) raw = raw[2..];
        raw = raw.Trim('"');

        if (!ulong.TryParse(raw, out var version))
            throw new ValidationException("invalid_if_match", "If-Match must contain the contact version.");

        return version;
    }

    /// <summary>Parses opaque cursor string to ulong (for history pagination).</summary>
    protected ulong? ParseCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return null;
        if (!ulong.TryParse(cursor, out var parsed))
            throw new ValidationException("invalid_cursor", "Cursor is invalid.");
        return parsed;
    }

    /// <summary>Creates Accepted result with location header.</summary>
    protected ActionResult<T> Accepted<T>(string location, T value) => StatusCode(StatusCodes.Status202Accepted, value);

    /// <summary>Creates Ok result.</summary>
    protected ActionResult<T> Ok<T>(T value) => base.Ok(value);

    /// <summary>Creates ProblemDetails for common error codes.</summary>
    protected static ObjectResult Problem(string code, string title, int status, string? detail = null)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://lozef.com/errors/{code}",
            Title = title,
            Status = status,
            Detail = detail,
            Instance = null
        };
        return new ObjectResult(problem) { StatusCode = status };
    }
}

/// <summary>
/// Exception thrown when If-Match header is required but missing (428).
/// </summary>
public sealed class PreconditionRequiredException : Exception
{
    public PreconditionRequiredException() : base("If-Match is required.") { }
}