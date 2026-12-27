using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using StockAI.Auth.Data;
using StockAI.Auth.Services;

namespace StockAI.Auth.Controllers;

/// <summary>Đăng nhập và hồ sơ cá nhân. Không có đăng ký công khai: tài khoản do Admin/SuperAdmin tạo.</summary>
[ApiController]
[Route("api/auth")]
public class AuthController(AuthDbContext db, TokenService tokens, AuditService audit) : ControllerBase
{
    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest req, CancellationToken ct)
    {
        var name = req.Username.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == name || u.Email == name, ct);
        if (user is null || !BCrypt.Net.BCrypt.Verify(req.Password, user.PasswordHash))
            return Unauthorized(new { message = "Sai tên đăng nhập hoặc mật khẩu." });
        if (user.IsLocked)
            return StatusCode(403, new { message = "Tài khoản đã bị khoá. Liên hệ quản trị viên." });
        user.LastLoginAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return tokens.Issue(user);
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> Me(CancellationToken ct)
    {
        var user = await db.Users.FindAsync([User.UserId()], ct);
        return user is null ? NotFound() : user.ToDto();
    }

    [Authorize]
    [HttpPut("me")]
    public async Task<ActionResult<UserDto>> UpdateProfile(ProfileRequest req, CancellationToken ct)
    {
        var user = await db.Users.FindAsync([User.UserId()], ct);
        if (user is null) return NotFound();
        var email = req.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Id != user.Id && (u.Email == email || u.Username == email), ct))
            return Conflict(new { message = "Email đã được dùng cho tài khoản khác." });
        user.FullName = req.FullName.Trim();
        user.Email = email;
        await db.SaveChangesAsync(ct);
        return user.ToDto();
    }

    /// <summary>Đổi mật khẩu: mọi phiên đăng nhập khác bị đăng xuất, trả token mới cho phiên này.</summary>
    [Authorize]
    [HttpPost("me/password")]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<AuthResponse>> ChangePassword(ChangePasswordRequest req, CancellationToken ct)
    {
        var user = await db.Users.FindAsync([User.UserId()], ct);
        if (user is null) return NotFound();
        if (!BCrypt.Net.BCrypt.Verify(req.CurrentPassword, user.PasswordHash))
            return BadRequest(new { message = "Mật khẩu hiện tại không đúng." });
        if (Mapping.PasswordProblem(req.NewPassword) is { } problem) return BadRequest(new { message = problem });
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        user.TokenVersion++;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(HttpContext, user, "password.change", user, "", ct);
        return tokens.Issue(user);
    }
}

/// <summary>Khoá công khai cho các service khác kiểm tra JWT (chuẩn OpenID discovery + JWKS).</summary>
[ApiController]
[Route("api/auth/.well-known")]
public class KeysController(SigningKeys keys, IConfiguration config) : ControllerBase
{
    [HttpGet("jwks.json")]
    public IActionResult Jwks() => Ok(keys.Jwks());

    [HttpGet("openid-configuration")]
    public IActionResult Discovery() => Ok(new Dictionary<string, object>
    {
        ["issuer"] = config["Jwt:Issuer"]!,
        ["jwks_uri"] = $"{Request.Scheme}://{Request.Host}/api/auth/.well-known/jwks.json",
        ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
    });
}
