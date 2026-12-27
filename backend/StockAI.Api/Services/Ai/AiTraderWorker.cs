using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;

namespace StockAI.Api.Services.Ai;

/// <summary>
/// Mỗi phút, các ngày giao dịch:
/// 1) Trong giờ khớp lệnh: cắt lỗ / chốt lời tự động theo kế hoạch vị thế và cấu hình (không gọi AI).
/// 2) 08:00–16:00: danh mục AI nào đến giờ trong lịch (AiPlayConfig.Schedule) mà chưa chạy → AI chạy lượt
///    với vai trò theo thời điểm (trước phiên, đầu phiên, chiều, trước ATC, sau phiên). Mỗi mốc 1 lần/ngày.
/// </summary>
public class AiTraderWorker(IServiceScopeFactory scopes, AiBotRegistry bots, ILogger<AiTraderWorker> log)
    : BackgroundService
{
    /// <summary>Danh mục có lượt AI lỗi: số lần lỗi liên tiếp và thời điểm được thử lại.</summary>
    private readonly Dictionary<int, (int Fails, DateTime NextTry)> _retry = [];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        foreach (var b in bots.All)
            log.LogInformation("AI bot {Id} ({Provider} {Model}): {State}", b.Id, b.Config.Provider, b.Config.Model,
                b.IsActive ? "active" : b.DisabledReason);

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            Heartbeat.Beat("ai");
            var now = DateTime.UtcNow;
            var vnTime = TimeOnly.FromDateTime(PriceRules.ToVn(now));
            // Lịch AI chạy từ 08:00 đến 16:00 các ngày giao dịch (trước phiên lập kế hoạch, sau phiên tổng kết)
            if (!PriceRules.IsTradingDay(PriceRules.VnToday()) || !AiPlayConfig.IsScheduleTime(vnTime)) continue;
            var active = bots.Active.ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase);
            if (active.Count == 0) continue;

            if (PriceRules.IsTradingTime(now))
            try
            {
                using var scope = scopes.CreateScope();
                var trader = scope.ServiceProvider.GetRequiredService<AiTraderService>();
                var n = await trader.RunRiskStopsAsync(active.Keys.ToList(), ct);
                if (n > 0) log.LogInformation("Risk stops executed for {Count} portfolios", n);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Risk stop check failed");
            }

            List<(int Id, string Bot)> due;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var keys = active.Keys.ToList();
                var rows = await db.Portfolios.AsNoTracking()
                    // AI chỉ tự chơi cho tài khoản Admin trở lên (tốn quota API key); User chỉ xem
                    .Where(p => p.Kind == PortfolioKind.Ai && p.AutoTrade && keys.Contains(p.AiBot)
                        && !p.User!.IsLocked && (p.User.Role == "Admin" || p.User.Role == "SuperAdmin"))
                    .Select(p => new { p.Id, p.AiBot, p.AiConfigJson, p.LastAiRunAt })
                    .ToListAsync(ct);
                due = rows.Where(r => IsDue(AiPlayConfig.Parse(r.AiConfigJson), r.LastAiRunAt, now))
                    .Select(r => (r.Id, r.AiBot)).ToList();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Loading due AI portfolios failed");
                continue;
            }

            foreach (var (id, botId) in due)
            {
                if (_retry.TryGetValue(id, out var r) && now < r.NextTry) continue;
                var failed = false;
                try
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var trader = scope.ServiceProvider.GetRequiredService<AiTraderService>();
                    var p = await db.Portfolios.Include(x => x.Holdings).FirstAsync(x => x.Id == id, ct);
                    var previousRun = p.LastAiRunAt;
                    var run = await trader.RunPortfolioAsync(p, active[botId], ct);
                    log.LogInformation("AI {Bot} portfolio {Id}: {Count} decisions{Error}", botId, id, run.Decisions.Count,
                        run.Error is null ? "" : " — " + run.Error);
                    // AI lỗi (quá tải, mạng...) → không tính là đã chạy mốc này, để thử lại
                    if (run.Error is { } e && !e.StartsWith(AiTraderService.NotePrefix))
                    {
                        failed = true;
                        p.LastAiRunAt = previousRun;
                        await db.SaveChangesAsync(ct);
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    failed = true;
                    log.LogError(ex, "AI {Bot} portfolio {Id} failed", botId, id);
                }

                if (failed)
                {
                    var fails = (_retry.TryGetValue(id, out var prev) ? prev.Fails : 0) + 1;
                    var wait = TimeSpan.FromMinutes(Math.Min(3 * Math.Pow(2, fails - 1), 15)); // 3, 6, 12, 15, 15... phút
                    _retry[id] = (fails, now + wait);
                    log.LogWarning("AI {Bot} portfolio {Id}: lần lỗi thứ {Fails}, thử lại sau {Minutes} phút", botId, id, fails, wait.TotalMinutes);
                }
                else _retry.Remove(id);
            }
        }
    }

    /// <summary>Đến hạn nếu mốc lịch gần nhất (đã qua) trong hôm nay chưa được chạy.</summary>
    private static bool IsDue(AiPlayConfig cfg, DateTime? lastRun, DateTime now)
    {
        var today = PriceRules.VnToday();
        DateTime? slot = null;
        foreach (var s in cfg.Schedule)
        {
            if (!TimeOnly.TryParse(s, out var t)) continue;
            var utc = PriceRules.FromVn(today, t);
            if (utc <= now && (slot is null || utc > slot)) slot = utc;
        }
        return slot is not null && (lastRun is null || lastRun < slot);
    }
}
