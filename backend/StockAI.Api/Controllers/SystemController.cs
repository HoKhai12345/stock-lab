using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Services;
using StockAI.Api.Services.Ai;

namespace StockAI.Api.Controllers;

public record StatusCheckDto(string Key, string Name, string Level, string Detail, DateTime? LastAt);
public record BotStatusDto(string Id, string Name, string Provider, string Model, bool Active, string? DisabledReason,
    bool AutoTrade, DateTime? LastRunAt, string? LastError, DateTime? NextRunAt, DateTime? PausedUntil, string? PauseReason,
    int RunsToday, int ErrorsToday);
public record SystemStatusDto(DateTime ServerTime, DateTime TimeVn, string Session, bool EnforceSessionHours, DateTime StartedAt,
    string Overall, List<StatusCheckDto> Checks, List<BotStatusDto> Bots);

/// <summary>Tình trạng hệ thống: DB, giá, tin tức, các tiến trình nền, lịch AI chạy tiếp theo.</summary>
[ApiController]
[Route("api/system")]
[Authorize]
public class SystemController(AppDbContext db, MarketState market, AiBotRegistry bots) : ControllerBase
{
    private static readonly DateTime StartedAt = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    [Authorize(Policy = "Admin")]
    [HttpGet("status")]
    public async Task<SystemStatusDto> Status(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var inSession = PriceRules.IsTradingTime(now);
        var checks = new List<StatusCheckDto>();

        // DB
        var sw = Stopwatch.StartNew();
        try
        {
            await db.Database.ExecuteSqlRawAsync("select 1", ct);
            checks.Add(new("db", "Cơ sở dữ liệu (PostgreSQL)", "ok", $"Phản hồi {sw.ElapsedMilliseconds} ms", now));
        }
        catch (Exception ex) { checks.Add(new("db", "Cơ sở dữ liệu (PostgreSQL)", "error", ex.Message, null)); }

        // Giá
        var lastQuote = market.All().Select(s => (DateTime?)s.UpdatedAt).Max();
        var quoteAge = lastQuote is { } q ? now - q : (TimeSpan?)null;
        checks.Add(new("market", "Bảng giá (VPS/DNSE)",
            quoteAge is null ? "error" : inSession && quoteAge > TimeSpan.FromMinutes(3) ? "warn" : "ok",
            quoteAge is null ? "Chưa có giá" : $"{market.All().Count} mã, cập nhật {Ago(quoteAge.Value)} trước" +
                (inSession ? "" : " (ngoài giờ giao dịch, giá đứng yên là bình thường)"), lastQuote));

        // Nến ngày
        var lastBar = await db.Candles.MaxAsync(c => (DateOnly?)c.Date, ct);
        var expected = PriceRules.IsTradingDay(PriceRules.VnToday()) && PriceRules.ToVn(now).Hour >= 16
            ? PriceRules.VnToday() : PriceRules.AddTradingDays(PriceRules.VnToday(), -1);
        checks.Add(new("candles", "Lịch sử giá ngày", lastBar is null ? "error" : lastBar < expected.AddDays(-3) ? "warn" : "ok",
            lastBar is null ? "Chưa có dữ liệu" : $"Phiên gần nhất {lastBar:dd/MM/yyyy}", null));

        // Tin tức
        var lastNews = await db.News.MaxAsync(n => (DateTime?)n.PublishedAt, ct);
        var news24 = await db.News.CountAsync(n => n.PublishedAt >= now.AddHours(-24), ct);
        checks.Add(new("news", "Tin tức (RSS)", lastNews is null ? "error" : now - lastNews > TimeSpan.FromHours(12) ? "warn" : "ok",
            lastNews is null ? "Chưa có tin" : $"{news24} tin trong 24h, mới nhất {Ago(now - lastNews.Value)} trước", lastNews));

        // Tiến trình nền
        var beats = Heartbeat.All;
        foreach (var (key, name, max) in new[]
                 {
                     ("market", "Tiến trình cập nhật giá", TimeSpan.FromMinutes(6)),
                     ("news", "Tiến trình đọc tin", TimeSpan.FromMinutes(40)),
                     ("ai", "Lịch chạy AI (mỗi phút)", TimeSpan.FromMinutes(3)),
                     ("orders", "Khớp lệnh chờ LO/ATO/ATC", TimeSpan.FromSeconds(30)),
                     ("alerts", "Cảnh báo giá", TimeSpan.FromMinutes(1)),
                     ("daybook", "Chốt sổ phiên 15:05", TimeSpan.FromMinutes(3)),
                 })
        {
            var at = beats.TryGetValue(key, out var b) ? b : (DateTime?)null;
            var level = at is null ? (now - StartedAt < max ? "ok" : "error") : now - at > max ? "warn" : "ok";
            checks.Add(new("worker:" + key, name, level,
                at is null ? (level == "ok" ? "Đang khởi động" : "Chưa thấy chạy") : $"Nhịp gần nhất {Ago(now - at.Value)} trước", at));
        }

        // Lệnh chờ, cảnh báo
        var openOrders = await db.Orders.CountAsync(o => o.Status == OrderStatus.Pending, ct);
        var activeAlerts = await db.PriceAlerts.CountAsync(a => a.Active, ct);
        checks.Add(new("queues", "Lệnh chờ / cảnh báo đang bật", "ok", $"{openOrders} lệnh chờ khớp · {activeAlerts} cảnh báo", null));

        // Bot của người dùng hiện tại
        var uid = User.UserId();
        var dayStart = PriceRules.FromVn(PriceRules.VnToday(), TimeOnly.MinValue);
        var portfolios = await db.Portfolios.AsNoTracking().Where(p => p.UserId == uid && p.Kind == PortfolioKind.Ai).ToListAsync(ct);
        var ids = portfolios.Select(p => p.Id).ToList();
        var runs = await db.AiRuns.AsNoTracking().Where(r => ids.Contains(r.PortfolioId) && r.CreatedAt >= dayStart)
            .Select(r => new { r.PortfolioId, r.Error }).ToListAsync(ct);
        var lastErr = await db.AiRuns.AsNoTracking().Where(r => ids.Contains(r.PortfolioId))
            .GroupBy(r => r.PortfolioId)
            .Select(g => new { g.Key, Error = g.OrderByDescending(r => r.CreatedAt).Select(r => r.Error).FirstOrDefault() })
            .ToDictionaryAsync(x => x.Key, x => x.Error, ct);
        var botRows = bots.All.Select(b =>
        {
            var p = portfolios.FirstOrDefault(x => x.AiBot == b.Id);
            var cfg = AiPlayConfig.Parse(p?.AiConfigJson);
            var mine = runs.Where(r => p != null && r.PortfolioId == p.Id).ToList();
            return new BotStatusDto(b.Id, b.Name, b.Config.Provider, b.Config.Model, b.IsActive, b.DisabledReason,
                p?.AutoTrade ?? false, p?.LastAiRunAt, p is null ? null : lastErr.GetValueOrDefault(p.Id),
                p is { AutoTrade: true } && b.IsActive ? NextRun(cfg, now) : null, p?.PausedUntil, p?.PauseReason,
                mine.Count, mine.Count(r => r.Error != null && !r.Error.StartsWith(AiTraderService.NotePrefix)));
        }).ToList();

        var overall = checks.Any(c => c.Level == "error") ? "error" : checks.Any(c => c.Level == "warn") ? "warn" : "ok";
        return new SystemStatusDto(now, PriceRules.ToVn(now), PriceRules.SessionName(now), PriceRules.EnforceSessionHours,
            StartedAt, overall, checks, botRows);
    }

    /// <summary>Mốc lịch AI kế tiếp (ngày giao dịch, theo giờ VN trong cấu hình).</summary>
    private static DateTime? NextRun(AiPlayConfig cfg, DateTime now)
    {
        var slots = cfg.Schedule.Select(s => TimeOnly.TryParse(s, out var t) ? t : (TimeOnly?)null).Where(t => t is not null)
            .Select(t => t!.Value).Order().ToList();
        if (slots.Count == 0) return null;
        var day = PriceRules.VnToday();
        for (var i = 0; i < 10; i++, day = day.AddDays(1))
        {
            if (!PriceRules.IsTradingDay(day)) continue;
            foreach (var s in slots)
            {
                var at = PriceRules.FromVn(day, s);
                if (at > now) return at;
            }
        }
        return null;
    }

    private static string Ago(TimeSpan t) => t.TotalSeconds < 90 ? $"{Math.Max(0, (int)t.TotalSeconds)} giây"
        : t.TotalMinutes < 90 ? $"{(int)t.TotalMinutes} phút"
        : t.TotalHours < 48 ? $"{(int)t.TotalHours} giờ" : $"{(int)t.TotalDays} ngày";
}

/// <summary>Chạy thử chiến lược trên dữ liệu lịch sử.</summary>
[ApiController]
[Route("api/backtest")]
[Authorize]
public class BacktestController(BacktestService backtest) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<BacktestResultDto>> Run(BacktestRequest req, CancellationToken ct)
    {
        try { return await backtest.RunAsync(User.UserId(), req, ct); }
        catch (TradingException ex) { return BadRequest(new { message = ex.Message }); }
    }
}
