using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using StockAI.Auth.Data;
using StockAI.Auth.Services;

// StockAI.Auth — microservice xác thực & phân quyền: đăng nhập, ký JWT (RSA), quản lý tài khoản.
// API chính (StockAI.Api) chỉ kiểm tra token bằng khoá công khai lấy từ /api/auth/.well-known/jwks.json.
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } port)
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// Chuỗi kết nối: DATABASE_URL (Docker) > ConnectionStrings:Default (user-secrets dùng chung với API)
// > dev: lấy từ backend/StockAI.Api/appsettings.json để 2 service luôn trỏ cùng một DB.
var conn = Environment.GetEnvironmentVariable("DATABASE_URL") is { Length: > 0 } url ? url : config.GetConnectionString("Default");
// Workers:Enabled=false (như API chính) = máy local dùng chung DB với VPS → không tự đổi schema của server
var sharedDb = config["Workers:Enabled"] is { } w && !bool.Parse(w);
if (string.IsNullOrEmpty(conn) && builder.Environment.IsDevelopment())
{
    var sibling = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "StockAI.Api", "appsettings.json"));
    var siblingCfg = new ConfigurationBuilder().AddJsonFile(sibling, optional: true).Build();
    conn = siblingCfg.GetConnectionString("Default");
    if (config["Workers:Enabled"] is null) sharedDb = !siblingCfg.GetValue("Workers:Enabled", true);
}
if (string.IsNullOrEmpty(conn)) throw new InvalidOperationException("Thiếu chuỗi kết nối DB (DATABASE_URL hoặc ConnectionStrings:Default).");
builder.Services.AddDbContext<AuthDbContext>(o => o.UseNpgsql(DbUrl.ToNpgsql(conn)));

builder.Services.AddSingleton<SigningKeys>();
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddHttpClient<StockApiClient>(c =>
{
    c.BaseAddress = new Uri(config["Services:ApiUrl"]!.TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(60);
});

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<SigningKeys>((o, keys) =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = config["Jwt:Issuer"],
            ValidAudience = config["Jwt:Audience"],
            IssuerSigningKey = keys.Public,
            NameClaimType = "unique_name",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromMinutes(1),
        };
        o.Events = new JwtBearerEvents
        {
            // Token còn hạn nhưng tài khoản đã bị khoá / đổi mật khẩu / đổi quyền / xoá → từ chối
            OnTokenValidated = async ctx =>
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<AuthDbContext>();
                var id = int.TryParse(ctx.Principal?.FindFirst("sub")?.Value, out var v) ? v : 0;
                var tv = ctx.Principal?.FindFirst("tv")?.Value;
                var u = await db.Users.AsNoTracking().Where(x => x.Id == id)
                    .Select(x => new { x.IsLocked, x.TokenVersion, x.Role }).FirstOrDefaultAsync();
                if (u is null || u.IsLocked || u.TokenVersion.ToString() != tv || ctx.Principal?.FindFirst("role")?.Value != u.Role)
                    ctx.Fail("Phiên đăng nhập đã hết hiệu lực.");
            },
        };
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", p => p.RequireRole(Roles.Admin, Roles.SuperAdmin))
    .AddPolicy("SuperAdmin", p => p.RequireRole(Roles.SuperAdmin));

// Chống dò mật khẩu: tối đa 10 lần đăng nhập / phút / IP
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Request.Headers["X-Real-IP"].FirstOrDefault() ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    o.OnRejected = async (ctx, ct) =>
        await ctx.HttpContext.Response.WriteAsJsonAsync(new { message = "Thử quá nhiều lần, đợi 1 phút rồi thử lại." }, ct);
});

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"])
    .AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddControllers();

var app = builder.Build();

app.Services.GetRequiredService<SigningKeys>(); // tạo/đọc khoá ngay khi khởi động
using (var scope = app.Services.CreateScope())
{
    await AuthSchema.InitAsync(scope.ServiceProvider.GetRequiredService<AuthDbContext>(), config,
        app.Logger, sharedDb, CancellationToken.None);
}

app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/api/auth/health", () => Results.Ok(new { status = "ok", service = "auth", time = DateTime.UtcNow }));

app.Run();

/// <summary>Chuyển chuỗi kết nối dạng URL (postgres://user:pass@host:port/db) sang dạng Npgsql.</summary>
static class DbUrl
{
    public static string ToNpgsql(string value)
    {
        if (!value.StartsWith("postgres://") && !value.StartsWith("postgresql://")) return value;
        var uri = new Uri(value);
        var userInfo = uri.UserInfo.Split(':', 2);
        return new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.Trim('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
            SslMode = uri.Query.Contains("sslmode=disable", StringComparison.OrdinalIgnoreCase) ? Npgsql.SslMode.Disable : Npgsql.SslMode.Require,
            MaxPoolSize = 5,
        }.ConnectionString;
    }
}
