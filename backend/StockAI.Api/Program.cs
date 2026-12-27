using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using StockAI.Api.Data;
using StockAI.Api.Services;
using StockAI.Api.Services.Ai;
using StockAI.Api.Services.MarketData;
using StockAI.Api.Services.News;

var builder = WebApplication.CreateBuilder(args);
// Một worker nền lỗi (mất mạng, timeout...) không được làm tắt cả backend
builder.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);
var config = builder.Configuration;

// Render (và nhiều dịch vụ cloud) cấp cổng qua biến PORT
if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } port)
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");


builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(DbUrl.ToNpgsql(
    Environment.GetEnvironmentVariable("DATABASE_URL") is { Length: > 0 } url ? url : config.GetConnectionString("Default")!)));

// Token do microservice StockAI.Auth ký bằng RSA; API này chỉ giữ khoá CÔNG KHAI, tự lấy qua JWKS
// (Auth:Authority/.well-known/openid-configuration, tự làm mới khi auth đổi khoá).
var authority = (config["Auth:Authority"] ?? "http://localhost:5100/api/auth").TrimEnd('/');
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.MetadataAddress = authority + "/.well-known/openid-configuration";
        o.RequireHttpsMetadata = false; // gọi nội bộ (Docker network / localhost)
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = config["Jwt:Issuer"],
            ValidAudience = config["Jwt:Audience"],
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            NameClaimType = "unique_name",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromMinutes(1),
        };
        o.Events = new JwtBearerEvents
        {
            // Tài khoản bị khoá / đổi mật khẩu / đổi quyền / xoá → token cũ hết hiệu lực (kiểm tra DB, cache 20 giây)
            OnTokenValidated = async ctx =>
            {
                var id = int.TryParse(ctx.Principal?.FindFirst("sub")?.Value, out var v) ? v : 0;
                var cache = ctx.HttpContext.RequestServices.GetRequiredService<IMemoryCache>();
                var state = await cache.GetOrCreateAsync($"auth:user:{id}", async e =>
                {
                    e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(20);
                    var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                    return await db.Users.AsNoTracking().Where(u => u.Id == id)
                        .Select(u => new UserAuthState(u.IsLocked, u.TokenVersion, u.Role)).FirstOrDefaultAsync();
                });
                if (state is null || state.IsLocked || state.TokenVersion.ToString() != ctx.Principal?.FindFirst("tv")?.Value
                    || state.Role != ctx.Principal?.FindFirst("role")?.Value)
                    ctx.Fail("Phiên đăng nhập đã hết hiệu lực.");
            },
        };
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", p => p.RequireRole("Admin", "SuperAdmin"))
    .AddPolicy("SuperAdmin", p => p.RequireRole("SuperAdmin"));

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"])
    .AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Thị trường: "real" = giá thật (VPS + DNSE), "sim" = mô phỏng
var simulated = string.Equals(config["Market:Source"], "sim", StringComparison.OrdinalIgnoreCase);
PriceRules.Configure(config); // T+2, giờ CP về, ngày nghỉ lễ
// Workers:Enabled=false: máy local dùng chung DB với VPS (scripts/use-server-db.ps1). VPS đã chạy các worker ghi DB
// (khớp lệnh, AI tự chơi, chốt phiên, tin, nạp giá) nên local KHÔNG chạy lại, tránh AI đặt lệnh trùng / ghi đè dữ liệu.
var workers = config.GetValue("Workers:Enabled", true);
builder.Services.AddSingleton<MarketState>();
builder.Services.AddScoped<TradingService>();
builder.Services.AddScoped<PerformanceService>();
// Sổ phiên giao dịch theo ngày (chốt 15:05, dựng lại ngày thiếu từ snapshot)
builder.Services.AddScoped<TradingDayService>();
builder.Services.AddMemoryCache(); // cache biểu đồ giá
builder.Services.AddScoped<NotificationService>();
if (workers)
{
    builder.Services.AddHostedService<OrderMatcher>(); // khớp lệnh LO/ATO/ATC
    builder.Services.AddHostedService<AlertWorker>();  // cảnh báo giá
    builder.Services.AddHostedService<TradingDayWorker>();
    builder.Services.AddHostedService<AiTraderWorker>();
}
builder.Services.AddScoped<BacktestService>();
builder.Services.AddScoped<PositionService>();
builder.Services.AddScoped<AiChatService>();
builder.Services.AddScoped<MarketOverviewService>();
builder.Services.AddScoped<RealPortfolioService>();
if (!workers)
{
    // Chỉ đọc bảng giá VPS đã ghi vào DB, không gọi nguồn dữ liệu, không ghi DB
    builder.Services.AddHttpClient<VnMarketDataClient>(c =>
    {
        c.Timeout = TimeSpan.FromSeconds(15);
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; StockAI/1.0)");
    });
    builder.Services.AddHostedService<SharedDbMarketReader>();
}
else if (simulated)
{
    builder.Services.AddSingleton<NewsGenerator>();
    builder.Services.AddHostedService<MarketSimulator>();
}
else
{
    builder.Services.AddHttpClient<VnMarketDataClient>(c =>
    {
        c.Timeout = TimeSpan.FromSeconds(15);
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; StockAI/1.0)");
    });
    builder.Services.AddHostedService<RealMarketFeed>();

    // Tin tức thật từ RSS (CafeF, Vietstock, VnExpress...)
    builder.Services.AddHttpClient(RssNewsFeed.HttpClientName, c =>
    {
        c.Timeout = TimeSpan.FromSeconds(20);
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; StockAI/1.0; RSS reader)");
    });
    builder.Services.AddHostedService<RssNewsFeed>();
}

// Module AI: nhiều đối thủ (Ai:Bots) — Gemini, ChatGPT, heuristic... API key ở Ai:Keys:{id} (user-secrets).
builder.Services.AddHttpClient(AiBotRegistry.HttpClientName, c => c.Timeout = TimeSpan.FromMinutes(3));
builder.Services.AddSingleton<HeuristicAdvisor>();
builder.Services.AddSingleton<AiBotRegistry>();
builder.Services.AddSingleton<AiPlanCache>();
builder.Services.AddScoped<AiTraderService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    await Seed.RunAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), simulated, sharedDb: !workers);
}
app.Logger.LogInformation("Market data source: {Source}", simulated ? "simulated" : "real (VPS + DNSE)");
if (!workers) app.Logger.LogWarning("Workers:Enabled=false → dùng chung DB với server, không chạy worker nền (chỉ đọc giá từ DB)");

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/api/health", () => Results.Ok(new { status = "ok", time = DateTime.UtcNow }));

app.Run();

record UserAuthState(bool IsLocked, int TokenVersion, string Role);

/// <summary>Chuyển chuỗi kết nối dạng URL (postgresql://user:pass@host:port/db, như Supabase/Render/Neon cấp) sang dạng Npgsql.</summary>
static class DbUrl
{
    public static string ToNpgsql(string value)
    {
        if (!value.StartsWith("postgres://") && !value.StartsWith("postgresql://")) return value;
        var uri = new Uri(value);
        var userInfo = uri.UserInfo.Split(':', 2);
        var b = new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.Trim('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
            // Mặc định bắt buộc SSL (cloud); thêm ?sslmode=disable cho Postgres nội bộ không có SSL
            SslMode = uri.Query.Contains("sslmode=disable", StringComparison.OrdinalIgnoreCase) ? Npgsql.SslMode.Disable : Npgsql.SslMode.Require,
            // Pooler của Supabase/Neon: không giữ quá nhiều kết nối (gói free giới hạn số kết nối)
            MaxPoolSize = 10,
        };
        return b.ConnectionString;
    }
}
