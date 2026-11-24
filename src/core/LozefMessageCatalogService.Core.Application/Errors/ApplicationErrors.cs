namespace LozefMessageCatalogService.Core.Application.Errors;

/// <summary>Application-level failures that map to specific HTTP statuses at the boundary.</summary>
public sealed class ConflictException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class NotFoundException(string message) : Exception(message);

public sealed class PreconditionFailedException(string message) : Exception(message);

public sealed class ValidationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class ForbiddenException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}