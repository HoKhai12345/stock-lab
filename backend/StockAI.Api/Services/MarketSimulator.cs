using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;

namespace StockAI.Api.Services;

/// <summary>
/// Background service mô phỏng thị trường: cập nhật giá mỗi vài giây, sinh tin tức,
/// chốt nến ngày và chụp lại giá trị tài sản (equity) của mọi danh mục.
/// </summary>
public class MarketSimulator(IServiceScopeFactory scopes, MarketState state, NewsGenerator newsGen,
    IConfiguration config, ILogger<MarketSimulator> log) : BackgroundService
{
    private readonly Random _rnd = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var tickSeconds = config.GetValue("Market:TickSeconds", 3);
        var newsEverySeconds = config.GetValue("Market:NewsEverySeconds", 25);
        var snapshotEverySeconds = config.GetValue("Market:SnapshotEverySeconds", 60);

        await LoadAsync(ct);
        var lastNews = DateTime.UtcNow;
        var lastSnapshot = DateTime.MinValue;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(tickSeconds));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                await TickAsync(ct);

                if ((DateTime.UtcNow - lastNews).TotalSeconds >= newsEverySeconds)
                {
                    await PublishNewsAsync(ct);
                    lastNews = DateTime.UtcNow;
                }

                if ((DateTime.UtcNow - lastSnapshot).TotalSeconds >= snapshotEverySeconds)
                {
                    await SnapshotAsync(ct);
                    lastSnapshot = DateTime.UtcNow;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Market tick failed");
            }
        }
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var s in await db.Stocks.AsNoTracking().ToListAsync(ct)) state.Set(s);
    }

    private async Task TickAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stocks = await db.Stocks.ToListAsync(ct);
        var today = PriceRules.VnToday();

        foreach (var s in stocks)
        {
            // Sang phiên mới: chốt nến ngày cũ, giá tham chiếu = giá đóng cửa
            if (PriceRules.VnDate(s.UpdatedAt) < today)
            {
                var date = PriceRules.VnDate(s.UpdatedAt);
                if (!await db.Candles.AnyAsync(c => c.Symbol == s.Symbol && c.Date == date, ct))
                {
                    db.Candles.Add(new PriceCandle
                    {
                        Symbol = s.Symbol, Date = date, Open = s.Open, High = s.High,
                        Low = s.Low, Close = s.Price, Volume = s.Volume
                    });
                }
                s.RefPrice = s.Price;
                s.Open = s.High = s.Low = s.Price;
                s.Volume = 0;
            }

            var bias = state.TakeBias(s.Symbol);
            var drift = bias * 0.0015;                    // tin tức đẩy giá theo hướng sentiment
            var noise = (_rnd.NextDouble() - 0.5) * 0.006; // nhiễu ngẫu nhiên ±0.3%
            var meanRevert = (double)((s.RefPrice - s.Price) / s.RefPrice) * 0.01;

            var newPrice = PriceRules.RoundTick(s.Price * (decimal)(1 + drift + noise + meanRevert));
            newPrice = Math.Clamp(newPrice, PriceRules.Floor(s.RefPrice), PriceRules.Ceiling(s.RefPrice));

            s.Price = newPrice;
            s.High = Math.Max(s.High, newPrice);
            s.Low = Math.Min(s.Low, newPrice);
            s.Volume += _rnd.Next(1, 300) * PriceRules.LotSize;
            s.UpdatedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        foreach (var s in stocks) state.Set(s);
    }

    private async Task PublishNewsAsync(CancellationToken ct)
    {
        var all = state.All();
        if (all.Count == 0) return;

        var article = newsGen.Generate(all);
        state.AddBias(article.Symbol, article.Sentiment * (article.Symbol is null ? 0.6 : 1.5));

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.News.Add(article);
        await db.SaveChangesAsync(ct);
    }

    private async Task SnapshotAsync(CancellationToken ct)
        => await PortfolioSnapshotter.RunAsync(scopes, state, ct);
}
