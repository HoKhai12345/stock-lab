using Microsoft.EntityFrameworkCore;

namespace StockAI.Auth.Data;

/// <summary>Vai trò: SuperAdmin (tài khoản gốc, duy nhất) &gt; Admin &gt; User.</summary>
public static class Roles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string Admin = "Admin";
    public const string User = "User";
    public static readonly string[] All = [SuperAdmin, Admin, User];

    public static int Rank(string role) => role switch { SuperAdmin => 3, Admin => 2, _ => 1 };
    public static bool IsAdmin(string role) => Rank(role) >= 2;
}

/// <summary>
/// Bảng auth."Users" — dùng chung DB với StockAI.Api (các bảng danh mục khoá ngoại tới Users.Id).
/// Service auth là nơi DUY NHẤT tạo/sửa/xoá tài khoản; API chính chỉ đọc.
/// </summary>
public class AppUser
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string Role { get; set; } = Roles.User;
    public bool IsLocked { get; set; }
    /// <summary>Tăng khi khoá / đổi mật khẩu / đổi quyền: mọi token cũ (claim "tv") hết hiệu lực ngay.</summary>
    public int TokenVersion { get; set; }
    public DateTime? LastLoginAt { get; set; }
}

/// <summary>Nhật ký thao tác quản trị (tạo, khoá, đổi quyền, xoá tài khoản...).</summary>
public class AuditLog
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public int? ActorId { get; set; }
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public int? TargetId { get; set; }
    public string Target { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Ip { get; set; } = "";
}

public class AuthDbContext(DbContextOptions<AuthDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AuditLog> Audit => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema("auth");
        b.Entity<AppUser>(e =>
        {
            e.ToTable("Users");
            e.HasIndex(x => x.Username).IsUnique();
            e.HasIndex(x => x.Email).IsUnique();
        });
        b.Entity<AuditLog>(e =>
        {
            e.ToTable("AuditLogs");
            e.HasIndex(x => x.At);
        });
    }
}

public static class AuthSchema
{
    /// <summary>
    /// Nâng cấp schema dùng chung (chạy ở cả API chính và service auth, ai khởi động trước cũng được):
    /// chuyển bảng Users sang schema auth, thêm cột phân quyền. Khoá advisory để 2 service không chạy chồng.
    /// </summary>
    public const string UsersUpgradeSql = """
        SELECT pg_advisory_xact_lock(727001);
        CREATE SCHEMA IF NOT EXISTS auth;
        DO $$ BEGIN
          IF to_regclass('public."Users"') IS NOT NULL AND to_regclass('auth."Users"') IS NULL THEN
            ALTER TABLE public."Users" SET SCHEMA auth;
          END IF;
        END $$;
        ALTER TABLE auth."Users" ADD COLUMN IF NOT EXISTS "Role" text NOT NULL DEFAULT 'User';
        ALTER TABLE auth."Users" ADD COLUMN IF NOT EXISTS "IsLocked" boolean NOT NULL DEFAULT false;
        ALTER TABLE auth."Users" ADD COLUMN IF NOT EXISTS "TokenVersion" integer NOT NULL DEFAULT 0;
        ALTER TABLE auth."Users" ADD COLUMN IF NOT EXISTS "LastLoginAt" timestamp with time zone NULL;
        """;

    public static async Task InitAsync(AuthDbContext db, IConfiguration config, ILogger log, bool sharedDb, CancellationToken ct)
    {
        if (sharedDb)
        {
            // Dùng chung DB với VPS: không đổi schema / tài khoản của server, chỉ kiểm tra server đã có bản mới
            var ok = await db.Database.SqlQueryRaw<bool>(
                """SELECT (to_regclass('auth."Users"') IS NOT NULL AND to_regclass('auth."AuditLogs"') IS NOT NULL) AS "Value" """).SingleAsync(ct);
            if (!ok) throw new InvalidOperationException(
                "DB server chưa có bản có microservice auth. Deploy VPS trước (deploy.ps1), rồi mới chạy local với DB server.");
            return;
        }

        // DB mới tinh: API chính tạo toàn bộ bảng bằng EnsureCreated (chỉ chạy khi DB chưa có bảng nào),
        // nên service auth phải đợi API tạo xong rồi mới tạo bảng của mình.
        for (var i = 0; ; i++)
        {
            try
            {
                var ready = await db.Database.SqlQueryRaw<bool>(
                    """SELECT (to_regclass('public."Stocks"') IS NOT NULL) AS "Value" """).SingleAsync(ct);
                if (ready) break;
            }
            catch (Exception ex) when (i < 60) { log.LogWarning("Chưa kết nối được DB: {Msg}", ex.Message); }
            if (i >= 60) throw new InvalidOperationException("Chờ API chính tạo bảng quá 5 phút.");
            log.LogInformation("Đợi StockAI.Api tạo bảng...");
            await Task.Delay(5000, ct);
        }

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.Database.ExecuteSqlRawAsync(UsersUpgradeSql, ct);
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS auth."AuditLogs" (
                    "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    "At" timestamp with time zone NOT NULL,
                    "ActorId" integer NULL,
                    "Actor" text NOT NULL,
                    "Action" text NOT NULL,
                    "TargetId" integer NULL,
                    "Target" text NOT NULL,
                    "Detail" text NOT NULL,
                    "Ip" text NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_AuditLogs_At" ON auth."AuditLogs" ("At");
                """, ct);
            await tx.CommitAsync(ct);
        }

        // Tài khoản gốc: luôn là SuperAdmin, không bị khoá. Chỉ có một SuperAdmin.
        var rootName = (config["Auth:RootUsername"] ?? "khaihq").Trim().ToLowerInvariant();
        var root = await db.Users.FirstOrDefaultAsync(u => u.Username == rootName, ct);
        if (root is null)
        {
            var pw = config["Auth:RootPassword"];
            if (await db.Users.AnyAsync(u => u.Role == Roles.SuperAdmin, ct)) return;
            if (string.IsNullOrWhiteSpace(pw))
            {
                log.LogWarning("Chưa có tài khoản gốc '{Root}'. Đặt Auth:RootPassword (user-secrets / biến môi trường Auth__RootPassword) rồi khởi động lại để tạo.", rootName);
                return;
            }
            root = new AppUser { Username = rootName, Email = $"{rootName}@stockai.local", FullName = rootName, PasswordHash = BCrypt.Net.BCrypt.HashPassword(pw) };
            db.Users.Add(root);
            log.LogInformation("Đã tạo tài khoản gốc {Root}", rootName);
        }
        if (root.Role != Roles.SuperAdmin || root.IsLocked)
        {
            root.Role = Roles.SuperAdmin;
            root.IsLocked = false;
            root.TokenVersion++;
        }
        // Không để SuperAdmin thứ hai tồn tại
        await db.Users.Where(u => u.Role == Roles.SuperAdmin && u.Username != rootName)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, Roles.Admin).SetProperty(u => u.TokenVersion, u => u.TokenVersion + 1), ct);
        await db.SaveChangesAsync(ct);
    }
}
