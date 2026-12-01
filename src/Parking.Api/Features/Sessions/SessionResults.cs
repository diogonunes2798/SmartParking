using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Api.Errors;
using Parking.Domain.Common;
using Parking.Domain.Sessions;

namespace Parking.Api.Features.Sessions;

internal static class SessionResults
{
    public static Results<Ok<SessionResponse>, ProblemHttpResult> Ok(Result<ParkingSession> result) =>
        result.IsSuccess ? TypedResults.Ok(SessionResponse.From(result.Value)) : Problems.From(result.Error!);
}
