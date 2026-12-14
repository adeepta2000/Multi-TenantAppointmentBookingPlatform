using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Net.Http.Headers;
using Slotly.Application.Abstractions.Tenancy;

namespace Slotly.Api.Errors;

/// <summary>
/// The API's shared problem responses. Every "not found" goes through <see cref="NotFound"/>, so a
/// record that does not exist and a record that belongs to another tenant produce byte-for-byte the
/// same response (apart from the trace id). 404, never 403: a 403 confirms the record exists.
/// </summary>
public static class ApiProblems
{
    public static IResult NotFound() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Not Found",
            detail: "The requested resource was not found.");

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
