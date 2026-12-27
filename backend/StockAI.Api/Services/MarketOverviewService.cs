using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using StockAI.Api.Data;
using StockAI.Api.Services.Ai;

namespace StockAI.Api.Services;

public record HeatStockDto(string Symbol, string Name, decimal Price, decimal ChangePercent, decimal Value, string Status);
public record SectorDto(string Industry, decimal ChangePercent, decimal Value, int Up, int Down, int Flat, List<HeatStockDto> Stocks);
public record BucketDto(string Label, decimal? From, decimal? To, int Count, List<string> Symbols);
public record BreadthDto(int Up, int Down, int Flat, int Ceiling, int Floor, decimal AvgChangePercent, decimal TotalValue);
public record OverviewDto(string Period, DateTime Time, BreadthDto Breadth, List<SectorDto> Sectors, List<BucketDto> Distribution,
    List<HeatStockDto> TopGainers, List<HeatStockDto> TopLosers, List<HeatStockDto> TopValue);

public record RecommendationDto(string Symbol, string Name, string Industry, decimal Price, decimal ChangePercent,
    int Score, string Action, string ActionKey, List<string> Reasons,
    double? Rsi14, double? Ma20, double? Ma50, double? MacdHist, double? VolRatio20, string Trend,
    decimal Return5d, decimal Return20d, decimal Return60d, double NewsSentiment, int NewsCount,
    decimal? Support, decimal? Resistance, decimal StopLoss, decimal TakeProfit);

/// <summary>
/// Tổng quan thị trường (biểu đồ nhiệt theo ngành, phân bổ biến động) và khuyến nghị kỹ thuật theo luật cố định.
/// Khuyến nghị chỉ là tín hiệu tham khảo tính từ giá/khối lượng/tin, không phải lời khuyên đầu tư.
/// </summary>
public class MarketOverviewService(AppDbContext db, MarketState market, IMemoryCache cache)
{
    /// <summary>Nến ~200 phiên gần nhất trước hôm nay của mọi mã (cache 5 phút).</summary>
    private async Task<Dictionary<string, List<PriceCandle>>> CandlesAsync(CancellationToken ct) =>
        (await cache.GetOrCreateAsync("overview:candles", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            var today = PriceRules.VnToday();
            var from = today.AddDays(-300);
            return (await db.Candles.AsNoTracking().Where(c => c.Date >= from && c.Date < today).ToListAsync(ct))
                .GroupBy(c => c.Symbol).ToDictionary(g => g.Key, g => g.OrderBy(c => c.Date).ToList());
        }))!;

    /// <summary>Giá đóng cửa cách đây n phiên (n=1 → giá tham chiếu phiên hiện tại).</summary>
    private static decimal? CloseAgo(Stock s, List<PriceCandle> bars, int n, bool todayTrading)
    {
        if (n <= 1) return s.RefPrice > 0 ? s.RefPrice : null;
        // Ngày giao dịch: bars chưa có phiên hôm nay → phiên trước = bars[^1]; ngày nghỉ: giá hiện tại = bars[^1]
        var idx = bars.Count - (todayTrading ? n : n + 1);
        return idx >= 0 && bars[idx].Close > 0 ? bars[idx].Close : null;
    }

    public async Task<OverviewDto> OverviewAsync(string period, CancellationToken ct)
    {
        var n = period.ToUpperInvariant() switch { "1W" => 5, "1M" => 21, "3M" => 63, "6M" => 126, _ => 1 };
        period = n switch { 5 => "1W", 21 => "1M", 63 => "3M", 126 => "6M", _ => "1D" };
        var candles = await CandlesAsync(ct);
        var trading = PriceRules.IsTradingDay(PriceRules.VnToday());

        var rows = market.All().Where(s => s.Price > 0).Select(s =>
        {
            var bars = candles.GetValueOrDefault(s.Symbol) ?? [];
            var basis = CloseAgo(s, bars, n, trading) ?? s.RefPrice;
            var chg = basis > 0 ? Math.Round((s.Price - basis) / basis * 100, 2) : 0;
            var status = n == 1 && s.RefPrice > 0
                ? s.Price >= PriceRules.Ceiling(s.RefPrice) ? "ceiling" : s.Price <= PriceRules.Floor(s.RefPrice) ? "floor" : ""
                : "";
            // Giá trị giao dịch phiên gần nhất làm "độ lớn" ô trên biểu đồ nhiệt
            var vol = s.Volume > 0 ? s.Volume : bars.LastOrDefault()?.Volume ?? 0;
            return (s.Industry, Dto: new HeatStockDto(s.Symbol, s.Name, s.Price, chg, s.Price * vol, status));
        }).ToList();

        var sectors = rows.GroupBy(r => string.IsNullOrWhiteSpace(r.Industry) ? "Khác" : r.Industry).Select(g =>
        {
            var list = g.Select(x => x.Dto).OrderByDescending(x => x.Value).ToList();
            var total = list.Sum(x => x.Value);
            // Bình quân theo giá trị giao dịch (mã thanh khoản lớn ảnh hưởng nhiều hơn); không có thanh khoản → bình quân thường
            var chg = total > 0 ? list.Sum(x => x.ChangePercent * x.Value) / total : list.Average(x => x.ChangePercent);
            return new SectorDto(g.Key, Math.Round(chg, 2), total,
                list.Count(x => x.ChangePercent > 0), list.Count(x => x.ChangePercent < 0), list.Count(x => x.ChangePercent == 0), list);
        }).OrderByDescending(s => s.Value).ToList();

        var edges = n == 1
            ? new decimal[] { -6.5m, -4, -2, -0.5m, 0.5m, 2, 4, 6.5m }
            : n <= 5 ? new decimal[] { -10, -5, -2, -0.5m, 0.5m, 2, 5, 10 }
            : new decimal[] { -20, -10, -5, -1, 1, 5, 10, 20 };
        var all = rows.Select(r => r.Dto).ToList();
        var dist = new List<BucketDto>();
        for (var i = 0; i <= edges.Length; i++)
        {
            decimal? lo = i == 0 ? null : edges[i - 1];
            decimal? hi = i == edges.Length ? null : edges[i];
            var inB = all.Where(x => (lo is null || x.ChangePercent >= lo) && (hi is null || x.ChangePercent < hi))
                .OrderByDescending(x => x.ChangePercent).Select(x => x.Symbol).ToList();
            var label = lo is null ? $"< {hi:0.#}%" : hi is null ? $"≥ {lo:0.#}%" : $"{lo:0.#} → {hi:0.#}%";
            dist.Add(new BucketDto(label, lo, hi, inB.Count, inB));
        }

        var breadth = new BreadthDto(all.Count(x => x.ChangePercent > 0), all.Count(x => x.ChangePercent < 0),
            all.Count(x => x.ChangePercent == 0), all.Count(x => x.Status == "ceiling"), all.Count(x => x.Status == "floor"),
            all.Count == 0 ? 0 : Math.Round(all.Average(x => x.ChangePercent), 2), all.Sum(x => x.Value));

        return new OverviewDto(period, DateTime.UtcNow, breadth, sectors, dist,
            all.OrderByDescending(x => x.ChangePercent).Take(5).ToList(),
            all.OrderBy(x => x.ChangePercent).Take(5).ToList(),
            all.OrderByDescending(x => x.Value).Take(5).ToList());
    }

    /// <summary>Khuyến nghị cho mọi mã, điểm cao → thấp (cache 60 giây).</summary>
    public async Task<List<RecommendationDto>> RecommendationsAsync(CancellationToken ct) =>
        (await cache.GetOrCreateAsync("overview:recs", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            return await ComputeRecommendationsAsync(ct);
        }))!;

    private async Task<List<RecommendationDto>> ComputeRecommendationsAsync(CancellationToken ct)
    {
        var candles = await CandlesAsync(ct);
        var since = DateTime.UtcNow.AddDays(-3);
        var news = await cache.GetOrCreateAsync("overview:news", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            return await db.News.AsNoTracking().Where(x => x.PublishedAt >= since)
                .Select(x => new { x.Symbol, x.Sentiment }).ToListAsync(ct);
        });
        var macro = news!.Where(x => x.Symbol == null).Select(x => x.Sentiment).DefaultIfEmpty(0).Average();
        var trading = PriceRules.IsTradingDay(PriceRules.VnToday());

        return market.All().Where(s => s.Price > 0).Select(s =>
        {
            var bars = candles.GetValueOrDefault(s.Symbol) ?? [];
            var closes = bars.Select(b => (double)b.Close).ToList();
            var vols = bars.Select(b => b.Volume).ToList();
            long todayVol = 0;
            if (trading) { closes.Add((double)s.Price); todayVol = s.Volume; }
            else if (vols.Count > 0) { todayVol = vols[^1]; vols.RemoveAt(vols.Count - 1); }
            var t = Indicators.Compute(closes, vols, todayVol);

            decimal Ret(int k) => CloseAgo(s, bars, k, trading) is { } b && b > 0 ? Math.Round((s.Price - b) / b * 100, 2) : 0;
            var r5 = Ret(5); var r20 = Ret(20); var r60 = Ret(60);
            var day = s.RefPrice > 0 ? Math.Round((s.Price - s.RefPrice) / s.RefPrice * 100, 2) : 0;
            var own = news.Where(x => x.Symbol == s.Symbol).Select(x => x.Sentiment).ToList();
            var senti = Math.Round((own.Count > 0 ? own.Average() : 0) * 0.8 + macro * 0.2, 2);

            var price = (double)s.Price;
            var reasons = new List<string>();
            double score = 0;
            void Add(double pts, string why) { score += pts; if (Math.Abs(pts) >= 3) reasons.Add($"{(pts > 0 ? "+" : "−")} {why}"); }

            if (t.Ma20 is { } m20) Add(price > m20 ? 15 : -15, price > m20 ? "Giá trên MA20" : "Giá dưới MA20");
            if (t.Ma20 is { } a && t.Ma50 is { } b2) Add(a > b2 ? 10 : -10, a > b2 ? "MA20 nằm trên MA50 (xu hướng tăng)" : "MA20 nằm dưới MA50 (xu hướng giảm)");
            if (t.MacdHist is { } macd) Add(Math.Clamp(macd, -1, 1) * 12, macd > 0 ? "MACD dương" : "MACD âm");
            switch (t.Rsi14)
            {
                case > 78: Add(-20, $"RSI {t.Rsi14:0} quá mua, dễ điều chỉnh"); break;
                case > 70: Add(-8, $"RSI {t.Rsi14:0} vùng cao"); break;
                case < 28: Add(10, $"RSI {t.Rsi14:0} quá bán, có thể hồi"); break;
                case >= 50 and <= 68: Add(5, $"RSI {t.Rsi14:0} khoẻ"); break;
            }
            Add(Math.Clamp((double)r20 / 10, -1, 1) * 15, $"20 phiên {r20:+0.0;-0.0}%");
            Add(Math.Clamp((double)r5 / 5, -1, 1) * 8, $"5 phiên {r5:+0.0;-0.0}%");
            if (t.VolRatio20 is > 1.5) Add(day >= 0 ? 8 : -8, $"Khối lượng gấp {t.VolRatio20:0.0} lần TB20 ({(day >= 0 ? "dòng tiền vào" : "bán mạnh")})");
            if (own.Count > 0) Add(senti * 20, $"Tin tức {(senti >= 0 ? "tích cực" : "tiêu cực")} ({own.Count} tin)");
            if (t.PctFromHigh60 is > -2 && t.Ma20 is { } m && price > m) Add(5, "Sát đỉnh 60 phiên, có thể bứt phá");
            if (t.PctFromHigh60 is < -20) Add(-5, $"Cách đỉnh 60 phiên {t.PctFromHigh60:0}%");

            var sc = (int)Math.Round(Math.Clamp(score, -100, 100));
            var (action, key) = sc switch
            {
                >= 35 => ("Mua", "buy"),
                >= 15 => ("Tích luỹ", "accumulate"),
                > -15 => ("Theo dõi", "hold"),
                > -35 => ("Giảm tỷ trọng", "reduce"),
                _ => ("Bán / tránh", "sell"),
            };

            var last60 = bars.TakeLast(60).ToList();
            decimal? support = bars.Count >= 20 ? bars.TakeLast(20).Min(x => x.Low) : null;
            decimal? resistance = last60.Count >= 20 ? last60.Max(x => x.High) : null;
            var ma20d = t.Ma20 is { } mm ? (decimal)mm : s.Price;
            var stop = PriceRules.RoundTick(Math.Max(Math.Min(ma20d * 0.97m, s.Price * 0.95m), s.Price * 0.9m));
            // Mục tiêu: kháng cự gần (5–20% phía trên); kháng cự quá xa/không có → +10%
            var target = PriceRules.RoundTick(resistance is { } r && r > s.Price * 1.05m && r <= s.Price * 1.2m ? r : s.Price * 1.1m);

            return new RecommendationDto(s.Symbol, s.Name, s.Industry, s.Price, day, sc, action, key,
                reasons.Take(6).ToList(), t.Rsi14, t.Ma20, t.Ma50, t.MacdHist, t.VolRatio20, t.Trend,
                r5, r20, r60, senti, own.Count, support, resistance, stop, target);
        }).OrderByDescending(x => x.Score).ToList();
    }
}
