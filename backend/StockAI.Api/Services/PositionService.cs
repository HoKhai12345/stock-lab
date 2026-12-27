using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Dtos;

namespace StockAI.Api.Services;

/// <summary>Dựng nhật ký vị thế từ lịch sử lệnh: mỗi mã chia thành các vòng mua → bán hết.</summary>
public class PositionService(AppDbContext db, TradingService trading, MarketState market)
{
    public async Task<PositionSummaryDto> GetAsync(Portfolio p, CancellationToken ct)
    {
        var trades = await db.Trades.AsNoTracking().Where(t => t.PortfolioId == p.Id)
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id).ToListAsync(ct);
        var holdings = (await trading.ToDtoAsync(p, ct)).Holdings.ToDictionary(h => h.Symbol);
        var today = PriceRules.VnToday();
        var result = new List<PositionDto>();

        foreach (var g in trades.GroupBy(t => t.Symbol))
        {
            var cycle = new List<Trade>();
            long qty = 0;
            foreach (var t in g)
            {
                cycle.Add(t);
                qty += t.Side == OrderSide.Buy ? t.Quantity : -t.Quantity;
                if (qty <= 0)
                {
                    result.Add(Build(g.Key, cycle, null, today));
                    cycle = [];
                    qty = 0;
                }
            }
            if (cycle.Count > 0) result.Add(Build(g.Key, cycle, holdings.GetValueOrDefault(g.Key), today));
        }

        // Vị thế đang giữ nhưng không còn lệnh (dữ liệu cũ) — vẫn hiện để không "mất" cổ phiếu
        foreach (var h in holdings.Values.Where(h => result.All(r => !(r.Open && r.Symbol == h.Symbol))))
            result.Add(new PositionDto(h.Symbol, NameOf(h.Symbol), true, h.OpenedAt ?? DateTime.UtcNow, null, 0,
                h.Quantity, h.Quantity, h.Quantity, 0, h.AvgPrice, null, h.MarketPrice, h.AvgPrice * h.Quantity, 0, 0,
                0, h.UnrealizedPnl, h.UnrealizedPnl, h.UnrealizedPnlPercent, []));

        var ordered = result.OrderByDescending(r => r.Open).ThenByDescending(r => r.ClosedAt ?? r.OpenedAt).ToList();
        var closed = ordered.Where(r => !r.Open).ToList();
        return new PositionSummaryDto(ordered.Count(r => r.Open), closed.Count,
            closed.Count(r => r.TotalPnl > 0), closed.Count(r => r.TotalPnl <= 0),
            ordered.Sum(r => r.RealizedPnl), ordered.Sum(r => r.UnrealizedPnl ?? 0), ordered);
    }

    private string NameOf(string symbol) => market.Get(symbol)?.Name ?? "";

    private PositionDto Build(string symbol, List<Trade> cycle, HoldingDto? holding, DateOnly today)
    {
        var buys = cycle.Where(t => t.Side == OrderSide.Buy).ToList();
        var sells = cycle.Where(t => t.Side == OrderSide.Sell).ToList();
        long bought = buys.Sum(t => t.Quantity), sold = sells.Sum(t => t.Quantity);
        decimal buyValue = buys.Sum(t => t.Price * t.Quantity), sellValue = sells.Sum(t => t.Price * t.Quantity);
        var realized = sells.Sum(t => t.RealizedPnl ?? 0);
        var open = holding is not null;
        decimal? unrealized = open ? holding!.UnrealizedPnl : null;
        var total = realized + (unrealized ?? 0);

        long running = 0, max = 0;
        var events = cycle.Select(t =>
        {
            running += t.Side == OrderSide.Buy ? t.Quantity : -t.Quantity;
            max = Math.Max(max, running);
            return new PositionEventDto(t.Id, t.CreatedAt, t.Side.ToString(), t.Quantity, t.Price, t.Fee, t.RealizedPnl,
                t.Note, Math.Max(0, running));
        }).ToList();

        var openedAt = cycle[0].CreatedAt;
        DateTime? closedAt = open ? null : cycle[^1].CreatedAt;
        var days = (closedAt is { } c ? PriceRules.VnDate(c) : today).DayNumber - PriceRules.VnDate(openedAt).DayNumber;

        return new PositionDto(symbol, NameOf(symbol), open, openedAt, closedAt, Math.Max(0, days),
            open ? holding!.Quantity : 0, max, bought, sold,
            bought == 0 ? 0 : Math.Round(buyValue / bought, 2), sold == 0 ? null : Math.Round(sellValue / sold, 2),
            open ? holding!.MarketPrice : market.Get(symbol)?.Price,
            buyValue, sellValue, cycle.Sum(t => t.Fee), realized, unrealized, total,
            buyValue == 0 ? null : Math.Round(total / buyValue * 100, 2), events);
    }
}
