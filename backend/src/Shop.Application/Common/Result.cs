namespace Shop.Application.Common;

public enum ErrorType
{
    Validation,
    NotFound,
    Conflict,
    Unauthorized,
    Forbidden
}

public sealed record Error(string Code, string Message, ErrorType Type);

public static class Errors
{
    public static Error Validation(string message, string code = "validation") => new(code, message, ErrorType.Validation);
    public static Error NotFound(string message, string code = "not_found") => new(code, message, ErrorType.NotFound);
    public static Error Conflict(string message, string code = "conflict") => new(code, message, ErrorType.Conflict);
    public static Error Unauthorized(string message = "Требуется вход в систему.", string code = "unauthorized") => new(code, message, ErrorType.Unauthorized);
    public static Error Forbidden(string message = "Недостаточно прав.", string code = "forbidden") => new(code, message, ErrorType.Forbidden);
}

public readonly record struct Unit
{
    public static readonly Unit Value = new();
}

/// <summary>Результат сценария: либо значение, либо ошибка. Бизнес-ошибки не выбрасываются исключениями.</summary>
public sealed class Result<T>
{
    private Result(T? value, Error? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }
    public Error? Error { get; }
    public bool IsSuccess => Error is null;

    public static Result<T> Success(T value) => new(value, null);
    public static Result<T> Failure(Error error) => new(default, error);

    public static implicit operator Result<T>(T value) => Success(value);
    public static implicit operator Result<T>(Error error) => Failure(error);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);
