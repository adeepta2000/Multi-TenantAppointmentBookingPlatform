using Slotly.Api.Errors;
using Slotly.Application.Common;

namespace Slotly.Api.Scheduling;

internal static class SchedulingResults
{
    public static async Task<IResult> ToOkAsync<T>(this Task<Result<T>> pending)
    {
        var result = await pending;
        return result.IsOk ? TypedResults.Ok(result.Value) : ApiProblems.From(result);
    }

    public static async Task<IResult> ToCreatedAsync<T>(this Task<Result<T>> pending)
    {
        var result = await pending;
        return result.IsOk ? TypedResults.Created((string?)null, result.Value) : ApiProblems.From(result);
    }

    public static async Task<IResult> ToNoContentAsync<T>(this Task<Result<T>> pending)
    {
        var result = await pending;
        return result.IsOk ? TypedResults.NoContent() : ApiProblems.From(result);
    }
}
