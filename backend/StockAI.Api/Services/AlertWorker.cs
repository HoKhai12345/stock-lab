using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;

namespace StockAI.Api.Services;

/// <summary>
/// Kiểm tra cảnh báo giá mỗi 10 giây. Cảnh báo kích hoạt → tạo thông báo (chuông) và tắt cảnh báo (một lần).
/// Kind: above (giá ≥), below (giá ≤), changeUp (tăng ≥ X% trong ngày), changeDown (giảm ≥ X%),
/// volume (khối lượng hôm nay ≥ X lần bình quân 20 phiên).
/// </summary>
public class AlertWorker(IServiceScopeFactory scopes, MarketState market, ILogger<AlertWorker> log) : BackgroundService
{
    private Dictionary<string, double> _avgVol = [];
    private DateTime _avgVolAt;

    public static readonly string[] Kinds = ["above", "below", "changeUp", "changeDown", "volume"];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try { await TickAsync(ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogError(ex, "Alert check failed"); }
            Heartbeat.Beat("alerts");
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        // Ngoài giờ giao dịch giá/khối lượng là số liệu cũ của phiên trước → không báo (tránh báo lại biến động đã qua)
        if (PriceRules.EnforceSessionHours && !PriceRules.IsTradingTime(DateTime.UtcNow)) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var alerts = await db.PriceAlerts.Where(a => a.Active).ToListAsync(ct);
        if (alerts.Count == 0) return;

        if (alerts.Any(a => a.Kind == "volume") && DateTime.UtcNow - _avgVolAt > TimeSpan.FromHours(1))
        {
            var since = PriceRules.VnToday().AddDays(-40);
            var today = PriceRules.VnToday();
            _avgVol = (await db.Candles.AsNoTracking().Where(c => c.Date >= since && c.Date < today)
                    .Select(c => new { c.Symbol, c.Date, c.Volume }).ToListAsync(ct))
                .GroupBy(c => c.Symbol)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Date).Take(20).Average(c => (double)c.Volume));
            _avgVolAt = DateTime.UtcNow;
        }

        var notes = scope.ServiceProvider.GetRequiredService<NotificationService>();
        var fired = 0;
        foreach (var a in alerts)
        {
            if (market.Get(a.Symbol) is not { Price: > 0 } s) continue;
            // Giá chưa được cập nhật trong phiên hôm nay (vd đầu phiên) → chờ, tránh so với tham chiếu cũ
            if (PriceRules.EnforceSessionHours && PriceRules.VnDate(s.UpdatedAt) != PriceRules.VnToday()) continue;
            var pct = s.RefPrice > 0 ? (s.Price - s.RefPrice) / s.RefPrice * 100 : 0;
            var ratio = _avgVol.TryGetValue(a.Symbol, out var av) && av > 0 ? s.Volume / av : 0;
            string? msg = a.Kind switch
            {
                "above" when s.Price >= a.Value => $"{a.Symbol} đạt {s.Price:N0} (≥ {a.Value:N0})",
                "below" when s.Price <= a.Value => $"{a.Symbol} xuống {s.Price:N0} (≤ {a.Value:N0})",
                "changeUp" when pct >= a.Value => $"{a.Symbol} tăng {pct:+0.00}% trong ngày (≥ {a.Value}%)",
                "changeDown" when pct <= -a.Value => $"{a.Symbol} giảm {pct:0.00}% trong ngày (≥ {a.Value}%)",
                "volume" when ratio >= (double)a.Value => $"{a.Symbol} khối lượng {s.Volume:N0} = {ratio:0.0} lần bình quân 20 phiên",
                _ => null,
            };
            if (msg is null) continue;
            a.Active = false;
            a.TriggeredAt = DateTime.UtcNow;
            a.TriggeredPrice = s.Price;
            notes.Add(a.UserId, "alert", "🔔 " + msg,
                $"Giá {s.Price:N0} ({pct:+0.00;-0.00}%), KL {s.Volume:N0}." + (string.IsNullOrWhiteSpace(a.Note) ? "" : $" Ghi chú: {a.Note}"),
                $"/stock/{a.Symbol}");
            fired++;
        }
        if (fired > 0)
        {
            await db.SaveChangesAsync(ct);
            log.LogInformation("{Count} price alerts triggered", fired);
        }
    }
}
