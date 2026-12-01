namespace Parking.Api.Errors;

/// <summary>
/// Stable general error codes (spec section 8; decision F1-AUTH). Business codes
/// use the <c>&lt;module&gt;.&lt;reason&gt;</c> form and live with their feature.
/// </summary>
internal static class ErrorCodes
{
    public const string ValidationFailed = "validation-failed";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string NotFound = "not-found";
    public const string MethodNotAllowed = "method-not-allowed";
    public const string ServiceUnavailable = "service-unavailable";
    public const string ServerError = "server-error";
    public const string RequestFailed = "request-failed";

    public static string ForStatus(int status) => status switch
    {
        StatusCodes.Status400BadRequest => ValidationFailed,
        StatusCodes.Status401Unauthorized => Unauthorized,
        StatusCodes.Status403Forbidden => Forbidden,
        StatusCodes.Status404NotFound => NotFound,
        StatusCodes.Status405MethodNotAllowed => MethodNotAllowed,
        StatusCodes.Status503ServiceUnavailable => ServiceUnavailable,
        >= 500 => ServerError,
        _ => RequestFailed,
    };
}
