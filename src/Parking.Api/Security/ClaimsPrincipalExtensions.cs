using System.Security.Claims;

namespace Parking.Api.Security;

internal static class ClaimsPrincipalExtensions
{
    /// <summary>The caller's user id from the <c>sub</c> claim (decision F1-AUTH), if it is a GUID.</summary>
    public static Guid? ActorId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("sub"), out var id) ? id : null;
}
