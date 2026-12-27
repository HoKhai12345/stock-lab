using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockAI.Auth.Data;
using StockAI.Auth.Services;

namespace StockAI.Auth.Controllers;

/// <summary>
/// Quản lý tài khoản (Admin trở lên).
/// - SuperAdmin: làm được mọi thứ với Admin và User (tạo, sửa, đổi quyền, khoá, đặt lại mật khẩu, xoá).
/// - Admin: chỉ quản lý User; không đụng Admin khác hay SuperAdmin, không cấp quyền Admin.
/// - Không ai sửa/khoá/xoá SuperAdmin qua đây, không ai tự khoá/xoá chính mình.
/// </summary>
[ApiController]
[Route("api/auth/users")]
[Authorize(Policy = "Admin")]
public class UsersController(AuthDbContext db, AuditService audit, StockApiClient stockApi) : ControllerBase
{
    private async Task<AppUser> MeAsync(CancellationToken ct) => (await db.Users.FindAsync([User.UserId()], ct))!;

    private static bool CanManage(AppUser actor, AppUser target) =>
        actor.Id != target.Id && target.Role != Roles.SuperAdmin
        && (actor.Role == Roles.SuperAdmin || (actor.Role == Roles.Admin && target.Role == Roles.User));

    /// <summary>Quyền được phép gán: SuperAdmin gán Admin/User, Admin chỉ gán User. Không ai gán SuperAdmin.</summary>
    private static bool CanAssign(AppUser actor, string role) =>
        role == Roles.User || (role == Roles.Admin && actor.Role == Roles.SuperAdmin);

    private static string? NormalizeRole(string? role) =>
        Roles.All.FirstOrDefault(r => string.Equals(r, role?.Trim(), StringComparison.OrdinalIgnoreCase));

    private AdminUserDto ToDto(AppUser u, AppUser actor) =>
        new(u.Id, u.Username, u.Email, u.FullName, u.Role, u.IsLocked, u.CreatedAt, u.LastLoginAt, CanManage(actor, u));

    [HttpGet]
    public async Task<ActionResult<List<AdminUserDto>>> List([FromQuery] string? q, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var s = q.Trim().ToLowerInvariant();
            query = query.Where(u => u.Username.Contains(s) || u.Email.Contains(s) || u.FullName.ToLower().Contains(s));
        }
        var users = await query.ToListAsync(ct);
        return users
            .OrderByDescending(u => Roles.Rank(u.Role)).ThenBy(u => u.Username)
            .Select(u => ToDto(u, me)).ToList();
    }

    [HttpPost]
    public async Task<ActionResult<AdminUserDto>> Create(CreateUserRequest req, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var role = NormalizeRole(req.Role ?? Roles.User);
        if (role is null) return BadRequest(new { message = "Quyền không hợp lệ." });
        if (!CanAssign(me, role)) return StatusCode(403, new { message = $"Bạn không được tạo tài khoản quyền {role}." });
        if (Mapping.PasswordProblem(req.Password) is { } problem) return BadRequest(new { message = problem });

        var username = req.Username.Trim().ToLowerInvariant();
        var email = req.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Username == username || u.Email == email || u.Username == email || u.Email == username, ct))
            return Conflict(new { message = "Tên đăng nhập hoặc email đã tồn tại." });

        var user = new AppUser
        {
            Username = username,
            Email = email,
            FullName = string.IsNullOrWhiteSpace(req.FullName) ? username : req.FullName.Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password),
            Role = role,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(HttpContext, me, "user.create", user, $"role={role}", ct);
        return ToDto(user, me);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<AdminUserDto>> Update(int id, UpdateUserRequest req, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var user = await db.Users.FindAsync([id], ct);
        if (user is null) return NotFound(new { message = "Không tìm thấy tài khoản." });
        if (!CanManage(me, user)) return StatusCode(403, new { message = "Bạn không có quyền sửa tài khoản này." });

        var email = req.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Id != id && (u.Email == email || u.Username == email), ct))
            return Conflict(new { message = "Email đã được dùng cho tài khoản khác." });

        var changes = new List<string>();
        if (req.Role is not null)
        {
            var role = NormalizeRole(req.Role);
            if (role is null) return BadRequest(new { message = "Quyền không hợp lệ." });
            if (role != user.Role)
            {
                if (!CanAssign(me, role)) return StatusCode(403, new { message = $"Bạn không được cấp quyền {role}." });
                changes.Add($"role {user.Role}→{role}");
                user.Role = role;
                user.TokenVersion++; // đăng nhập lại để nhận quyền mới
            }
        }
        if (user.Email != email) changes.Add($"email→{email}");
        if (user.FullName != req.FullName.Trim()) changes.Add("fullName");
        user.Email = email;
        user.FullName = req.FullName.Trim();
        await db.SaveChangesAsync(ct);
        if (changes.Count > 0) await audit.LogAsync(HttpContext, me, "user.update", user, string.Join(", ", changes), ct);
        return ToDto(user, me);
    }

    [HttpPost("{id:int}/lock")]
    public Task<ActionResult<AdminUserDto>> Lock(int id, CancellationToken ct) => SetLocked(id, true, ct);

    [HttpPost("{id:int}/unlock")]
    public Task<ActionResult<AdminUserDto>> Unlock(int id, CancellationToken ct) => SetLocked(id, false, ct);

    private async Task<ActionResult<AdminUserDto>> SetLocked(int id, bool locked, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var user = await db.Users.FindAsync([id], ct);
        if (user is null) return NotFound(new { message = "Không tìm thấy tài khoản." });
        if (!CanManage(me, user)) return StatusCode(403, new { message = "Bạn không có quyền với tài khoản này." });
        if (user.IsLocked != locked)
        {
            user.IsLocked = locked;
            user.TokenVersion++; // khoá: đăng xuất ngay mọi phiên
            await db.SaveChangesAsync(ct);
            await audit.LogAsync(HttpContext, me, locked ? "user.lock" : "user.unlock", user, "", ct);
        }
        return ToDto(user, me);
    }

    [HttpPost("{id:int}/reset-password")]
    public async Task<ActionResult<AdminUserDto>> ResetPassword(int id, ResetPasswordRequest req, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var user = await db.Users.FindAsync([id], ct);
        if (user is null) return NotFound(new { message = "Không tìm thấy tài khoản." });
        if (!CanManage(me, user)) return StatusCode(403, new { message = "Bạn không có quyền với tài khoản này." });
        if (Mapping.PasswordProblem(req.NewPassword) is { } problem) return BadRequest(new { message = problem });
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.NewPassword);
        user.TokenVersion++;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(HttpContext, me, "user.reset-password", user, "", ct);
        return ToDto(user, me);
    }

    /// <summary>Xoá tài khoản cùng toàn bộ dữ liệu (danh mục, lệnh, AI, danh mục thật...). Không hoàn tác được.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var me = await MeAsync(ct);
        var user = await db.Users.FindAsync([id], ct);
        if (user is null) return NotFound(new { message = "Không tìm thấy tài khoản." });
        if (!CanManage(me, user)) return StatusCode(403, new { message = "Bạn không có quyền xoá tài khoản này." });

        // Khoá trước để tài khoản không thao tác thêm trong lúc xoá dữ liệu
        user.IsLocked = true;
        user.TokenVersion++;
        await db.SaveChangesAsync(ct);

        var (ok, error) = await stockApi.PurgeUserDataAsync(id, Request.Headers.Authorization.ToString(), ct);
        if (!ok) return StatusCode(502, new { message = $"Đã khoá tài khoản nhưng chưa xoá được dữ liệu: {error}" });

        var name = user.Username;
        db.Users.Remove(user);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(HttpContext, me, "user.delete", null, $"{name} (id {id})", ct);
        return NoContent();
    }

    [HttpGet("~/api/auth/audit")]
    public async Task<ActionResult<List<AuditDto>>> Audit([FromQuery] int take = 100, CancellationToken ct = default) =>
        await db.Audit.AsNoTracking().OrderByDescending(a => a.Id).Take(Math.Clamp(take, 1, 500))
            .Select(a => new AuditDto(a.Id, a.At, a.Actor, a.Action, a.Target, a.Detail, a.Ip)).ToListAsync(ct);
}
