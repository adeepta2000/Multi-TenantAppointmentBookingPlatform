using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Slotly.Api.Observability;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Application.Common;
using Slotly.Domain.Common;
using Slotly.Infrastructure.Persistence;

namespace Slotly.Api.Errors;

/// <summary>
/// The API's shared problem responses. Every "not found" goes through <see cref="NotFound"/>, so a
/// record that does not exist and a record that belongs to another tenant produce byte-for-byte the
/// same response (apart from the trace and correlation ids). 404, never 403: a 403 confirms the record exists.
/// <para>Every other problem names the constraint it hit in a <c>code</c> extension.</para>
/// </summary>
public static class ApiProblems
{
    public const string CodeExtension = "code";

    public static IResult NotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Not Found",
            detail: "The requested resource was not found.");

    public static IResult Forbidden(string code, string detail) =>
        Problem(StatusCodes.Status403Forbidden, "Forbidden", code, detail);

    public static IResult Problem(int status, string title, string code, string detail, params (string Name, object? Value)[] extensions) =>
        TypedResults.Problem(
            statusCode: status,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?>(extensions.Select(e => KeyValuePair.Create(e.Name, e.Value))) { [CodeExtension] = code });

    /// <summary>Maps an application <see cref="Result{T}"/> failure to its ProblemDetails.</summary>
    public static IResult From<T>(Result<T> result) => result.Status switch
    {
        ResultStatus.NotFound => NotFound(),
        ResultStatus.Conflict => Problem(StatusCodes.Status409Conflict, "Conflict", result.Code!, result.Message!),
        ResultStatus.Invalid => Problem(StatusCodes.Status400BadRequest, "Bad Request", result.Code!, result.Message!),
        ResultStatus.Unauthorized => Problem(StatusCodes.Status401Unauthorized, "Unauthorized", result.Code!, "The credentials or token were not accepted."),
        _ => throw new InvalidOperationException("Only failures map to a problem."),
    };

    /// <summary>
    /// The one answer to a failed sign-in: wrong email, wrong password, inactive or locked account, or an
    /// unknown business all look the same, so the response reveals nothing about which accounts exist.
    /// </summary>
    public static IResult InvalidCredentials() =>
        Problem(
            StatusCodes.Status401Unauthorized,
            "Unauthorized",
            "auth.invalid_credentials",
            "The email or password is incorrect, or the account is temporarily locked after too many failed attempts.");

    /// <summary>401 for credentials that are invalid, or valid but for a different tenant than the request's.</summary>
    public static async Task WriteInvalidCredentialsAsync(HttpContext context)
    {
        context.Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer error=\"invalid_token\"";
        await TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Unauthorized",
                detail: "The credentials presented are not valid for this business.")
            .ExecuteAsync(context);
    }

    /// <summary>Adds the trace and correlation ids to every ProblemDetails the API writes.</summary>
    public static void Customize(ProblemDetailsContext context)
    {
        var extensions = context.ProblemDetails.Extensions;
        extensions.TryAdd("traceId", Activity.Current?.Id ?? context.HttpContext.TraceIdentifier);
        if (context.HttpContext.GetCorrelationId() is { } correlationId)
        {
            extensions.TryAdd("correlationId", correlationId);
        }
    }
}

/// <summary>
/// Maps tenant-isolation exceptions to the uniform 404 at the HTTP edge. A write that the SaveChanges
/// interceptor refused, or tenant-scoped work attempted with no tenant, must look exactly like a
/// missing record from outside. (The interceptor has already logged the violation as a security event.)
/// </summary>
public sealed class TenantIsolationExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not (TenantIsolationViolationException or TenantNotResolvedException))
        {
            return false;
        }

        await ApiProblems.NotFound().ExecuteAsync(httpContext);
        return true;
    }
}

/// <summary>A domain rule was broken: 400, naming the rule (e.g. <c>role.name_reserved</c>).</summary>
public sealed class DomainExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not DomainException domain)
        {
            return false;
        }

        await ApiProblems.Problem(StatusCodes.Status400BadRequest, "Bad Request", domain.Code, domain.Message).ExecuteAsync(httpContext);
        return true;
    }
}

/// <summary>Optimistic concurrency (RowVersion), lost insert races and malformed requests.</summary>
public sealed class RequestConflictExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            DbUpdateConcurrencyException => ApiProblems.Problem(
                StatusCodes.Status409Conflict, "Conflict", "concurrency.conflict", "The record was changed by someone else. Reload it and try again."),

            // Two requests added the same row at once. Services name the constraint where a user can cause it alone.
            DbUpdateException duplicate when SqlErrors.IsUniqueViolation(duplicate) => ApiProblems.Problem(
                StatusCodes.Status409Conflict, "Conflict", "concurrency.duplicate", "The same record was just added by someone else. Reload and try again."),
            BadHttpRequestException bad => ApiProblems.Problem(
                bad.StatusCode, "Bad Request", "request.malformed", "The request could not be read. Check the body and parameters."),
            _ => null,
        };

        if (problem is null)
        {
            return false;
        }

        await problem.ExecuteAsync(httpContext);
        return true;
    }
}

/// <summary>
/// The last resort: a 500 ProblemDetails with the correlation id, never a stack trace or a raw
/// exception message, logged with the full exception.
/// </summary>
public sealed partial class UnhandledExceptionHandler(ILogger<UnhandledExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        LogUnhandled(logger, exception, httpContext.Request.Method, httpContext.Request.Path);
        await ApiProblems.Problem(
                StatusCodes.Status500InternalServerError,
                "Internal Server Error",
                "server.unexpected",
                "Something went wrong on our side. Quote the correlation id if you contact support.")
            .ExecuteAsync(httpContext);
        return true;
    }

    [LoggerMessage(EventId = 5000, Level = LogLevel.Error, Message = "Unhandled exception for {Method} {Path}.")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string method, string path);
}
