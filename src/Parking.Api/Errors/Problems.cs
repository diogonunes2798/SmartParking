using Microsoft.AspNetCore.Http.HttpResults;
using Parking.Application.Common;
using Parking.Domain.Common;

namespace Parking.Api.Errors;

/// <summary>
/// Turns a use case's <see cref="DomainError"/> into ProblemDetails with its stable code:
/// <c>not-found</c> is 404, <c>validation-failed</c> 400, and every other rule or conflict 409
/// (spec section 8).
/// </summary>
internal static class Problems
{
    public static ProblemHttpResult From(DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);

        var status = error.Code switch
        {
            ApplicationErrors.NotFoundCode => StatusCodes.Status404NotFound,
            Domain.Common.ErrorCodes.ValidationFailed => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status409Conflict,
        };

        return TypedResults.Problem(
            statusCode: status,
            detail: error.Detail,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }

    public static ProblemHttpResult NotFound(string entity, Guid id) => From(ApplicationErrors.NotFound(entity, id));

    /// <summary>400 with a business code, for an input that is well formed but refers to the wrong thing.</summary>
    public static ProblemHttpResult BadRequest(string code, string detail) => TypedResults.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        detail: detail,
        extensions: new Dictionary<string, object?> { ["code"] = code });

    /// <summary>503 with a business code, when a dependency could not confirm the request.</summary>
    public static ProblemHttpResult ServiceUnavailable(string code, string detail) => TypedResults.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        detail: detail,
        extensions: new Dictionary<string, object?> { ["code"] = code });

    /// <summary>403 for a caller whose token has no user id in <c>sub</c>.</summary>
    public static ProblemHttpResult Forbidden() => TypedResults.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        detail: "The token does not identify a user.",
        extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.Forbidden });
}
