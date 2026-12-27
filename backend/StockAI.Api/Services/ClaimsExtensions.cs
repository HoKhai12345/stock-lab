using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace StockAI.Api.Services;

// Token do microservice StockAI.Auth phát hành (RSA). API này chỉ đọc claim.
public static class ClaimsExtensions
{
    public static int UserId(this ClaimsPrincipal user) =>
        int.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static bool IsAdmin(this ClaimsPrincipal user) => user.IsInRole("Admin") || user.IsInRole("SuperAdmin");
}
