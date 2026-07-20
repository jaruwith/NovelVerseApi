using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using NovelVerse.Application.Common.Exceptions;

namespace NovelVerse.Api.Extensions;

public static class IdentityClaimsExtensions
{
    public static Guid GetUserId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(value, out var userId)
            ? userId
            : throw new UnauthorizedAccessException("The access token subject is invalid.");
    }
}
