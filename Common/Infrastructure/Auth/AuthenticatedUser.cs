using System.Globalization;
using System.Security.Claims;

namespace Common.Infrastructure.Auth;

public static class AuthenticatedUser
{
    public const string AdminRole = "admin";

    public static bool TryGetId(ClaimsPrincipal principal, out long userId)
    {
        userId = default;

        return principal.Identity is ClaimsIdentity { IsAuthenticated: true } identity
            && long.TryParse(identity.FindFirst(ClaimTypes.NameIdentifier)?.Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out userId)
            && userId > 0;
    }
}
