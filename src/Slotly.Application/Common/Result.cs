namespace Slotly.Application.Common;

public enum ResultStatus
{
    Ok,

    /// <summary>Not found, or not visible to the caller. Mapped to 404, never 403.</summary>
    NotFound,

    /// <summary>The request conflicts with current state. Mapped to 409, naming <see cref="Result{T}.Code"/>.</summary>
    Conflict,

    /// <summary>The request breaks a rule. Mapped to 400/422, naming <see cref="Result{T}.Code"/>.</summary>
    Invalid,

    /// <summary>A credential or token was not accepted. Mapped to 401 with a deliberately generic message.</summary>
    Unauthorized,
}

/// <summary>An application operation's outcome: a value, or a status with the constraint that was hit.</summary>
public sealed record Result<T>(ResultStatus Status, T? Value, string? Code = null, string? Message = null)
{
    public bool IsOk => Status == ResultStatus.Ok;

    public static Result<T> Ok(T value) => new(ResultStatus.Ok, value);

    public static Result<T> NotFound() => new(ResultStatus.NotFound, default);

    public static Result<T> Conflict(string code, string message) => new(ResultStatus.Conflict, default, code, message);

    public static Result<T> Invalid(string code, string message) => new(ResultStatus.Invalid, default, code, message);

    /// <summary>The same failure as the outcome of a wider operation.</summary>
    public Result<TOther> FailureAs<TOther>() =>
        IsOk ? throw new InvalidOperationException("Only failures carry over.") : new(Status, default, Code, Message);

    public static Result<T> Unauthorized(string code) => new(ResultStatus.Unauthorized, default, code);
}
