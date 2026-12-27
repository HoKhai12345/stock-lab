using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Services.MarketData;

namespace StockAI.Api.Services;

public record RealTradeInput(string Symbol, string Side, long Quantity, decimal Price, decimal? Fee, decimal? Tax, DateOnly TradeDate, string? Note);
public record RealCashInput(DateOnly Date, decimal Amount, string Kind, string? Note);
public record RealTotalInput(decimal? TotalAssets);
public record RealPlanInput(decimal? StopPrice, decimal? TargetPrice, string? Thesis);
public record RealTradeDto(long Id, string Symbol, string Side, long Quantity, decimal Price, decimal Fee, decimal Tax,
    decimal Value, DateOnly TradeDate, string? Note, decimal? RealizedPnl);
public record RealCashDto(long Id, DateOnly Date, decimal Amount, string Kind, string? Note);
public record RealSignalDto(string Action, string ActionKey, int Score, decimal StopLoss, decimal TakeProfit, double? Rsi14, string Trend, List<string> Reasons);
public record RealPositionDto(string Symbol, string Name, string Industry, long Quantity, decimal AvgCost, decimal Price, decimal RefPrice,
    decimal MarketValue, decimal CostValue, decimal UnrealizedPnl, decimal UnrealizedPnlPercent, decimal DayPnl, decimal DayChangePercent,
    decimal Weight, decimal RealizedPnl, DateOnly? FirstBuy, int HoldingDays, RealSignalDto? Signal, List<string> Alerts,
    decimal? PlanStop, decimal? PlanTarget, string? Thesis, string? LastNote);
public record RealClosedDto(string Symbol, decimal RealizedPnl, int Trades);
public record RealSliceDto(string Name, decimal Value, decimal Weight);
public record RealCurvePointDto(DateOnly Date, decimal MarketValue, decimal CostBasis, decimal Pnl);
public record RealSummaryDto(decimal Cash, decimal NetDeposits, bool HasCashFlows, decimal HoldingsValue, decimal CostValue, decimal Equity,
    decimal UnrealizedPnl, decimal RealizedPnl, decimal Dividends, decimal TotalFees, decimal TotalPnl, decimal TotalPnlPercent,
    decimal DayPnl, decimal DayPnlPercent, int TradeCount, List<RealPositionDto> Positions, List<RealClosedDto> Closed,
    List<RealSliceDto> Industries, List<string> Warnings, List<RealCurvePointDto> Curve,
    decimal? ManualTotal, DateOnly? ManualTotalDate, bool HasDeposits);

/// <summary>
/// Danh mục THẬT do người dùng tự nhập (không có API từ công ty chứng khoán): tính vị thế theo giá vốn bình quân,
/// lãi/lỗ, phân bổ ngành, đường lãi/lỗ theo ngày và gắn tín hiệu kỹ thuật cho từng mã để phân tích.
/// </summary>
public class RealPortfolioService(AppDbContext db, MarketState market, MarketOverviewService overview, IServiceProvider sp, ILogger<RealPortfolioService> log)
{
    public const decimal DefaultFeeRate = 0.0015m; // phí môi giới phổ biến 0,15%
    public const decimal SellTaxRate = 0.001m;     // thuế TNCN bán 0,1%
    private static readonly System.Globalization.CultureInfo Vi = new("vi-VN");

    private sealed class Pos
    {
        public long Qty;
        public decimal Cost;
        public decimal Realized;
        public int Trades;
        public DateOnly? FirstBuy;
        public decimal Avg => Qty > 0 ? Cost / Qty : 0;
    }

    /// <summary>Chạy lại toàn bộ giao dịch theo thời gian (giá vốn bình quân). Trả lỗi nếu bán quá số đang có.</summary>
    private static (Dictionary<string, Pos> Pos, Dictionary<long, decimal> RealizedByTrade, string? Error) Replay(IEnumerable<RealTrade> trades)
    {
        var pos = new Dictionary<string, Pos>();
        var realizedBy = new Dictionary<long, decimal>();
        foreach (var t in trades.OrderBy(t => t.TradeDate).ThenBy(t => t.Side).ThenBy(t => t.Id))
        {
            if (!pos.TryGetValue(t.Symbol, out var p)) pos[t.Symbol] = p = new Pos();
            p.Trades++;
            if (t.Side == OrderSide.Buy)
            {
                if (p.Qty == 0) p.FirstBuy = t.TradeDate;
                p.Qty += t.Quantity;
                p.Cost += t.Quantity * t.Price + t.Fee;
            }
            else
            {
                if (t.Quantity > p.Qty)
                    return (pos, realizedBy, $"Bán {t.Quantity.ToString("N0", Vi)} {t.Symbol} ngày {t.TradeDate:dd/MM/yyyy} nhưng lúc đó chỉ có {p.Qty.ToString("N0", Vi)} cổ phiếu.");
                var costOut = p.Avg * t.Quantity;
                var pnl = t.Quantity * t.Price - t.Fee - t.Tax - costOut;
                realizedBy[t.Id] = Math.Round(pnl, 0);
                p.Realized += pnl;
                p.Cost -= costOut;
                p.Qty -= t.Quantity;
                if (p.Qty == 0) { p.Cost = 0; p.FirstBuy = null; }
            }
        }
        return (pos, realizedBy, null);
    }

    public async Task<List<RealTradeDto>> TradesAsync(int userId, string? symbol, CancellationToken ct)
    {
        var all = await db.RealTrades.AsNoTracking().Where(t => t.UserId == userId).ToListAsync(ct);
        var (_, realized, _) = Replay(all);
        return all.Where(t => symbol == null || t.Symbol == symbol.ToUpperInvariant())
            .OrderByDescending(t => t.TradeDate).ThenByDescending(t => t.Id)
            .Select(t => new RealTradeDto(t.Id, t.Symbol, t.Side.ToString(), t.Quantity, t.Price, t.Fee, t.Tax,
                t.Quantity * t.Price, t.TradeDate, t.Note, realized.TryGetValue(t.Id, out var r) ? r : null)).ToList();
    }

    /// <summary>Chuẩn hoá + kiểm tra một giao dịch nhập tay. Mã chưa có trong hệ thống thì thử thêm từ nguồn giá thật.</summary>
    public async Task<(RealTrade? Trade, string? Error)> BuildAsync(int userId, RealTradeInput i, RealTrade? into, CancellationToken ct)
    {
        var symbol = (i.Symbol ?? "").Trim().ToUpperInvariant();
        if (symbol.Length is < 3 or > 10) return (null, "Mã cổ phiếu không hợp lệ");
        if (!Enum.TryParse<OrderSide>(i.Side, true, out var side)) return (null, "Chiều giao dịch phải là Buy hoặc Sell");
        if (i.Quantity <= 0) return (null, "Khối lượng phải > 0");
        var price = i.Price is > 0 and < 1000 ? i.Price * 1000 : i.Price; // nhập 47.7 (nghìn đồng) → 47.700
        if (price <= 0) return (null, "Giá phải > 0");
        if (i.TradeDate > PriceRules.VnToday()) return (null, "Ngày giao dịch không được ở tương lai");
        if (i.Fee < 0 || i.Tax < 0) return (null, "Phí/thuế không được âm");
        if (market.Get(symbol) is null && await AddSymbolAsync(symbol, ct) is { } err) return (null, err);

        var value = i.Quantity * price;
        var t = into ?? new RealTrade { UserId = userId };
        t.Symbol = symbol;
        t.Side = side;
        t.Quantity = i.Quantity;
        t.Price = price;
        t.Fee = Math.Round(i.Fee ?? value * DefaultFeeRate, 0);
        t.Tax = Math.Round(i.Tax ?? (side == OrderSide.Sell ? value * SellTaxRate : 0), 0);
        t.TradeDate = i.TradeDate;
        t.Note = string.IsNullOrWhiteSpace(i.Note) ? null : i.Note.Trim();
        return (t, null);
    }

    /// <summary>Kiểm tra cả lịch sử sau khi thêm/sửa/xoá (không bán quá số cổ phiếu đang có ở bất kỳ thời điểm nào).</summary>
    public async Task<string?> ValidateAsync(int userId, IEnumerable<RealTrade> pendingAdds, long? removeId, CancellationToken ct)
    {
        var all = await db.RealTrades.AsNoTracking().Where(t => t.UserId == userId && t.Id != (removeId ?? 0)).ToListAsync(ct);
        var adds = pendingAdds.ToList();
        var editedIds = adds.Where(a => a.Id != 0).Select(a => a.Id).ToHashSet();
        all = all.Where(t => !editedIds.Contains(t.Id)).Concat(adds).ToList();
        return Replay(all).Error;
    }

    private async Task<string?> AddSymbolAsync(string symbol, CancellationToken ct)
    {
        if (sp.GetService<VnMarketDataClient>() is not { } client) return $"Mã {symbol} chưa có trong hệ thống";
        try
        {
            var q = (await client.GetQuotesAsync([symbol], ct)).FirstOrDefault(x => x.Symbol == symbol);
            var price = q is null ? 0 : q.Price > 0 ? q.Price : q.RefPrice;
            if (price <= 0) return $"Không tìm thấy mã {symbol} trên sàn";
            var stock = new Stock
            {
                Symbol = symbol, Name = symbol, Industry = "Khác", Exchange = "",
                RefPrice = q!.RefPrice, Price = price, Open = q.Open, High = Math.Max(q.High, price), Low = q.Low > 0 ? q.Low : price,
                Volume = q.Volume, UpdatedAt = DateTime.UtcNow,
            };
            db.Stocks.Add(stock);
            await db.SaveChangesAsync(ct);
            market.Set(stock);
            // Lịch sử giá cho biểu đồ / chỉ báo (nguồn giá trên server sẽ tự cập nhật mã mới từ phiên sau)
            var bars = await client.GetDailyBarsAsync(symbol, DateTime.UtcNow.AddDays(-400), DateTime.UtcNow, ct);
            if (bars.Count > 0 && !await db.Candles.AnyAsync(c => c.Symbol == symbol, ct))
            {
                db.Candles.AddRange(bars.Select(b => new PriceCandle
                    { Symbol = symbol, Date = b.Date, Open = b.Open, High = b.High, Low = b.Low, Close = b.Close, Volume = b.Volume }));
                await db.SaveChangesAsync(ct);
            }
            db.ChangeTracker.Clear();
            log.LogInformation("Added symbol {Symbol} from real trade entry ({Bars} bars)", symbol, bars.Count);
            return null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Add symbol {Symbol} failed: {Message}", symbol, ex.Message);
            return $"Không lấy được giá mã {symbol}: {ex.Message}";
        }
    }

    public async Task<RealSummaryDto> SummaryAsync(int userId, CancellationToken ct)
    {
        var trades = await db.RealTrades.AsNoTracking().Where(t => t.UserId == userId).ToListAsync(ct);
        var flows = await db.RealCashFlows.AsNoTracking().Where(c => c.UserId == userId).ToListAsync(ct);
        var (pos, _, error) = Replay(trades);
        var recs = (await overview.RecommendationsAsync(ct)).ToDictionary(r => r.Symbol);
        var today = PriceRules.VnToday();

        var account = await db.RealAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct);
        var plans = await db.RealPlans.AsNoTracking().Where(p => p.UserId == userId).ToDictionaryAsync(p => p.Symbol, ct);
        var netDeposits = flows.Where(f => f.Kind != "dividend").Sum(f => f.Amount);
        var dividends = flows.Where(f => f.Kind == "dividend").Sum(f => f.Amount);
        var cash = CashSince(null, null, trades, flows);
        var manual = account?.TotalAssets is { } total && account.TotalAssetsDate is { } setDate ? (Total: total, Date: setDate) : ((decimal Total, DateOnly Date)?)null;
        // Tổng tài sản tự nhập: tiền mặt = tổng − giá trị CP lúc nhập, cộng/trừ tiếp các lệnh, nạp/rút sau ngày nhập
        if (manual is { } m) cash = m.Total - account!.HoldingsValueAtSet + CashSince(m.Date, account.UpdatedAt, trades, flows);

        var open = pos.Where(kv => kv.Value.Qty > 0).ToList();
        var rows = open.Select(kv =>
        {
            var p = kv.Value;
            var s = market.Get(kv.Key);
            var price = s is { Price: > 0 } ? s.Price : p.Avg;
            var refPrice = s is { RefPrice: > 0 } ? s.RefPrice : price;
            return (Symbol: kv.Key, P: p, S: s, Price: price, Ref: refPrice, Value: p.Qty * price);
        }).ToList();
        var holdingsValue = rows.Sum(r => r.Value);
        var equity = cash + holdingsValue;
        var hasCash = manual is not null || flows.Count > 0;
        var hasDeposits = flows.Any(f => f.Kind is "deposit" or "withdraw");
        // Tỷ trọng: có nhập tiền → trên tổng tài sản (gồm tiền mặt); chưa có → trên giá trị cổ phiếu
        var denom = hasCash && equity > 0 ? equity : holdingsValue;

        var positions = rows.Select(r =>
        {
            var cost = r.P.Cost;
            var upnl = r.Value - cost;
            var weight = denom > 0 ? Math.Round(r.Value / denom * 100, 1) : 0;
            recs.TryGetValue(r.Symbol, out var rec);
            var signal = rec is null ? null : new RealSignalDto(rec.Action, rec.ActionKey, rec.Score, rec.StopLoss, rec.TakeProfit, rec.Rsi14, rec.Trend, rec.Reasons);
            var pct = cost > 0 ? Math.Round(upnl / cost * 100, 2) : 0;
            var alerts = new List<string>();
            if (pct <= -7) alerts.Add($"Đang lỗ {pct:0.0}% — xem lại kỷ luật cắt lỗ");
            if (rec is not null && r.Price < rec.StopLoss * 0.999m && rec.ActionKey is "reduce" or "sell") alerts.Add("Thủng vùng hỗ trợ kỹ thuật");
            if (rec is { ActionKey: "reduce" or "sell" }) alerts.Add($"Tín hiệu kỹ thuật: {rec.Action}");
            if (rec?.Rsi14 is > 75 && pct >= 15) alerts.Add($"Lãi {pct:0}% và RSI {rec.Rsi14:0} cao — cân nhắc chốt lời một phần");
            if (rec is not null && r.Price >= rec.TakeProfit) alerts.Add("Đã chạm vùng mục tiêu kỹ thuật");
            plans.TryGetValue(r.Symbol, out var plan);
            if (plan?.StopPrice is { } ps && r.Price <= ps) alerts.Insert(0, $"Giá đã chạm điểm cắt lỗ bạn đặt ({ps / 1000:0.00})");
            if (plan?.TargetPrice is { } pt && r.Price >= pt) alerts.Insert(0, $"Giá đã chạm mục tiêu bạn đặt ({pt / 1000:0.00})");
            var lastNote = trades.Where(t => t.Symbol == r.Symbol && t.Side == OrderSide.Buy && t.Note != null)
                .OrderByDescending(t => t.TradeDate).ThenByDescending(t => t.Id).Select(t => t.Note).FirstOrDefault();
            return new RealPositionDto(r.Symbol, r.S?.Name ?? r.Symbol, r.S?.Industry ?? "Khác", r.P.Qty, Math.Round(r.P.Avg, 0), r.Price, r.Ref,
                r.Value, Math.Round(cost, 0), Math.Round(upnl, 0), pct, (r.Price - r.Ref) * r.P.Qty,
                r.Ref > 0 ? Math.Round((r.Price - r.Ref) / r.Ref * 100, 2) : 0, weight, Math.Round(r.P.Realized, 0),
                r.P.FirstBuy, r.P.FirstBuy is { } fb ? today.DayNumber - fb.DayNumber : 0, signal, alerts,
                plan?.StopPrice, plan?.TargetPrice, plan?.Thesis, lastNote);
        }).OrderByDescending(p => p.MarketValue).ToList();

        var unrealized = positions.Sum(p => p.UnrealizedPnl);
        var realized = Math.Round(pos.Values.Sum(p => p.Realized), 0);
        var fees = trades.Sum(t => t.Fee + t.Tax);
        // Có vốn nạp ròng → lãi/lỗ = tổng tài sản − vốn nạp; chưa có → lãi/lỗ trên cổ phiếu (đã + chưa chốt)
        var totalPnl = hasDeposits && manual is null ? equity - netDeposits : realized + unrealized + dividends;
        var basis = hasDeposits && manual is null ? netDeposits : trades.Where(t => t.Side == OrderSide.Buy).Sum(t => t.Quantity * t.Price);
        var dayPnl = positions.Sum(p => p.DayPnl);
        var prevValue = holdingsValue - dayPnl + (hasCash ? cash : 0);

        var industries = positions.GroupBy(p => p.Industry)
            .Select(g => new RealSliceDto(g.Key, g.Sum(x => x.MarketValue), denom > 0 ? Math.Round(g.Sum(x => x.MarketValue) / denom * 100, 1) : 0))
            .OrderByDescending(x => x.Value).ToList();
        if (hasCash && cash > 0) industries.Add(new RealSliceDto("Tiền mặt", cash, denom > 0 ? Math.Round(cash / denom * 100, 1) : 0));

        var warnings = new List<string>();
        if (error is not null) warnings.Add("Dữ liệu chưa khớp: " + error);
        if (hasCash && cash < 0) warnings.Add($"Tiền mặt tính ra âm ({cash:N0} đ): có thể thiếu giao dịch nạp tiền, hoặc bạn dùng margin.");
        if (!hasCash && trades.Count > 0) warnings.Add("Chưa nhập tổng tài sản / nạp tiền: chưa biết tiền mặt, tỷ trọng tính trên giá trị cổ phiếu.");
        foreach (var p in positions.Where(p => holdingsValue > 0 && p.MarketValue / holdingsValue > 0.3m))
            warnings.Add($"{p.Symbol} chiếm {p.MarketValue / holdingsValue * 100:0}% giá trị cổ phiếu — mức tập trung cao.");
        foreach (var g in industries.Where(x => x.Name != "Tiền mặt" && holdingsValue > 0 && x.Value / holdingsValue > 0.5m && positions.Count > 1))
            warnings.Add($"Ngành {g.Name} chiếm {g.Value / holdingsValue * 100:0}% giá trị cổ phiếu — rủi ro tập trung theo ngành.");
        var weak = positions.Count(p => p.Signal?.ActionKey is "reduce" or "sell");
        if (weak > 0) warnings.Add($"{weak}/{positions.Count} mã đang có tín hiệu kỹ thuật xấu (giảm tỷ trọng / bán).");

        return new RealSummaryDto(Math.Round(cash, 0), netDeposits, hasCash, holdingsValue, positions.Sum(p => p.CostValue), Math.Round(equity, 0),
            unrealized, realized, dividends, fees, Math.Round(totalPnl, 0), basis > 0 ? Math.Round(totalPnl / basis * 100, 2) : 0,
            dayPnl, prevValue > 0 ? Math.Round(dayPnl / prevValue * 100, 2) : 0, trades.Count, positions,
            pos.Where(kv => kv.Value.Qty == 0 && kv.Value.Realized != 0)
                .Select(kv => new RealClosedDto(kv.Key, Math.Round(kv.Value.Realized, 0), kv.Value.Trades))
                .OrderByDescending(x => x.RealizedPnl).ToList(),
            industries, warnings, await CurveAsync(trades, ct),
            manual?.Total, manual?.Date, hasDeposits);
    }

    /// <summary>
    /// Tiền vào/ra từ nạp rút + mua bán. since/after null = tất cả; có giá trị = chỉ các khoản phát sinh từ ngày nhập tổng tài sản
    /// VÀ được nhập vào web sau lúc đó (lệnh cũ nhập bù đã nằm sẵn trong tổng tài sản của CTCK).
    /// </summary>
    private static decimal CashSince(DateOnly? since, DateTime? after, List<RealTrade> trades, List<RealCashFlow> flows)
    {
        bool T(RealTrade t) => since is null || (t.TradeDate >= since && t.CreatedAt > after);
        bool F(RealCashFlow c) => since is null || (c.Date >= since && c.CreatedAt > after);
        return flows.Where(F).Sum(c => c.Amount)
            - trades.Where(t => t.Side == OrderSide.Buy && T(t)).Sum(t => t.Quantity * t.Price + t.Fee)
            + trades.Where(t => t.Side == OrderSide.Sell && T(t)).Sum(t => t.Quantity * t.Price - t.Fee - t.Tax);
    }

    /// <summary>Lưu tổng tài sản người dùng nhập (null = bỏ, quay về tự tính). Chụp giá trị CP hiện tại để suy ra tiền mặt.</summary>
    public async Task SetTotalAsync(int userId, decimal? total, CancellationToken ct)
    {
        var acc = await db.RealAccounts.FirstOrDefaultAsync(a => a.UserId == userId, ct);
        if (acc is null) db.RealAccounts.Add(acc = new RealAccount { UserId = userId });
        acc.TotalAssets = total;
        acc.TotalAssetsDate = total is null ? null : PriceRules.VnToday();
        acc.HoldingsValueAtSet = 0;
        if (total is not null)
        {
            var trades = await db.RealTrades.AsNoTracking().Where(t => t.UserId == userId).ToListAsync(ct);
            acc.HoldingsValueAtSet = Replay(trades).Pos.Where(kv => kv.Value.Qty > 0)
                .Sum(kv => kv.Value.Qty * (market.Get(kv.Key) is { Price: > 0 } s ? s.Price : kv.Value.Avg));
        }
        acc.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task<string?> SetPlanAsync(int userId, string symbol, RealPlanInput i, CancellationToken ct)
    {
        symbol = symbol.Trim().ToUpperInvariant();
        static decimal? Vnd(decimal? v) => v is > 0 and < 1000 ? v * 1000 : v is > 0 ? v : null; // nhập 44.5 (nghìn đồng) → 44.500
        var stop = Vnd(i.StopPrice);
        var target = Vnd(i.TargetPrice);
        if (stop is not null && target is not null && stop >= target) return "Điểm cắt lỗ phải thấp hơn mục tiêu";
        var plan = await db.RealPlans.FirstOrDefaultAsync(p => p.UserId == userId && p.Symbol == symbol, ct);
        var thesis = string.IsNullOrWhiteSpace(i.Thesis) ? null : i.Thesis.Trim();
        if (stop is null && target is null && thesis is null)
        {
            if (plan is not null) db.RealPlans.Remove(plan);
        }
        else
        {
            if (plan is null) db.RealPlans.Add(plan = new RealPlan { UserId = userId, Symbol = symbol });
            plan.StopPrice = stop; plan.TargetPrice = target; plan.Thesis = thesis; plan.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Giá trị thị trường, giá vốn và lãi/lỗ luỹ kế (đã + chưa chốt) theo từng phiên từ giao dịch đầu tiên (tối đa ~2 năm).</summary>
    private async Task<List<RealCurvePointDto>> CurveAsync(List<RealTrade> trades, CancellationToken ct)
    {
        if (trades.Count == 0) return [];
        var today = PriceRules.VnToday();
        var start = trades.Min(t => t.TradeDate);
        if (start < today.AddDays(-730)) start = today.AddDays(-730);
        var symbols = trades.Select(t => t.Symbol).Distinct().ToList();
        var bars = await db.Candles.AsNoTracking().Where(c => symbols.Contains(c.Symbol) && c.Date >= start.AddDays(-10) && c.Date < today)
            .Select(c => new { c.Symbol, c.Date, c.Close }).ToListAsync(ct);
        var closes = bars.GroupBy(b => b.Symbol).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Date).ToList());
        var dates = bars.Where(b => b.Date >= start).Select(b => b.Date).Distinct().Order().ToList();
        dates.Add(today);

        var ordered = trades.OrderBy(t => t.TradeDate).ThenBy(t => t.Side).ThenBy(t => t.Id).ToList();
        var state = new Dictionary<string, Pos>();
        var realized = 0m;
        var idx = 0;
        var cursor = symbols.ToDictionary(s => s, _ => -1);
        var last = symbols.ToDictionary(s => s, _ => 0m);
        var result = new List<RealCurvePointDto>();

        foreach (var d in dates)
        {
            while (idx < ordered.Count && ordered[idx].TradeDate <= d)
            {
                var t = ordered[idx++];
                if (!state.TryGetValue(t.Symbol, out var p)) state[t.Symbol] = p = new Pos();
                if (t.Side == OrderSide.Buy) { p.Qty += t.Quantity; p.Cost += t.Quantity * t.Price + t.Fee; if (last[t.Symbol] == 0) last[t.Symbol] = t.Price; }
                else if (p.Qty > 0)
                {
                    var q = Math.Min(t.Quantity, p.Qty);
                    var c = p.Avg * q;
                    realized += q * t.Price - t.Fee - t.Tax - c;
                    p.Cost -= c; p.Qty -= q;
                }
            }
            foreach (var s in symbols)
            {
                if (d == today && market.Get(s) is { Price: > 0 } live) { last[s] = live.Price; continue; }
                if (!closes.TryGetValue(s, out var list)) continue;
                var i = cursor[s];
                while (i + 1 < list.Count && list[i + 1].Date <= d) i++;
                cursor[s] = i;
                if (i >= 0) last[s] = list[i].Close;
            }
            var mv = state.Sum(kv => kv.Value.Qty * (last[kv.Key] > 0 ? last[kv.Key] : kv.Value.Avg));
            var cb = state.Sum(kv => kv.Value.Cost);
            if (mv == 0 && cb == 0 && realized == 0) continue;
            result.Add(new RealCurvePointDto(d, Math.Round(mv, 0), Math.Round(cb, 0), Math.Round(mv - cb + realized, 0)));
        }
        return result;
    }
}
