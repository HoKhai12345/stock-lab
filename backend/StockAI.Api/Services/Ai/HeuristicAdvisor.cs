using System.Text;

namespace StockAI.Api.Services.Ai;

/// <summary>
/// Đối thủ "không dùng AI" để làm mốc so sánh: điểm = sentiment tin tức + động lượng giá + kỹ thuật (MA, RSI, MACD).
/// Giữ 3–4 mã điểm cao nhất, tỷ trọng bằng nhau; cắt lỗ dưới MA20/-7%, mục tiêu +15%.
/// </summary>
public class HeuristicAdvisor : IAiAdvisor
{
    public Task<AiPlan> PlanAsync(AiContext ctx, CancellationToken ct)
    {
        var held = ctx.Portfolio.Holdings.ToDictionary(h => h.Symbol);
        var previous = ctx.Memory.PreviousTargets.Select(t => t.Symbol).Concat(held.Keys).ToHashSet();
        var allowed = ctx.Rules.AllowedSymbols?.ToHashSet();

        var scored = ctx.Market
            .Where(s => allowed is null || allowed.Contains(s.Symbol))
            .Select(s =>
            {
                var t = s.Tech;
                var tech = 0.0;
                if (t.Ma20 is { } m20) tech += (double)s.Price > m20 ? 0.1 : -0.1;
                if (t.Ma50 is { } m50) tech += (double)s.Price > m50 ? 0.05 : -0.05;
                if (t.MacdHist is { } macd) tech += Math.Clamp(macd, -1, 1) * 0.1;
                if (t.Rsi14 is > 75) tech -= 0.2;      // quá mua, tránh mua đuổi
                else if (t.Rsi14 is < 30) tech += 0.05; // quá bán, có thể hồi
                var score = s.NewsSentiment * 0.4 + (double)s.Return5dPercent / 10 * 0.25 + (double)s.Return20dPercent / 20 * 0.15
                            + tech + (previous.Contains(s.Symbol) ? 0.05 : 0); // ưu tiên giữ mã cũ, tránh đổi liên tục
                return new { s, Score = score };
            })
            .OrderByDescending(x => x.Score)
            .ToList();

        var picks = scored.Where(x => x.Score > 0.1).Take(Math.Min(4, ctx.Rules.MaxPositions)).ToList();
        var investable = 1 - ctx.Rules.MinCashPercent / 100;
        var weight = picks.Count == 0 ? 0 : Math.Min(ctx.Rules.MaxWeightPerStock, investable / picks.Count);

        var plan = new AiPlan
        {
            Targets = picks.Select(x =>
            {
                var s = x.s;
                held.TryGetValue(s.Symbol, out var h);
                var ma20 = s.Tech.Ma20 is { } m ? (decimal)m : s.Price;
                // Giữ điểm cắt lỗ cũ nếu cao hơn (không hạ cắt lỗ); mặc định: dưới MA20 3% hoặc -7%
                var stop = PriceRules.RoundTick(Math.Min(ma20 * 0.97m, s.Price * 0.93m));
                if (h?.StopPrice is { } oldStop && oldStop > stop && oldStop < s.Price) stop = oldStop;
                var target = h?.TargetPrice ?? PriceRules.RoundTick((h?.AvgPrice > 0 ? h.AvgPrice : s.Price) * 1.15m);
                return new AiTarget
                {
                    Symbol = s.Symbol,
                    Weight = Math.Round(weight, 3),
                    Confidence = Math.Round(Math.Min(0.9, 0.5 + x.Score), 2),
                    Reason = $"Điểm {x.Score:0.00}: sentiment tin {s.NewsSentiment:+0.00;-0.00} ({s.NewsCount} tin), " +
                             $"5 phiên {s.Return5dPercent:+0.0;-0.0}%, 20 phiên {s.Return20dPercent:+0.0;-0.0}%, " +
                             $"RSI {s.Tech.Rsi14?.ToString("0") ?? "—"}, xu hướng {s.Tech.Trend}",
                    Thesis = h?.Thesis ?? $"Động lượng + tin tức tích cực, xu hướng {s.Tech.Trend}. Sai nếu thủng MA20.",
                    StopLoss = stop,
                    TakeProfit = target,
                    HorizonDays = h?.HorizonDays ?? 10,
                };
            }).ToList(),
        };

        var pos = ctx.News.Count(n => n.Sentiment > 0.1);
        var neg = ctx.News.Count(n => n.Sentiment < -0.1);
        var sb = new StringBuilder($"{ctx.News.Count} tin gần đây: {pos} tích cực, {neg} tiêu cực. ");
        var hot = ctx.News.Where(n => n.Symbol != null).GroupBy(n => n.Symbol).OrderByDescending(g => g.Count()).Take(3).Select(g => g.Key);
        if (hot.Any()) sb.Append($"Mã được nhắc nhiều: {string.Join(", ", hot)}.");
        plan.NewsDigest = sb.ToString();

        var uptrend = ctx.Market.Count(s => s.Tech.Ma20 is { } m && (double)s.Price > m);
        plan.MarketView = $"[{SessionPhase.NameOf(ctx.Session.Phase)}] " +
                          (pos >= neg ? "Tâm lý tin tức nghiêng về tích cực. " : "Tâm lý tin tức thận trọng. ") +
                          $"{uptrend}/{ctx.Market.Count} mã trên MA20. " +
                          (picks.Count == 0 ? "Không có mã đủ điểm, giữ tiền mặt." : $"Chọn {picks.Count} mã điểm cao nhất.");

        if (ctx.Session.Phase == "premarket" || (ctx.Memory.TodayPlan is null && ctx.Session.Phase != "postmarket" && ctx.Session.Phase != "holiday"))
            plan.DayPlan = picks.Count == 0
                ? "Hôm nay đứng ngoài, chờ tín hiệu rõ hơn."
                : $"Hôm nay ưu tiên {string.Join(", ", picks.Select(p => p.s.Symbol))}; không mua mã RSI > 75; cắt lỗ theo điểm đã đặt.";

        plan.Lessons = ctx.Memory.RecentlyClosed.Select(c => new AiLesson
        {
            Symbol = c.Symbol,
            Lesson = c.RealizedPnl >= 0
                ? $"Lãi {c.RealizedPnlPercent:0.0}%: điểm chốt hợp lý, tiếp tục giữ kỷ luật mục tiêu."
                : $"Lỗ {c.RealizedPnlPercent:0.0}%: tín hiệu vào lệnh chưa đủ mạnh; lần sau chờ xác nhận xu hướng trên MA20 rõ hơn.",
        }).ToList();
        return Task.FromResult(plan);
    }
}
