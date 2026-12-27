using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;

namespace StockAI.Api.Services;

/// <summary>
/// Khớp lệnh chờ theo phiên HOSE, mỗi 3 giây (giá thị trường coi như khớp được — demo):
/// - 9:15 (hết ATO): khớp mọi lệnh ATO ở giá mở cửa; lệnh LO đặt trước phiên khớp nếu giá mở cửa đạt giá đặt.
/// - Khớp liên tục 9:15–11:30, 13:00–14:30: LO mua khớp khi giá ≤ giá đặt, LO bán khi giá ≥ giá đặt (khớp ở giá thị trường).
/// - 14:45 (hết ATC): khớp lệnh ATC và LO đạt giá ở giá đóng cửa; còn lại hết hạn.
/// - Lệnh của phiên đã qua → hết hạn.
/// Khi tắt kiểm tra giờ (Trading:EnforceSessionHours=false) mọi lệnh khớp ngay khi đủ điều kiện giá — để thử nghiệm.
/// </summary>
public class OrderMatcher(IServiceScopeFactory scopes, MarketState market, ILogger<OrderMatcher> log) : BackgroundService
{
    private DateOnly _atoDone, _atcDone;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try { await TickAsync(ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogError(ex, "Order matching failed"); }
            Heartbeat.Beat("orders");
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var today = PriceRules.VnToday();
        var t = TimeOnly.FromDateTime(PriceRules.ToVn(now));
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Lệnh của phiên đã qua mà vẫn chờ → hết hạn
        var stale = await db.Orders.Where(o => o.Status == OrderStatus.Pending && o.TradeDate < today).ToListAsync(ct);
        foreach (var o in stale) Close(o, OrderStatus.Expired, "Hết phiên chưa khớp — lệnh hết hiệu lực.");
        if (stale.Count > 0) await db.SaveChangesAsync(ct);

        var pending = await db.Orders.Where(o => o.Status == OrderStatus.Pending && o.TradeDate == today)
            .OrderBy(o => o.CreatedAt).ToListAsync(ct);
        if (pending.Count == 0) return;
        if (!PriceRules.IsTradingDay(today) && PriceRules.EnforceSessionHours) return;

        if (!PriceRules.EnforceSessionHours)
        {
            foreach (var o in pending.Where(o => o.Type != OrderType.LO || Crosses(o))) await FillAsync(scope, db, o, ct);
            return;
        }

        // Khớp ATO lúc 9:15 (máy chủ khởi động muộn trong phiên vẫn khớp bù; sau 14:30 thì để lệnh ATO hết hạn)
        if (t >= PriceRules.AtoEnd && t < PriceRules.AtcStart && _atoDone != today)
        {
            _atoDone = today;
            foreach (var o in pending.Where(o => o.Type == OrderType.ATO || (o.Type == OrderType.LO && Crosses(o))))
                await FillAsync(scope, db, o, ct, "ATO");
        }
        else if (PriceRules.IsContinuousTime(now))
        {
            foreach (var o in pending.Where(o => o.Type == OrderType.LO && Crosses(o))) await FillAsync(scope, db, o, ct);
        }

        if (t >= PriceRules.AtcEnd && _atcDone != today)
        {
            _atcDone = today;
            var open = pending.Where(o => o.Status == OrderStatus.Pending).ToList();
            foreach (var o in open.Where(o => o.Type == OrderType.ATC || (o.Type == OrderType.LO && Crosses(o))))
                await FillAsync(scope, db, o, ct, "ATC");
            foreach (var o in open.Where(o => o.Status == OrderStatus.Pending))
                Close(o, OrderStatus.Expired, "Hết phiên chưa khớp — lệnh hết hiệu lực.");
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>Giá thị trường đã đạt giá đặt của lệnh LO.</summary>
    private bool Crosses(Order o)
    {
        var price = market.PriceOf(o.Symbol);
        if (price <= 0 || o.LimitPrice is not { } lp) return false;
        return o.Side == OrderSide.Buy ? price <= lp : price >= lp;
    }

    private async Task FillAsync(IServiceScope scope, AppDbContext db, Order o, CancellationToken ct, string? session = null)
    {
        var trading = scope.ServiceProvider.GetRequiredService<TradingService>();
        var notes = scope.ServiceProvider.GetRequiredService<NotificationService>();
        var price = market.PriceOf(o.Symbol);
        var label = $"{(o.Side == OrderSide.Buy ? "MUA" : "BÁN")} {o.Type} {o.Quantity:N0} {o.Symbol}";
        var userId = await db.Portfolios.Where(p => p.Id == o.PortfolioId).Select(p => p.UserId).FirstAsync(ct);
        try
        {
            var note = o.Note ?? $"Lệnh {o.Type}" + (o.LimitPrice is { } lp ? $" giá {lp:N0}" : "") + (session is null ? "" : $" — khớp phiên {session}");
            var trade = await trading.ExecuteAsync(o.PortfolioId, o.Symbol, o.Side, o.Quantity, price, note, null, o.Id, ct);
            o.TradeId = trade.Id;
            o.FilledPrice = trade.Price;
            Close(o, OrderStatus.Filled, null);
            notes.Add(userId, "order", $"✅ Khớp lệnh {label} @ {trade.Price:N0}",
                $"Giá trị {trade.Price * trade.Quantity:N0}đ, phí+thuế {trade.Fee:N0}đ.", $"/stock/{o.Symbol}");
        }
        catch (TradingException ex)
        {
            Close(o, OrderStatus.Rejected, ex.Message);
            notes.Add(userId, "order", $"❌ Lệnh {label} bị từ chối", ex.Message, $"/stock/{o.Symbol}");
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Order {Id} {Label}: {Status}", o.Id, label, o.Status);
    }

    private static void Close(Order o, OrderStatus status, string? message)
    {
        o.Status = status;
        o.Message = message;
        o.UpdatedAt = DateTime.UtcNow;
    }
}

/// <summary>Nhịp "còn sống" của các tiến trình nền, cho trang tình trạng hệ thống.</summary>
public static class Heartbeat
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> Beats = new();
    public static void Beat(string name) => Beats[name] = DateTime.UtcNow;
    public static IReadOnlyDictionary<string, DateTime> All => Beats;
}
