using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using StockAI.Auth.Data;

namespace StockAI.Auth.Services;

public record UserDto(int Id, string Username, string Email, string FullName, string Role);
public record AuthResponse(string Token, DateTime ExpiresAt, UserDto User);
public record LoginRequest([Required] string Username, [Required] string Password);
public record ProfileRequest([Required, MaxLength(100)] string FullName, [Required, EmailAddress, MaxLength(200)] string Email);
public record ChangePasswordRequest([Required] string CurrentPassword, [Required] string NewPassword);
public record AdminUserDto(int Id, string Username, string Email, string FullName, string Role, bool IsLocked,
    DateTime CreatedAt, DateTime? LastLoginAt, bool CanManage);
public record CreateUserRequest(
    [Required, RegularExpression("^[a-zA-Z0-9_.-]{3,32}$", ErrorMessage = "Tên đăng nhập 3–32 ký tự: chữ, số, _ . -")] string Username,
    [Required, EmailAddress, MaxLength(200)] string Email,
    [MaxLength(100)] string? FullName,
    [Required] string Password,
    string? Role);
public record UpdateUserRequest([Required, MaxLength(100)] string FullName, [Required, EmailAddress, MaxLength(200)] string Email, string? Role);
public record ResetPasswordRequest([Required] string NewPassword);
public record AuditDto(long Id, DateTime At, string Actor, string Action, string Target, string Detail, string Ip);

public static class Mapping
{
    public static UserDto ToDto(this AppUser u) => new(u.Id, u.Username, u.Email, u.FullName, u.Role);

    public static string? PasswordProblem(string pw) =>
        pw.Length < 8 ? "Mật khẩu tối thiểu 8 ký tự."
        : pw.Length > 128 ? "Mật khẩu tối đa 128 ký tự."
        : !pw.Any(char.IsLetter) || !pw.Any(char.IsDigit) ? "Mật khẩu cần có cả chữ và số."
        : null;
}

public class TokenService(IConfiguration config, SigningKeys keys)
{
    public AuthResponse Issue(AppUser user)
    {
        var expires = DateTime.UtcNow.AddHours(config.GetValue("Jwt:ExpiresHours", 24));
        var token = new JwtSecurityToken(
            issuer: config["Jwt:Issuer"],
            audience: config["Jwt:Audience"],
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.UniqueName, user.Username),
                new Claim("role", user.Role),
                new Claim("tv", user.TokenVersion.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ],
            expires: expires,
            signingCredentials: new SigningCredentials(keys.Private, SecurityAlgorithms.RsaSha256));
        return new AuthResponse(new JwtSecurityTokenHandler().WriteToken(token), expires, user.ToDto());
    }
}

public static class ClaimsExtensions
{
    public static int UserId(this ClaimsPrincipal user) => int.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
}
