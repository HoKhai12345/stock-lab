using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Services.Ai;

namespace StockAI.Api.Services;

public record BacktestRequest(int Days = 250, decimal InitialCash = 100_000_000, AiPlayConfig? Config = null, int RebalanceEvery = 1);
public record BacktestPointDto(DateOnly Date, decimal Equity, decimal Benchmark, decimal Cash, int Positions);
public record BacktestTradeDto(DateOnly Date, string Symbol, string Side, long Quantity, decimal Price, decimal Fee,
    decimal? RealizedPnl, decimal? RealizedPnlPercent, string Reason);
public record BacktestHoldingDto(string Symbol, long Quantity, decimal AvgPrice, decimal Price, decimal PnlPercent);
public record BacktestResultDto(DateOnly From, DateOnly To, int TradingDays, decimal InitialCash, decimal FinalEquity,
    decimal ReturnPercent, decimal BenchmarkReturnPercent, decimal MaxDrawdownPercent, double? Sharpe,
    int Trades, int ClosedTrades, double WinRatePercent, decimal TotalFees, decimal BestTradePercent, decimal WorstTradePercent,
    int StopLossHits, int TakeProfitHits, string Strategy, List<string> Notes,
    List<BacktestPointDto> Curve, List<BacktestTradeDto> TradeLog, List<BacktestHoldingDto> FinalHoldings);

/// <summary>
/// Chạy thử chiến lược "Quy tắc" (HeuristicAdvisor — đúng bộ chấm điểm của bot không dùng AI) trên dữ liệu nến ngày trong DB:
/// - Ngày t: AI chỉ thấy giá đóng cửa tới t-1 và giá mở cửa t (không nhìn trước tương lai); lệnh khớp ở giá mở cửa t.
/// - T+2: cổ phiếu mua và tiền bán về sau 2 phiên. Phí 0,15%, thuế bán 0,1%. Lô 100.
/// - Cắt lỗ / chốt lời / điểm cắt lỗ của kế hoạch kiểm tra theo giá đóng cửa, bán ở giá đóng cửa.
/// - Giới hạn thanh khoản theo cấu hình (X% KL bình quân 20 phiên).
/// - Không có tin tức lịch sử → điểm tin tức = 0; chỉ dựa vào giá/khối lượng. LLM (Gemini/GPT) không được backtest vì tốn phí và không tái lập.
/// Mốc so sánh: rổ chia đều tất cả mã, mua giữ từ ngày đầu.
/// </summary>
public class BacktestService(AppDbContext db, HeuristicAdvisor advisor)
{
    private class Lot { public long Qty; public int SettleIdx; }
    private class Pos
    {
        public long Qty; public decimal Avg; public decimal? Stop; public decimal? Target; public int OpenedIdx;
        public List<Lot> Lots = [];
        public long Available(int idx) => Qty - Lots.Where(l => l.SettleIdx > idx).Sum(l => l.Qty);
    }

    public async Task<BacktestResultDto> RunAsync(int userId, BacktestRequest req, CancellationToken ct)
    {
        var cfg = (req.Config ?? new AiPlayConfig()).Normalize();
        var days = Math.Clamp(req.Days, 20, 1000);
        var initial = Math.Clamp(req.InitialCash, 10_000_000, 100_000_000_000);
        var every = Math.Clamp(req.RebalanceEvery, 1, 20);
        var notes = new List<string>();

        var candles = await db.Candles.AsNoTracking().OrderBy(c => c.Date).ToListAsync(ct);
        var stocks = await db.Stocks.AsNoTracking().ToDictionaryAsync(s => s.Symbol, ct);
        var bySym = candles.GroupBy(c => c.Symbol).ToDictionary(g => g.Key, g => g.ToDictionary(c => c.Date));
        var dates = candles.Select(c => c.Date).Distinct().Order().ToList();
        if (dates.Count < 60) throw new TradingException("Chưa đủ dữ liệu nến ngày (cần ≥ 60 phiên).");

        // 50 phiên đầu để "làm nóng" chỉ báo (MA50)
        const int warmup = 50;
        var start = Math.Max(warmup, dates.Count - days);
        if (dates.Count - start < days) notes.Add($"Chỉ có dữ liệu cho {dates.Count - start} phiên (cần 50 phiên đầu để tính MA50).");

        HashSet<string>? allowed = cfg.Universe switch
        {
            "custom" when cfg.Symbols.Count > 0 => cfg.Symbols.Select(s => s.ToUpperInvariant()).ToHashSet(),
            "watchlist" => (await db.Watchlist.Where(w => w.UserId == userId).Select(w => w.Symbol).ToListAsync(ct)).ToHashSet(),
            _ => null,
        };
        if (allowed is { Count: 0 }) { allowed = null; notes.Add("Danh sách theo dõi trống → dùng tất cả mã."); }
        var symbols = bySym.Keys.Where(s => allowed is null || allowed.Contains(s)).Order().ToList();

        decimal Close(string s, int i) { for (var k = i; k >= 0; k--) if (bySym[s].TryGetValue(dates[k], out var c)) return c.Close; return 0; }
        PriceCandle? Bar(string s, int i) => bySym[s].GetValueOrDefault(dates[i]);

        var cash = initial;
        var pendingCash = new List<(decimal Amount, int SettleIdx)>();
        var pos = new Dictionary<string, Pos>();
        var trades = new List<BacktestTradeDto>();
        var curve = new List<BacktestPointDto>();
        var prevTargets = new List<AiTargetContext>();
        decimal fees = 0;
        int slHits = 0, tpHits = 0;

        // Mốc: rổ chia đều tất cả mã có giá ngày đầu
        var benchSyms = bySym.Keys.Where(s => Close(s, start - 1) > 0).ToList();
        var benchBase = benchSyms.ToDictionary(s => s, s => Close(s, start - 1));

        decimal Equity(int i, bool atOpen) => cash + pendingCash.Sum(p => p.Amount) +
            pos.Sum(kv => kv.Value.Qty * (atOpen ? (Bar(kv.Key, i)?.Open ?? Close(kv.Key, i - 1)) : Close(kv.Key, i)));

        void Fill(int i, string s, OrderSide side, long qty, decimal price, string reason)
        {
            var value = price * qty;
            if (side == OrderSide.Buy)
            {
                var fee = Math.Round(value * PriceRules.FeeRate);
                cash -= value + fee; fees += fee;
                var p = pos.TryGetValue(s, out var e) ? e : pos[s] = new Pos { OpenedIdx = i };
                p.Avg = (p.Avg * p.Qty + value + fee) / (p.Qty + qty);
                p.Qty += qty;
                p.Lots.Add(new Lot { Qty = qty, SettleIdx = i + PriceRules.SettlementDays });
                trades.Add(new BacktestTradeDto(dates[i], s, "Buy", qty, price, fee, null, null, reason));
            }
            else
            {
                var fee = Math.Round(value * (PriceRules.FeeRate + PriceRules.SellTaxRate));
                var p = pos[s];
                var pnl = (price - p.Avg) * qty - fee;
                pendingCash.Add((value - fee, i + PriceRules.SettlementDays)); fees += fee;
                p.Qty -= qty;
                // bán phần đã về: trừ lô cũ nhất trước
                var left = qty;
                foreach (var l in p.Lots.Where(l => l.SettleIdx <= i).ToList())
                { var take = Math.Min(left, l.Qty); l.Qty -= take; left -= take; if (l.Qty == 0) p.Lots.Remove(l); if (left == 0) break; }
                if (p.Qty == 0) pos.Remove(s);
                trades.Add(new BacktestTradeDto(dates[i], s, "Sell", qty, price, fee, Math.Round(pnl),
                    p.Avg > 0 ? Math.Round((price / p.Avg - 1) * 100, 2) : null, reason));
            }
        }

        long LiqCap(string s, int i)
        {
            var vols = Enumerable.Range(Math.Max(0, i - 20), Math.Min(20, i)).Select(k => Bar(s, k)?.Volume ?? 0).Where(v => v > 0).ToList();
            if (vols.Count == 0) return PriceRules.MaxOrderQuantity;
            return Math.Min(PriceRules.MaxOrderQuantity, (long)(vols.Average() * cfg.MaxVolumePercent / 100 / PriceRules.LotSize) * PriceRules.LotSize);
        }

        for (var i = start; i < dates.Count; i++)
        {
            // Tiền bán về
            foreach (var pc in pendingCash.Where(p => p.SettleIdx <= i).ToList()) { cash += pc.Amount; pendingCash.Remove(pc); }
            foreach (var p in pos.Values) p.Lots.RemoveAll(l => l.SettleIdx <= i);

            if ((i - start) % every == 0)
            {
                var equityOpen = Equity(i, true);
                var market = symbols.Select(s =>
                {
                    var bar = Bar(s, i);
                    if (bar is null || bar.Open <= 0) return null;
                    var closes = Enumerable.Range(Math.Max(0, i - 120), Math.Min(120, i)).Select(k => (double)Close(s, k)).Where(c => c > 0).ToList();
                    var vols = Enumerable.Range(Math.Max(0, i - 60), Math.Min(60, i)).Select(k => Bar(s, k)?.Volume ?? 0).ToList();
                    closes.Add((double)bar.Open);
                    var refP = Close(s, i - 1);
                    decimal Ret(int n) { var b = Close(s, i - n); return b > 0 ? Math.Round((bar.Open / b - 1) * 100, 2) : 0; }
                    var st = stocks.GetValueOrDefault(s);
                    return new AiStockContext(s, st?.Name ?? s, st?.Industry ?? "", bar.Open, refP,
                        PriceRules.Ceiling(refP), PriceRules.Floor(refP), refP > 0 ? Math.Round((bar.Open / refP - 1) * 100, 2) : 0, 0,
                        Ret(5), Ret(20), 0, 0, Indicators.Compute(closes, vols, 0));
                }).Where(x => x is not null).Select(x => x!).ToList();

                var holdings = pos.Select(kv =>
                {
                    var price = Bar(kv.Key, i)?.Open ?? Close(kv.Key, i - 1);
                    return new AiHoldingContext(kv.Key, kv.Value.Qty, kv.Value.Available(i), kv.Value.Qty - kv.Value.Available(i), null,
                        kv.Value.Avg, price, kv.Value.Avg > 0 ? Math.Round((price / kv.Value.Avg - 1) * 100, 2) : 0,
                        equityOpen > 0 ? (double)(kv.Value.Qty * price / equityOpen * 100) : 0, i - kv.Value.OpenedIdx,
                        null, kv.Value.Stop, kv.Value.Target, null);
                }).ToList();

                var ctx = new AiContext(
                    new AiSessionContext(PriceRules.ToVn(PriceRules.FromVn(dates[i], new TimeOnly(9, 20))), "Khớp lệnh liên tục", true, true,
                        "open", "", PriceRules.SettlementDays, ""),
                    new AiRulesContext(cfg.Style, AiPlayConfig.StyleText(cfg.Style), cfg.MaxWeightPercent / 100, cfg.MaxPositions,
                        cfg.MinCashPercent, cfg.StopLossPercent, cfg.TakeProfitPercent, "", allowed?.ToList()),
                    new AiPortfolioContext(equityOpen, Math.Round((equityOpen / initial - 1) * 100, 2), cash + pendingCash.Sum(p => p.Amount), cash, pendingCash.Sum(p => p.Amount), holdings),
                    new AiMemoryContext(null, null, prevTargets, [], []),
                    market, []);
                var plan = await advisor.PlanAsync(ctx, ct);
                var targets = plan.Targets.Where(t => t.Weight > 0).ToList();
                prevTargets = targets.Select(t => new AiTargetContext(t.Symbol, t.Weight)).ToList();
                var byT = targets.ToDictionary(t => t.Symbol);

                // Bán trước (chỉ phần đã về)
                foreach (var (s, p) in pos.ToList())
                {
                    var price = Bar(s, i)?.Open ?? 0;
                    if (price <= 0) continue;
                    var want = byT.TryGetValue(s, out var t) ? (long)((double)equityOpen * t.Weight / (double)price) / 100 * 100 : 0;
                    var diff = p.Qty - want;
                    if (diff <= 0 || (want > 0 && diff * price < equityOpen * 0.02m)) continue;
                    var qty = Math.Min(Math.Min(diff, p.Available(i)), LiqCap(s, i)) / 100 * 100;
                    if (qty > 0) Fill(i, s, OrderSide.Sell, qty, price, want == 0 ? "Rời danh mục mục tiêu" : "Giảm tỷ trọng");
                }
                // Mua
                var spendable = cash - equityOpen * (decimal)cfg.MinCashPercent / 100;
                foreach (var t in targets.OrderByDescending(t => t.Confidence))
                {
                    var price = Bar(t.Symbol, i)?.Open ?? 0;
                    if (price <= 0) continue;
                    var have = pos.TryGetValue(t.Symbol, out var p) ? p.Qty : 0;
                    var want = (long)((double)equityOpen * t.Weight / (double)price) / 100 * 100;
                    var qty = want - have;
                    if (qty * price < equityOpen * 0.02m) continue;
                    qty = Math.Min(qty, (long)(spendable / (price * (1 + PriceRules.FeeRate))) / 100 * 100);
                    qty = Math.Min(qty, LiqCap(t.Symbol, i));
                    if (qty <= 0) continue;
                    Fill(i, t.Symbol, OrderSide.Buy, qty, price, t.Reason);
                    spendable -= qty * price * (1 + PriceRules.FeeRate);
                    var np = pos[t.Symbol];
                    np.Stop = t.StopLoss; np.Target = t.TakeProfit;
                }
                foreach (var t in targets) if (pos.TryGetValue(t.Symbol, out var hp)) { hp.Stop = t.StopLoss ?? hp.Stop; hp.Target = t.TakeProfit ?? hp.Target; }
            }

            // Cắt lỗ / chốt lời cuối phiên
            foreach (var (s, p) in pos.ToList())
            {
                var c = Bar(s, i)?.Close ?? 0;
                if (c <= 0) continue;
                var pnl = p.Avg > 0 ? (double)((c / p.Avg - 1) * 100) : 0;
                string? why = null; var isTp = false;
                if (cfg.StopLossPercent is { } sl && pnl <= -sl) why = $"Cắt lỗ {pnl:0.0}% (ngưỡng -{sl}%)";
                else if (p.Stop is { } stop && c <= stop) why = $"Thủng điểm cắt lỗ {stop:N0}";
                else if (cfg.TakeProfitPercent is { } tp && pnl >= tp) { why = $"Chốt lời {pnl:0.0}% (ngưỡng +{tp}%)"; isTp = true; }
                else if (p.Target is { } tg && c >= tg) { why = $"Chạm mục tiêu {tg:N0}"; isTp = true; }
                if (why is null) continue;
                var qty = Math.Min(p.Available(i), LiqCap(s, i)) / 100 * 100;
                if (qty <= 0) continue;
                Fill(i, s, OrderSide.Sell, qty, c, why);
                if (isTp) tpHits++; else slHits++;
            }

            var bench = benchSyms.Count == 0 ? initial
                : initial * benchSyms.Average(s => Close(s, i) / benchBase[s]);
            curve.Add(new BacktestPointDto(dates[i], Math.Round(Equity(i, false)), Math.Round(bench), Math.Round(cash), pos.Count));
        }

        // Chỉ số
        var final = curve[^1].Equity;
        decimal peak = 0, maxDd = 0;
        foreach (var pt in curve) { peak = Math.Max(peak, pt.Equity); if (peak > 0) maxDd = Math.Max(maxDd, (peak - pt.Equity) / peak * 100); }
        var rets = curve.Zip(curve.Skip(1), (a, b) => a.Equity > 0 ? (double)(b.Equity / a.Equity - 1) : 0).ToList();
        double? sharpe = null;
        if (rets.Count > 10)
        {
            var mean = rets.Average();
            var sd = Math.Sqrt(rets.Average(r => (r - mean) * (r - mean)));
            if (sd > 0) sharpe = Math.Round(mean / sd * Math.Sqrt(252), 2);
        }
        var closed = trades.Where(t => t.Side == "Sell" && t.RealizedPnl is not null).ToList();
        notes.Add("Không có tin tức lịch sử nên điểm tin tức = 0; kết quả chỉ phản ánh phần kỹ thuật/động lượng của chiến lược.");
        notes.Add("Lệnh khớp ở giá mở cửa (quyết định) và giá đóng cửa (cắt lỗ/chốt lời); thực tế có trượt giá.");

        var lastIdx = dates.Count - 1;
        return new BacktestResultDto(dates[start], dates[lastIdx], curve.Count, initial, final,
            Math.Round((final / initial - 1) * 100, 2),
            Math.Round((curve[^1].Benchmark / initial - 1) * 100, 2),
            Math.Round(maxDd, 2), sharpe, trades.Count, closed.Count,
            closed.Count == 0 ? 0 : Math.Round(closed.Count(t => t.RealizedPnl > 0) * 100.0 / closed.Count, 1),
            fees, closed.Count == 0 ? 0 : closed.Max(t => t.RealizedPnlPercent ?? 0), closed.Count == 0 ? 0 : closed.Min(t => t.RealizedPnlPercent ?? 0),
            slHits, tpHits,
            $"Quy tắc (MA/RSI/MACD/động lượng) · {cfg.MaxPositions} mã tối đa · {cfg.MaxWeightPercent}%/mã · tiền mặt ≥ {cfg.MinCashPercent}% · " +
            $"cắt lỗ {(cfg.StopLossPercent is { } a ? a + "%" : "tắt")} · chốt lời {(cfg.TakeProfitPercent is { } b ? b + "%" : "tắt")} · cân lại mỗi {every} phiên",
            notes, curve, trades.OrderByDescending(t => t.Date).ToList(),
            pos.Select(kv => { var c = Close(kv.Key, lastIdx); return new BacktestHoldingDto(kv.Key, kv.Value.Qty, Math.Round(kv.Value.Avg), c,
                kv.Value.Avg > 0 ? Math.Round((c / kv.Value.Avg - 1) * 100, 2) : 0); }).ToList());
    }
}
