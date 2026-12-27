using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Dtos;

namespace StockAI.Api.Services.Ai;

/// <summary>Kế hoạch gần nhất của mỗi danh mục AI (dùng lại trong thời gian cooldown để tiết kiệm hạn mức API).</summary>
public class AiPlanCache
{
    public record Entry(AiPlan Plan, DateTime CreatedAt);
    private readonly ConcurrentDictionary<int, Entry> _plans = new();
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _locks = new();

    public Entry? Get(int portfolioId) => _plans.GetValueOrDefault(portfolioId);
    public void Set(int portfolioId, AiPlan plan) => _plans[portfolioId] = new Entry(plan, DateTime.UtcNow);
    public void Clear(int portfolioId) => _plans.TryRemove(portfolioId, out _);
    public SemaphoreSlim LockFor(int portfolioId) => _locks.GetOrAdd(portfolioId, _ => new SemaphoreSlim(1, 1));
}

/// <summary>
/// Một lượt chơi của AI cho một danh mục: dựng bối cảnh (phiên, quy tắc người dùng đặt, danh mục có T+2,
/// bảng giá, tin tức) → AI trả danh mục mục tiêu → hệ thống cân bằng danh mục theo luật sàn → lưu nhật ký.
/// </summary>
public class AiTraderService(AppDbContext db, MarketState market, TradingService trading,
    AiPlanCache cache, IConfiguration config, NotificationService notifications, ILogger<AiTraderService> log)
{
    public const string RulesEngine = "rules";
    public const string NotePrefix = "ℹ ";
    /// <summary>Lỗi tạm thời của nhà cung cấp (quá tải, rate limit, mạng): vẫn thử lại nhưng không tính vào cầu dao lỗi liên tiếp.</summary>
    public const string TransientPrefix = "⏳ ";
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    /// <summary>Người dùng bấm "Chơi ngay".</summary>
    public async Task<AiRunDto> RunForUserAsync(int userId, AiBot bot, CancellationToken ct)
    {
        var portfolio = await trading.GetPortfolioAsync(userId, PortfolioKind.Ai, ct, bot.Id);
        return await RunPortfolioAsync(portfolio, bot, ct);
    }

    public async Task<AiRunDto> RunPortfolioAsync(Portfolio portfolio, AiBot bot, CancellationToken ct)
    {
        var cfg = AiPlayConfig.Parse(portfolio.AiConfigJson);

        // Cầu dao đang ngắt → không gọi AI (đỡ tốn phí), chỉ ghi lại lượt bị bỏ qua
        if (portfolio.PausedUntil is { } until)
        {
            if (until > DateTime.UtcNow)
            {
                var skipped = new AiRun
                {
                    PortfolioId = portfolio.Id, Engine = bot.Config.Provider, Model = bot.Config.Model,
                    Phase = SessionPhase.At(DateTime.UtcNow).Id,
                    Error = NotePrefix + $"Cầu dao an toàn đang ngắt ({PauseText(until)}): {portfolio.PauseReason}",
                };
                db.AiRuns.Add(skipped);
                portfolio.LastAiRunAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                return ToDto(skipped);
            }
            portfolio.PausedUntil = null;
            portfolio.PauseReason = null;
        }

        var (plan, error, reusedFrom) = await GetPlanAsync(portfolio, bot, cfg, ct);

        var now = DateTime.UtcNow;
        var phase = SessionPhase.At(now);
        var notes = new List<string>();
        if (reusedFrom is { } t)
            notes.Add($"Dùng lại phân tích lúc {PriceRules.ToVn(t):HH:mm:ss} (chưa hết thời gian chờ giữa 2 lần gọi AI).");
        var canTrade = !PriceRules.EnforceSessionHours || PriceRules.IsTradingTime(now);
        if (plan is not null && canTrade && await CheckBreakerAsync(portfolio, cfg, bot, ct) is { } tripped)
        {
            canTrade = false;
            notes.Add($"Cầu dao an toàn vừa ngắt: {tripped}. Không đặt lệnh.");
        }
        else if (plan is not null && !canTrade)
            notes.Add(phase.Id switch
            {
                "premarket" => "Trước phiên: AI lập kế hoạch ngày, lệnh sẽ đặt ở các lượt trong phiên.",
                "postmarket" => "Sau phiên: AI tổng kết ngày và rút kinh nghiệm, không đặt lệnh.",
                _ => $"Ngoài giờ giao dịch ({PriceRules.SessionName(now)}): chỉ phân tích, chưa đặt lệnh.",
            });

        var run = new AiRun
        {
            PortfolioId = portfolio.Id,
            Engine = bot.Config.Provider,
            Model = bot.Config.Model,
            Phase = phase.Id,
            NewsDigest = plan?.NewsDigest ?? "",
            MarketView = plan?.MarketView ?? "",
            Error = error ?? (notes.Count > 0 ? NotePrefix + string.Join(" ", notes) : null),
        };

        var allowed = await AllowedSymbolsAsync(portfolio, cfg, ct);
        var targets = plan is null ? [] : Sanitize(plan.Targets, cfg, allowed);
        run.TargetsJson = JsonSerializer.Serialize(targets, JsonOpts);
        db.AiRuns.Add(run);
        await db.SaveChangesAsync(ct);

        var results = plan is not null && canTrade ? await RebalanceAsync(portfolio, targets, cfg, run.Id, ct) : [];

        // Kế hoạch từng vị thế (luận điểm, cắt lỗ, mục tiêu) + nhật ký (kế hoạch ngày, tổng kết, bài học).
        // Chỉ ghi khi đây là phân tích mới, không ghi lại khi dùng lại phân tích cũ.
        if (plan is not null && reusedFrom is null)
        {
            UpdatePositionPlans(portfolio, targets, now);
            AddJournal(portfolio.Id, run.Id, plan, phase, now);
        }

        run.DecisionsJson = JsonSerializer.Serialize(results, JsonOpts);
        portfolio.LastAiRunAt = now;
        await db.SaveChangesAsync(ct);

        // Lỗi liên tiếp quá ngưỡng → tạm dừng tới phiên sau
        if (error is not null)
        {
            var recent = await db.AiRuns.AsNoTracking()
                .Where(r => r.PortfolioId == portfolio.Id && r.Engine != RulesEngine)
                .OrderByDescending(r => r.CreatedAt).Take(cfg.MaxErrorsInRow).Select(r => r.Error).ToListAsync(ct);
            if (recent.Count >= cfg.MaxErrorsInRow && recent.All(e => e != null && !e.StartsWith(NotePrefix) && !e.StartsWith(TransientPrefix)))
            {
                await PauseAsync(portfolio, bot, NextSessionStart(), $"{cfg.MaxErrorsInRow} lượt AI lỗi liên tiếp (lỗi gần nhất: {error})", ct);
            }
        }
        return ToDto(run);
    }

    // ---------------- Cầu dao an toàn ----------------

    /// <summary>"Dừng hẳn" (chờ người dùng bật lại) lưu dưới dạng một mốc rất xa.</summary>
    public static readonly DateTime PausedIndefinitely = new(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static string PauseText(DateTime until) => until >= PausedIndefinitely
        ? "chờ bạn bật lại"
        : $"tới {PriceRules.ToVn(until):HH:mm dd/MM}";

    private static DateTime NextSessionStart() =>
        PriceRules.FromVn(PriceRules.AddTradingDays(PriceRules.VnToday(), 1), new TimeOnly(8, 0));

    /// <summary>Kiểm tra lỗ trong ngày / sụt giảm từ đỉnh. Ngắt thì tạm dừng AI và trả về lý do.</summary>
    private async Task<string?> CheckBreakerAsync(Portfolio p, AiPlayConfig cfg, AiBot bot, CancellationToken ct)
    {
        if (cfg.MaxDailyLossPercent is null && cfg.MaxDrawdownPercent is null) return null;
        var equity = (await trading.ToDtoAsync(p, ct)).Equity;
        var today = PriceRules.VnToday();
        var dayStartUtc = PriceRules.FromVn(today, TimeOnly.MinValue);

        if (cfg.MaxDailyLossPercent is { } maxDay)
        {
            var start = await db.TradingDays.AsNoTracking().Where(d => d.PortfolioId == p.Id && d.Date < today)
                            .OrderByDescending(d => d.Date).Select(d => (decimal?)d.EndEquity).FirstOrDefaultAsync(ct)
                        ?? await db.Snapshots.AsNoTracking().Where(s => s.PortfolioId == p.Id && s.Time < dayStartUtc)
                            .OrderByDescending(s => s.Time).Select(s => (decimal?)s.Equity).FirstOrDefaultAsync(ct)
                        ?? p.InitialCash;
            var loss = start <= 0 ? 0 : (double)((start - equity) / start * 100);
            if (loss >= maxDay)
            {
                var reason = $"tài sản giảm {loss:0.0}% trong ngày (ngưỡng {maxDay}%)";
                await PauseAsync(p, bot, NextSessionStart(), reason, ct);
                return reason;
            }
        }
        if (cfg.MaxDrawdownPercent is { } maxDd)
        {
            var peakSnap = await db.Snapshots.AsNoTracking().Where(s => s.PortfolioId == p.Id)
                .MaxAsync(s => (decimal?)s.Equity, ct) ?? 0;
            var peak = Math.Max(p.InitialCash, Math.Max(peakSnap, equity));
            var dd = peak <= 0 ? 0 : (double)((peak - equity) / peak * 100);
            if (dd >= maxDd)
            {
                var reason = $"tài sản giảm {dd:0.0}% so với đỉnh {peak:N0} (ngưỡng {maxDd}%)";
                await PauseAsync(p, bot, PausedIndefinitely, reason, ct);
                return reason;
            }
        }
        return null;
    }

    private async Task PauseAsync(Portfolio p, AiBot bot, DateTime until, string reason, CancellationToken ct)
    {
        p.PausedUntil = until;
        p.PauseReason = reason;
        notifications.Add(p.UserId, "breaker", $"⛔ {bot.Config.Name}: cầu dao an toàn ngắt",
            $"AI dừng giao dịch ({PauseText(until)}). Lý do: {reason}. Cắt lỗ/chốt lời tự động vẫn chạy.",
            $"/ai-manager?bot={bot.Id}");
        await db.SaveChangesAsync(ct);
        log.LogWarning("Circuit breaker {Bot} portfolio {Id}: {Reason}", bot.Id, p.Id, reason);
    }

    /// <summary>Ghi luận điểm / giá cắt lỗ / giá mục tiêu AI đặt vào vị thế đang giữ (bỏ qua giá vô lý).</summary>
    private void UpdatePositionPlans(Portfolio p, List<AiTarget> targets, DateTime now)
    {
        foreach (var t in targets)
        {
            var h = p.Holdings.FirstOrDefault(x => x.Symbol == t.Symbol && x.Quantity > 0);
            if (h is null) continue;
            var price = market.PriceOf(t.Symbol);
            if (!string.IsNullOrWhiteSpace(t.Thesis)) h.Thesis = Trim(t.Thesis, 500);
            if (t.StopLoss is { } sl && sl > 0 && sl < price && sl >= price * 0.5m) h.StopPrice = PriceRules.RoundTick(sl);
            if (t.TakeProfit is { } tp && tp > price && tp <= price * 3) h.TargetPrice = PriceRules.RoundTick(tp);
            if (t.HorizonDays is { } d and > 0 and <= 365) h.HorizonDays = d;
            h.PlanUpdatedAt = now;
        }
    }

    private void AddJournal(int portfolioId, long runId, AiPlan plan, SessionPhase phase, DateTime now)
    {
        void Add(string kind, string? symbol, string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            db.AiJournal.Add(new AiJournalEntry
            {
                PortfolioId = portfolioId, AiRunId = runId, CreatedAt = now, Kind = kind,
                Symbol = string.IsNullOrWhiteSpace(symbol) ? null : symbol.Trim().ToUpperInvariant(), Text = Trim(text, 1000),
            });
        }
        if (phase.Id != "postmarket" && phase.Id != "holiday") Add("plan", null, plan.DayPlan);
        if (phase.Id == "postmarket") Add("review", null, plan.MarketView);
        foreach (var l in plan.Lessons.Take(10)) Add("lesson", l.Symbol, l.Lesson);
    }

    private static string Trim(string s, int max) => s.Length <= max ? s.Trim() : s[..max].Trim();

    private async Task<(AiPlan? Plan, string? Error, DateTime? ReusedFrom)> GetPlanAsync(Portfolio p, AiBot bot,
        AiPlayConfig cfg, CancellationToken ct)
    {
        if (bot.Advisor is null) return (null, bot.DisabledReason ?? "AI đang tắt.", null);

        var minGap = TimeSpan.FromSeconds(config.GetValue("Ai:MinSecondsBetweenCalls", 120));
        var gate = cache.LockFor(p.Id);
        await gate.WaitAsync(ct);
        try
        {
            if (cache.Get(p.Id) is { } cached && DateTime.UtcNow - cached.CreatedAt < minGap)
                return (cached.Plan, null, cached.CreatedAt);

            var context = await BuildContextAsync(p, cfg, ct);
            try
            {
                var plan = await bot.Advisor.PlanAsync(context, ct);
                cache.Set(p.Id, plan);
                return (plan, null, null);
            }
            catch (AiProviderException ex)
            {
                log.LogWarning("AI {Bot} (portfolio {Id}) failed: {Message}", bot.Id, p.Id, ex.Message);
                return (null, (ex.Transient ? TransientPrefix : "") + ex.Message, null);
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>Mã hợp lệ, trong phạm vi cho phép, giới hạn tỷ trọng / số mã / tiền mặt tối thiểu theo cấu hình.</summary>
    private List<AiTarget> Sanitize(IEnumerable<AiTarget> raw, AiPlayConfig cfg, HashSet<string> allowed)
    {
        var maxW = cfg.MaxWeightPercent / 100;
        var investable = Math.Min(0.98, 1 - cfg.MinCashPercent / 100);
        var list = raw
            .Select(t => { t.Symbol = (t.Symbol ?? "").Trim().ToUpperInvariant(); return t; })
            .Where(t => market.Get(t.Symbol) is not null && allowed.Contains(t.Symbol) && t.Weight > 0)
            .GroupBy(t => t.Symbol).Select(g => g.First())
            .Select(t => new AiTarget
            {
                Symbol = t.Symbol,
                Weight = Math.Min(t.Weight, maxW),
                Reason = t.Reason,
                Confidence = Math.Clamp(t.Confidence, 0, 1),
                Thesis = t.Thesis,
                StopLoss = t.StopLoss,
                TakeProfit = t.TakeProfit,
                HorizonDays = t.HorizonDays,
            })
            .OrderByDescending(t => t.Confidence * t.Weight)
            .Take(cfg.MaxPositions)
            .ToList();
        var sum = list.Sum(t => t.Weight);
        if (sum > investable) list.ForEach(t => t.Weight *= investable / sum);
        list.ForEach(t => t.Weight = Math.Round(t.Weight, 4));
        return list;
    }

    private async Task<List<AiDecisionDto>> RebalanceAsync(Portfolio p, List<AiTarget> targets, AiPlayConfig cfg,
        long runId, CancellationToken ct)
    {
        var results = new List<AiDecisionDto>();
        var lot = PriceRules.LotSize;
        var bal = await trading.GetBalancesAsync(p.Id, ct);
        var equity = p.Cash + p.Holdings.Sum(h => h.Quantity * market.PriceOf(h.Symbol));
        var minTradeValue = equity * (decimal)config.GetValue("Ai:MinRebalancePercent", 0.01);
        // Sức mua: tiền đã về (không tính tiền bán chờ về T+2), trừ phần tiền mặt tối thiểu phải giữ
        var spendable = p.Cash - bal.PendingCash - equity * (decimal)(cfg.MinCashPercent / 100);
        var byTarget = targets.ToDictionary(t => t.Symbol);

        // Giới hạn số lệnh AI trong ngày (không tính lệnh cắt lỗ/chốt lời tự động)
        var dayStart = PriceRules.FromVn(PriceRules.VnToday(), TimeOnly.MinValue);
        var tradesToday = await (from t in db.Trades
                                 join r in db.AiRuns on t.AiRunId equals r.Id
                                 where t.PortfolioId == p.Id && t.CreatedAt >= dayStart && r.Engine != RulesEngine
                                 select t.Id).CountAsync(ct);
        var budget = cfg.MaxTradesPerDay - tradesToday;

        // Giới hạn thanh khoản: mỗi lệnh ≤ X% khối lượng bình quân 20 phiên (không đẩy giá trong thực tế)
        var symbols = p.Holdings.Select(h => h.Symbol).Concat(targets.Select(t => t.Symbol)).Distinct().ToList();
        var since = PriceRules.VnToday().AddDays(-40);
        var avgVol = (await db.Candles.AsNoTracking().Where(c => symbols.Contains(c.Symbol) && c.Date >= since)
                .Select(c => new { c.Symbol, c.Date, c.Volume }).ToListAsync(ct))
            .GroupBy(c => c.Symbol)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.Date).Take(20).Average(c => (double)c.Volume));
        long LiquidityCap(string sym) => avgVol.TryGetValue(sym, out var v) && v > 0
            ? (long)(v * cfg.MaxVolumePercent / 100 / lot) * lot
            : PriceRules.MaxOrderQuantity;

        long TargetQty(string sym)
        {
            var price = market.PriceOf(sym);
            if (price <= 0 || !byTarget.TryGetValue(sym, out var t)) return 0;
            return (long)((decimal)t.Weight * equity / price / lot) * lot;
        }

        async Task<long> Trade(string sym, OrderSide side, long qty, string reason, double confidence)
        {
            var action = side == OrderSide.Buy ? "BUY" : "SELL";
            if (budget <= 0 && side == OrderSide.Buy)
            {
                results.Add(new AiDecisionDto(sym, action, qty, reason, confidence, false,
                    $"Đã đạt giới hạn {cfg.MaxTradesPerDay} lệnh/ngày (cầu dao an toàn)."));
                return 0;
            }
            var cap = LiquidityCap(sym);
            if (cap <= 0)
            {
                results.Add(new AiDecisionDto(sym, action, qty, reason, confidence, false,
                    $"Thanh khoản quá thấp: {cfg.MaxVolumePercent}% KL bình quân 20 phiên chưa tới 1 lô."));
                return 0;
            }
            var capped = qty > cap;
            if (capped) qty = cap;
            try
            {
                await trading.PlaceMarketOrderAsync(p.Id, sym, side, qty, reason, runId, ct);
                budget--;
                results.Add(new AiDecisionDto(sym, action, qty, reason, confidence, true,
                    capped ? $"Giảm khối lượng theo giới hạn thanh khoản ({cfg.MaxVolumePercent}% KL bình quân 20 phiên = {cap:N0} cp)." : null));
                return qty;
            }
            catch (TradingException ex)
            {
                results.Add(new AiDecisionDto(sym, action, qty, reason, confidence, false, ex.Message));
                return 0;
            }
        }

        // 1) Bán: mã không còn trong mục tiêu hoặc vượt tỷ trọng — chỉ bán được phần CP đã về (T+2)
        foreach (var h in p.Holdings.ToList())
        {
            var diff = h.Quantity - TargetQty(h.Symbol);
            if (diff <= 0) continue;
            var inTargets = byTarget.TryGetValue(h.Symbol, out var t);
            if (inTargets && diff * market.PriceOf(h.Symbol) < minTradeValue) continue; // lệch nhỏ, bỏ qua để đỡ phí
            var reason = inTargets ? $"Giảm tỷ trọng về {t!.Weight:P0}. {t.Reason}" : "Không còn trong danh mục mục tiêu của AI.";
            var available = h.Quantity - bal.PendingQty(h.Symbol);
            var qty = Math.Min(diff, available) / lot * lot;
            if (qty <= 0)
            {
                var next = bal.PendingBuys[h.Symbol].Min(l => l.SettleAt);
                results.Add(new AiDecisionDto(h.Symbol, "SELL", diff, reason, t?.Confidence ?? 0.5, false,
                    $"Cổ phiếu chưa về tài khoản (T+2, về {PriceRules.ToVn(next):HH:mm dd/MM}) — sẽ bán ở lượt sau."));
                continue;
            }
            await Trade(h.Symbol, OrderSide.Sell, qty, reason, t?.Confidence ?? 0.5);
        }

        // 2) Mua: mã mục tiêu đang thiếu tỷ trọng, trong giới hạn sức mua (tiền bán vừa rồi chưa về nên không dùng được)
        foreach (var t in targets.OrderByDescending(t => t.Confidence))
        {
            var price = market.PriceOf(t.Symbol);
            if (price <= 0) continue;
            var current = p.Holdings.FirstOrDefault(h => h.Symbol == t.Symbol)?.Quantity ?? 0;
            var diff = TargetQty(t.Symbol) - current;
            if (diff <= 0 || diff * price < minTradeValue) continue;
            var affordable = spendable <= 0 ? 0 : (long)(spendable / (price * (1 + PriceRules.FeeRate)) / lot) * lot;
            var qty = Math.Min(Math.Min(diff, affordable), PriceRules.MaxOrderQuantity);
            if (qty <= 0)
            {
                results.Add(new AiDecisionDto(t.Symbol, "BUY", diff, t.Reason, t.Confidence, false,
                    bal.PendingCash > 0 ? "Hết sức mua (tiền bán đang chờ về T+2)." : "Hết sức mua (đã chạm mức tiền mặt tối thiểu)."));
                continue;
            }
            var filled = await Trade(t.Symbol, OrderSide.Buy, qty, t.Reason, t.Confidence);
            spendable -= filled * price * (1 + PriceRules.FeeRate);
        }

        return results;
    }

    /// <summary>
    /// Cắt lỗ / chốt lời tự động theo cấu hình (không gọi AI). Chỉ bán phần cổ phiếu đã về.
    /// Trả về số danh mục có lệnh.
    /// </summary>
    public async Task<int> RunRiskStopsAsync(IReadOnlyCollection<string> botIds, CancellationToken ct)
    {
        var portfolios = await db.Portfolios.Include(p => p.Holdings)
            .Where(p => p.Kind == PortfolioKind.Ai && p.AutoTrade && botIds.Contains(p.AiBot) && p.Holdings.Any())
            .ToListAsync(ct);
        var touched = 0;
        foreach (var p in portfolios)
        {
            var cfg = AiPlayConfig.Parse(p.AiConfigJson);
            var hasPlans = p.Holdings.Any(h => h.StopPrice is not null || h.TargetPrice is not null);
            if (cfg.StopLossPercent is null && cfg.TakeProfitPercent is null && !hasPlans) continue;
            var bal = await trading.GetBalancesAsync(p.Id, ct);
            var orders = new List<(string Sym, long Qty, string Reason)>();
            foreach (var h in p.Holdings)
            {
                var price = market.PriceOf(h.Symbol);
                var available = h.Quantity - bal.PendingQty(h.Symbol);
                if (price <= 0 || h.AvgPrice <= 0 || available <= 0) continue;
                // Lãi/lỗ ròng nếu bán bây giờ (đã tính phí mua trong giá vốn, cộng phí + thuế bán)
                var pnl = (double)((price * (1 - PriceRules.FeeRate - PriceRules.SellTaxRate) - h.AvgPrice) / h.AvgPrice * 100);
                // 1) Điểm cắt lỗ / mục tiêu riêng do AI đặt cho vị thế
                if (h.StopPrice is { } stop && price <= stop)
                    orders.Add((h.Symbol, available, $"Chạm điểm cắt lỗ AI đặt ({stop:N0}), giá {price:N0}, {pnl:+0.0;-0.0}%."));
                else if (h.TargetPrice is { } target && price >= target)
                    orders.Add((h.Symbol, available, $"Chạm giá mục tiêu AI đặt ({target:N0}), giá {price:N0}, {pnl:+0.0;-0.0}%."));
                // 2) Ngưỡng chung trong cấu hình của người dùng
                else if (cfg.StopLossPercent is { } sl && pnl <= -sl)
                    orders.Add((h.Symbol, available, $"Tự động cắt lỗ: {pnl:0.0}% (ngưỡng -{sl}%)."));
                else if (cfg.TakeProfitPercent is { } tp && pnl >= tp)
                    orders.Add((h.Symbol, available, $"Tự động chốt lời: +{pnl:0.0}% (ngưỡng +{tp}%)."));
            }
            if (orders.Count == 0) continue;

            var run = new AiRun
            {
                PortfolioId = p.Id, Engine = RulesEngine, Model = "", Phase = SessionPhase.At(DateTime.UtcNow).Id,
                MarketView = "Cắt lỗ / chốt lời tự động theo kế hoạch vị thế và cấu hình.",
            };
            db.AiRuns.Add(run);
            await db.SaveChangesAsync(ct);
            var results = new List<AiDecisionDto>();
            foreach (var (sym, qty, reason) in orders)
            {
                try
                {
                    await trading.PlaceMarketOrderAsync(p.Id, sym, OrderSide.Sell, qty, reason, run.Id, ct);
                    results.Add(new AiDecisionDto(sym, "SELL", qty, reason, 1, true, null));
                }
                catch (TradingException ex)
                {
                    results.Add(new AiDecisionDto(sym, "SELL", qty, reason, 1, false, ex.Message));
                }
            }
            run.DecisionsJson = JsonSerializer.Serialize(results, JsonOpts);
            await db.SaveChangesAsync(ct);
            cache.Clear(p.Id); // danh mục đã đổi, lượt sau phân tích lại
            touched++;
        }
        return touched;
    }

    /// <summary>Phạm vi mã AI được nắm giữ. Mã đang giữ ngoài phạm vi sẽ bị bán dần (phần đã về).</summary>
    private async Task<HashSet<string>> AllowedSymbolsAsync(Portfolio p, AiPlayConfig cfg, CancellationToken ct)
    {
        IEnumerable<string> universe = cfg.Universe switch
        {
            "watchlist" => await db.Watchlist.Where(w => w.UserId == p.UserId).Select(w => w.Symbol).ToListAsync(ct),
            "custom" => cfg.Symbols,
            _ => [],
        };
        var set = universe.Where(s => market.Get(s) is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (set.Count == 0) set = market.All().Select(s => s.Symbol).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return set;
    }


    /// <summary>Dữ liệu AI đang thấy (danh mục, trí nhớ, bảng giá, tin) — dùng cho trò chuyện.</summary>
    public Task<AiContext> BuildContextForChatAsync(Portfolio p, CancellationToken ct) =>
        BuildContextAsync(p, AiPlayConfig.Parse(p.AiConfigJson), ct);

    private async Task<AiContext> BuildContextAsync(Portfolio p, AiPlayConfig cfg, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var today = PriceRules.VnToday();
        var isTradingDay = PriceRules.IsTradingDay(today);
        var since = now.AddHours(-config.GetValue("Ai:NewsLookbackHours", 24));
        var allowed = await AllowedSymbolsAsync(p, cfg, ct);
        var news = await db.News.AsNoTracking().Where(n => n.PublishedAt >= since)
            .OrderByDescending(n => n.PublishedAt).Take(config.GetValue("Ai:MaxNews", 40)).ToListAsync(ct);

        // ~80 phiên gần nhất (đủ cho MA50, MACD 26/9), không gồm phiên hôm nay (ghép giá realtime vào sau)
        var fromDate = today.AddDays(-120);
        var candles = (await db.Candles.AsNoTracking().Where(c => c.Date >= fromDate && c.Date < today).ToListAsync(ct))
            .GroupBy(c => c.Symbol)
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Date).ToList());
        var macro = news.Where(n => n.Symbol is null).Select(n => n.Sentiment).DefaultIfEmpty(0).Average();

        var held = p.Holdings.Select(h => h.Symbol).ToHashSet();
        var stocks = market.All().Where(s => allowed.Contains(s.Symbol) || held.Contains(s.Symbol)).Select(s =>
        {
            var hist = candles.GetValueOrDefault(s.Symbol) ?? [];
            var closes = hist.Select(c => (double)c.Close).ToList();
            var volumes = hist.Select(c => c.Volume).ToList();
            long lastVolume = 0;
            if (isTradingDay && s.Price > 0)
            {
                closes.Add((double)s.Price);   // phiên hôm nay = giá hiện tại
                lastVolume = s.Volume;
            }
            else if (volumes.Count > 0)
            {
                lastVolume = volumes[^1];       // ngày nghỉ: phiên gần nhất là phiên cuối
                volumes.RemoveAt(volumes.Count - 1);
            }
            var tech = Indicators.Compute(closes, volumes, lastVolume);

            var price = (double)s.Price;
            decimal Ret(int n) => closes.Count > n && closes[^(n + 1)] > 0 ? (decimal)Math.Round((price - closes[^(n + 1)]) / closes[^(n + 1)] * 100, 2) : 0;
            var own = news.Where(n => n.Symbol == s.Symbol).ToList();
            return new AiStockContext(s.Symbol, s.Name, s.Industry, s.Price, s.RefPrice,
                PriceRules.Ceiling(s.RefPrice), PriceRules.Floor(s.RefPrice),
                s.RefPrice == 0 ? 0 : Math.Round((s.Price - s.RefPrice) / s.RefPrice * 100, 2), s.Volume,
                Ret(5), Ret(20),
                Math.Round(own.Select(n => n.Sentiment).DefaultIfEmpty(0).Average() * 0.8 + macro * 0.2, 2), own.Count, tech);
        }).ToList();

        // Danh mục hiện tại: đã về / chờ về T+2, kèm kế hoạch vị thế AI đã đặt
        var dto = await trading.ToDtoAsync(p, ct);
        var holdings = dto.Holdings.Select(h => new AiHoldingContext(h.Symbol, h.Quantity, h.Available, h.Pending,
            h.PendingLots.Count > 0 ? PriceRules.ToVn(h.PendingLots.Min(l => l.SettleAt)).ToString("HH:mm dd/MM") : null,
            h.AvgPrice, h.MarketPrice, h.UnrealizedPnlPercent,
            dto.Equity == 0 ? 0 : Math.Round((double)(h.MarketValue / dto.Equity * 100), 1),
            h.OpenedAt is { } o ? Math.Max(0, today.DayNumber - PriceRules.VnDate(o).DayNumber) : null,
            h.Thesis, h.StopPrice, h.TargetPrice, h.HorizonDays)).ToList();

        // Trí nhớ: lượt trước, kế hoạch hôm nay, vị thế vừa đóng, bài học
        var last = await db.AiRuns.AsNoTracking()
            .Where(r => r.PortfolioId == p.Id && r.Engine != RulesEngine && r.MarketView != "")
            .OrderByDescending(r => r.CreatedAt).Select(r => new { r.TargetsJson, r.MarketView, r.CreatedAt, r.Phase })
            .FirstOrDefaultAsync(ct);
        var previous = last is null ? [] : JsonSerializer.Deserialize<List<AiTarget>>(last.TargetsJson, JsonOpts) ?? [];

        var dayStart = PriceRules.FromVn(today, TimeOnly.MinValue);
        var todayPlan = await db.AiJournal.AsNoTracking()
            .Where(j => j.PortfolioId == p.Id && j.Kind == "plan" && j.CreatedAt >= dayStart)
            .OrderByDescending(j => j.CreatedAt).Select(j => j.Text).FirstOrDefaultAsync(ct);
        var lessons = await db.AiJournal.AsNoTracking()
            .Where(j => j.PortfolioId == p.Id && j.Kind == "lesson")
            .OrderByDescending(j => j.CreatedAt).Take(10)
            .Select(j => (j.Symbol == null ? "" : "[" + j.Symbol + "] ") + j.Text).ToListAsync(ct);

        var closedSince = last?.CreatedAt ?? now.AddDays(-3);
        var sells = await db.Trades.AsNoTracking()
            .Where(t => t.PortfolioId == p.Id && t.Side == OrderSide.Sell && t.CreatedAt > closedSince)
            .OrderByDescending(t => t.CreatedAt).Take(10).ToListAsync(ct);
        var closed = new List<AiClosedContext>();
        foreach (var t in sells)
        {
            var buyNote = await db.Trades.AsNoTracking()
                .Where(b => b.PortfolioId == p.Id && b.Symbol == t.Symbol && b.Side == OrderSide.Buy && b.CreatedAt < t.CreatedAt)
                .OrderByDescending(b => b.CreatedAt).Select(b => b.Note).FirstOrDefaultAsync(ct);
            var pnl = t.RealizedPnl ?? 0;
            var cost = t.Price * t.Quantity - t.Fee - pnl;
            closed.Add(new AiClosedContext(t.Symbol, t.Quantity, t.Price, pnl,
                cost > 0 ? Math.Round(pnl / cost * 100, 2) : null, buyNote, t.Note, PriceRules.ToVn(t.CreatedAt)));
        }

        var phase = SessionPhase.At(now);
        return new AiContext(
            new AiSessionContext(PriceRules.ToVn(now), PriceRules.SessionName(now), PriceRules.IsTradingTime(now),
                !PriceRules.EnforceSessionHours || PriceRules.IsTradingTime(now),
                phase.Id, phase.Instruction, PriceRules.SettlementDays, PriceRules.SettlementTime.ToString("HH:mm")),
            new AiRulesContext(cfg.Style, AiPlayConfig.StyleText(cfg.Style), cfg.MaxWeightPercent / 100, cfg.MaxPositions,
                cfg.MinCashPercent, cfg.StopLossPercent, cfg.TakeProfitPercent, cfg.Instructions,
                allowed.Count >= market.All().Count() ? null : allowed.Order().ToList()),
            new AiPortfolioContext(dto.Equity, dto.ReturnPercent, dto.Cash, dto.BuyingPower, dto.PendingCash, holdings),
            new AiMemoryContext(
                todayPlan,
                last is null ? null : $"[{PriceRules.ToVn(last.CreatedAt):HH:mm dd/MM} · {SessionPhase.NameOf(last.Phase)}] {last.MarketView}",
                previous.Select(t => new AiTargetContext(t.Symbol, t.Weight)).ToList(),
                closed,
                lessons),
            stocks,
            news.Select(n => new AiNewsContext(n.Symbol, n.Title, n.Source, n.Sentiment, n.PublishedAt)).ToList());
    }

    public static AiRunDto ToDto(AiRun r) => new(r.Id, r.CreatedAt, r.Engine, r.Model, r.Phase, r.NewsDigest, r.MarketView,
        JsonSerializer.Deserialize<List<AiTargetDto>>(r.TargetsJson, JsonOpts) ?? [],
        JsonSerializer.Deserialize<List<AiDecisionDto>>(r.DecisionsJson, JsonOpts) ?? [], r.Error);
}
