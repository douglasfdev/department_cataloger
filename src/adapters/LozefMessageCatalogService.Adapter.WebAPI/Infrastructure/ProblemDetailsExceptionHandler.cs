using System.Diagnostics;
using LozefMessageCatalogService.Core.Application.Errors;
using LozefMessageCatalogService.Core.Domain.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace LozefMessageCatalogService.Adapter.WebAPI.Infrastructure;

/// <summary>
/// Maps application/domain exceptions to RFC 9457 problem+json with a stable machine code and the
/// trace id. Never leaks stack traces, secrets or raw model output.
/// </summary>
public sealed class ProblemDetailsExceptionHandler(
    ILogger<ProblemDetailsExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, code, title) = Map(exception);

        if (status >= 500)
            logger.LogError(exception, "Unhandled error {Code}", code);
        else
            logger.LogInformation("Request failed with {Code} ({Status}).", code, status);

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Type = $"https://httpstatuses.io/{status}",
            Instance = httpContext.Request.Path
        };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        if (exception is ValidationException validation)
        {
            problem.Extensions["errors"] = new Dictionary<string, string[]>
            {
                ["request"] = new[] { validation.Message }
            };
        }
        else if (exception is DomainException domain)
        {
            problem.Extensions["errors"] = new Dictionary<string, string[]>
            {
                ["request"] = new[] { domain.Message }
            };
        }

        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(
            problem, options: null, contentType: "application/problem+json", cancellationToken);
        return true;
    }

    private static (int Status, string Code, string Title) Map(Exception exception) => exception switch
    {
        UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, "unauthorized", "Authentication required."),
        ForbiddenException forbidden => (StatusCodes.Status403Forbidden, forbidden.Code, "Operation not permitted."),
        NotFoundException => (StatusCodes.Status404NotFound, "not_found", "Resource not found."),
        ConflictException conflict => (StatusCodes.Status409Conflict, conflict.Code, "Conflict."),
        PreconditionFailedException => (StatusCodes.Status412PreconditionFailed, "precondition_failed", "Version mismatch."),
        LozefMessageCatalogService.Adapter.WebAPI.Endpoints.PreconditionRequiredException
            => (StatusCodes.Status428PreconditionRequired, "precondition_required", "If-Match is required."),
        ValidationException validation => (StatusCodes.Status422UnprocessableEntity, validation.Code, "Invalid request."),
        DomainException domain => (StatusCodes.Status422UnprocessableEntity, domain.Code, "Invalid request."),
        InvalidOperationException => (StatusCodes.Status409Conflict, "invalid_state", "Operation not allowed in current state."),
        BadHttpRequestException bad when bad.StatusCode == StatusCodes.Status413PayloadTooLarge
            => (StatusCodes.Status413PayloadTooLarge, "payload_too_large", "Request body too large."),
        BadHttpRequestException => (StatusCodes.Status400BadRequest, "invalid_body", "Malformed request."),
        System.Text.Json.JsonException => (StatusCodes.Status422UnprocessableEntity, "invalid_body", "Malformed request body."),
        TaskCanceledException => (StatusCodes.Status503ServiceUnavailable, "unavailable", "Dependency unavailable."),
        _ => (StatusCodes.Status500InternalServerError, "internal_error", "Unexpected error.")
    };
}
