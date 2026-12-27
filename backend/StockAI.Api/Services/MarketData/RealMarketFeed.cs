using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;

namespace StockAI.Api.Services.MarketData;

/// <summary>
/// Nạp giá thật: đồng bộ nến ngày lúc khởi động (và mỗi chiều sau phiên),
/// cập nhật bảng giá realtime theo chu kỳ (nhanh trong giờ giao dịch, chậm ngoài giờ),
/// và chụp equity các danh mục.
/// </summary>
public class RealMarketFeed(IServiceScopeFactory scopes, MarketState state, VnMarketDataClient client,
    IConfiguration config, ILogger<RealMarketFeed> log) : BackgroundService
{
    private DateOnly _lastBarSync;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var fast = TimeSpan.FromSeconds(config.GetValue("MarketData:PollSecondsInSession", 5));
        var slow = TimeSpan.FromSeconds(config.GetValue("MarketData:PollSecondsOffSession", 60));
        var snapshotEvery = TimeSpan.FromSeconds(config.GetValue("Market:SnapshotEverySeconds", 60));

        await LoadStateAsync(ct);
        await CleanupSimulatedNewsAsync(ct);
        await SafeAsync(() => RefreshQuotesAsync(ct), "initial quotes", ct);
        await SafeAsync(() => SyncBarsAsync(days: config.GetValue("MarketData:HistoryDays", 400), ct), "history sync", ct);
        _lastBarSync = PriceRules.VnToday();

        var lastSnapshot = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            var inSession = PriceRules.IsTradingTime(DateTime.UtcNow);
            await Task.Delay(inSession ? fast : slow, ct);

            await SafeAsync(() => RefreshQuotesAsync(ct), "quotes", ct);
            Heartbeat.Beat("market");

            // Sau 15h các ngày giao dịch: đồng bộ lại nến vài phiên gần nhất (đã chốt)
            var vnNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, PriceRules.VnTime);
            if (_lastBarSync < PriceRules.VnToday() && vnNow.Hour >= 15 && PriceRules.IsTradingDay(PriceRules.VnToday()))
            {
                await SafeAsync(() => SyncBarsAsync(days: 15, ct), "daily bar sync", ct);
                _lastBarSync = PriceRules.VnToday();
            }

            if (DateTime.UtcNow - lastSnapshot >= snapshotEvery)
            {
                await SafeAsync(() => PortfolioSnapshotter.RunAsync(scopes, state, ct), "snapshot", ct);
                lastSnapshot = DateTime.UtcNow;
            }
        }
    }

    private async Task LoadStateAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var s in await db.Stocks.AsNoTracking().ToListAsync(ct)) state.Set(s);
    }

    private async Task RefreshQuotesAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stocks = await db.Stocks.ToDictionaryAsync(s => s.Symbol, ct);
        var quotes = await client.GetQuotesAsync(stocks.Keys, ct);

        foreach (var q in quotes)
        {
            if (!stocks.TryGetValue(q.Symbol, out var s)) continue;
            s.RefPrice = q.RefPrice;
            s.Price = q.Price;
            s.Open = q.Open;
            s.High = Math.Max(q.High, q.Price);
            s.Low = Math.Min(q.Low, q.Price);
            s.Volume = q.Volume;
            s.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        foreach (var s in stocks.Values) state.Set(s);
    }

    /// <summary>Thay nến trong DB bằng dữ liệu thật của N ngày gần nhất.</summary>
    private async Task SyncBarsAsync(int days, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var symbols = await db.Stocks.Select(s => s.Symbol).ToListAsync(ct);
        var to = DateTime.UtcNow;
        var from = to.AddDays(-days);
        var fromDate = PriceRules.VnDate(from);
        var ok = 0;

        foreach (var symbol in symbols)
        {
            try
            {
                var bars = await client.GetDailyBarsAsync(symbol, from, to, ct);
                if (bars.Count == 0) continue;

                await db.Candles.Where(c => c.Symbol == symbol && c.Date >= fromDate).ExecuteDeleteAsync(ct);
                // Bỏ luôn nến giả cũ hơn khoảng đồng bộ (dữ liệu mô phỏng trước đây)
                if (days >= 300) await db.Candles.Where(c => c.Symbol == symbol).ExecuteDeleteAsync(ct);

                db.Candles.AddRange(bars.Select(b => new PriceCandle
                {
                    Symbol = symbol, Date = b.Date, Open = b.Open, High = b.High, Low = b.Low, Close = b.Close, Volume = b.Volume
                }));
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                ok++;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Bar sync failed for {Symbol}: {Message}", symbol, ex.Message);
            }
            await Task.Delay(150, ct); // tránh dồn request vào nguồn dữ liệu
        }
        log.LogInformation("Synced daily bars ({Days} days) for {Ok}/{Total} symbols", days, ok, symbols.Count);
    }

    /// <summary>Tin mô phỏng không còn phù hợp khi hiển thị cạnh giá thật.</summary>
    private async Task CleanupSimulatedNewsAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var n = await db.News.Where(x => x.Source.Contains("mô phỏng")).ExecuteDeleteAsync(ct);
        if (n > 0) log.LogInformation("Removed {Count} simulated news articles", n);
    }

    private async Task SafeAsync(Func<Task> action, string what, CancellationToken ct)
    {
        try { await action(); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Market data {What} failed: {Message}", what, ex.Message);
        }
    }
}
