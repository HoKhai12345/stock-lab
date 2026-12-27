using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Dtos;
using StockAI.Api.Services.Ai;

namespace StockAI.Api.Services;

/// <summary>So sánh hiệu quả đầu tư giữa người chơi và các AI.</summary>
public class PerformanceService(AppDbContext db, TradingService trading, AiBotRegistry bots)
{
    public const string HumanColor = "#4f8cff";

    public async Task<PerformanceDto> GetAsync(Portfolio p, string id, string name, string color, CancellationToken ct)
    {
        var dto = trading.ToDto(p);
        var trades = await db.Trades.AsNoTracking().Where(t => t.PortfolioId == p.Id).ToListAsync(ct);
        var closed = trades.Where(t => t.RealizedPnl.HasValue).ToList();

        var snaps = await db.Snapshots.AsNoTracking().Where(s => s.PortfolioId == p.Id)
            .OrderBy(s => s.Time).Select(s => new EquityPointDto(s.Time, s.Equity)).ToListAsync(ct);
        var curve = Downsample(snaps, 300);
        curve.Add(new EquityPointDto(DateTime.UtcNow, dto.Equity));

        decimal peak = p.InitialCash, maxDd = 0;
        foreach (var pt in snaps.Append(new EquityPointDto(DateTime.UtcNow, dto.Equity)))
        {
            peak = Math.Max(peak, pt.Equity);
            if (peak > 0) maxDd = Math.Max(maxDd, (peak - pt.Equity) / peak * 100);
        }

        return new PerformanceDto(id, name, color, dto.Equity, dto.ReturnPercent, trades.Count, closed.Count,
            closed.Count == 0 ? 0 : Math.Round(closed.Count(t => t.RealizedPnl > 0) * 100.0 / closed.Count, 1),
            closed.Sum(t => t.RealizedPnl ?? 0), Math.Round(maxDd, 2), curve);
    }

    /// <summary>Người chơi + mọi AI đang bật (hoặc đã từng giao dịch), xếp theo lợi nhuận.</summary>
    public async Task<CompareDto> CompareAsync(int userId, CancellationToken ct)
    {
        var list = new List<PerformanceDto>
        {
            await GetAsync(await trading.GetPortfolioAsync(userId, PortfolioKind.Human, ct), "human", "Bạn", HumanColor, ct),
        };

        var withHistory = await db.Portfolios.Where(p => p.UserId == userId && p.Kind == PortfolioKind.Ai)
            .Where(p => db.Trades.Any(t => t.PortfolioId == p.Id)).Select(p => p.AiBot).ToListAsync(ct);

        foreach (var bot in bots.All.Where(b => b.IsActive || withHistory.Contains(b.Id)))
        {
            var p = await trading.GetPortfolioAsync(userId, PortfolioKind.Ai, ct, bot.Id);
            list.Add(await GetAsync(p, bot.Id, bot.Name, bot.Config.Color, ct));
        }

        list = list.OrderByDescending(x => x.ReturnPercent).ToList();
        var leader = list[0];
        var human = list.First(x => x.Id == "human");
        var rank = list.IndexOf(human) + 1;
        var verdict = list.Count == 1
            ? "Chưa có AI nào đang hoạt động."
            : leader.Id == "human"
                ? $"Bạn đang dẫn đầu, hơn {list[1].Name} {human.ReturnPercent - list[1].ReturnPercent:N2} điểm %."
                : $"{leader.Name} đang dẫn đầu ({leader.ReturnPercent:+0.00;-0.00}%). Bạn xếp hạng {rank}/{list.Count}.";
        return new CompareDto(list, leader.Id, verdict);
    }

    private static List<EquityPointDto> Downsample(List<EquityPointDto> points, int max)
    {
        if (points.Count <= max) return [.. points];
        var step = (double)points.Count / max;
        return Enumerable.Range(0, max).Select(i => points[(int)(i * step)]).ToList();
    }
}
