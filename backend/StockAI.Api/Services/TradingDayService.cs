using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Controllers;
using StockAI.Api.Data;
using StockAI.Api.Dtos;
using StockAI.Api.Services.Ai;

namespace StockAI.Api.Services;

/// <summary>
/// Sổ phiên giao dịch theo ngày cho mọi danh mục (AI + người chơi):
/// - Chốt sổ sau 15:05 mỗi ngày giao dịch: tài sản đầu/cuối ngày, lãi/lỗ, so với rổ BQ-35, lệnh, phí,
///   lãi đã chốt, số lượt AI, kế hoạch & tổng kết của AI, danh mục cuối ngày.
/// - Dựng lại các ngày đã qua còn thiếu từ snapshot tài sản (không có danh mục cuối ngày, Final = false).
/// </summary>
public class TradingDayService(AppDbContext db, MarketState market, TradingService trading,
    NotificationService notifications, ILogger<TradingDayService> log)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static (DateTime From, DateTime To) Bounds(DateOnly d) =>
        (PriceRules.FromVn(d, TimeOnly.MinValue), PriceRules.FromVn(d.AddDays(1), TimeOnly.MinValue));

    /// <summary>Chốt sổ hôm nay cho mọi danh mục, với danh mục và giá đóng cửa hiện tại.</summary>
    public async Task<int> CloseTodayAsync(CancellationToken ct)
    {
        var today = PriceRules.VnToday();
        var ids = await db.Portfolios.Where(p => p.Kind != PortfolioKind.Demo).Select(p => p.Id).ToListAsync(ct);
        var indexPct = market.All().Where(s => s.RefPrice > 0)
            .Select(s => (s.Price - s.RefPrice) / s.RefPrice * 100).DefaultIfEmpty(0).Average();
        var summary = new Dictionary<int, List<string>>(); // userId → dòng tóm tắt từng danh mục
        foreach (var id in ids)
        {
            db.ChangeTracker.Clear();
            var p = await db.Portfolios.Include(x => x.Holdings).FirstAsync(x => x.Id == id, ct);
            var dto = await trading.ToDtoAsync(p, ct);
            var day = await BuildAsync(p, today, dto.Equity, Math.Round(indexPct, 2), ct);
            var who = p.Kind == PortfolioKind.Human ? "Bạn" : (p.AiBot.Length > 0 ? char.ToUpper(p.AiBot[0]) + p.AiBot[1..] : "AI");
            if (p.Kind == PortfolioKind.Human || p.AutoTrade || day.Buys + day.Sells > 0)
                (summary.TryGetValue(p.UserId, out var l) ? l : summary[p.UserId] = []).Add(
                    $"{who}: {day.DayChangePercent:+0.00;-0.00;0.00}% ngày, {day.ReturnPercent:+0.00;-0.00;0.00}% luỹ kế, {day.Buys} mua/{day.Sells} bán");
            day.Cash = dto.Cash;
            day.BuyingPower = dto.BuyingPower;
            day.PendingCash = dto.PendingCash;
            day.HoldingsValue = dto.Holdings.Sum(h => h.MarketValue);
            day.HoldingsJson = JsonSerializer.Serialize(dto.Holdings.Select(h => new DayHoldingDto(h.Symbol, h.Quantity,
                h.AvgPrice, h.MarketPrice, h.MarketValue, h.UnrealizedPnlPercent, h.StopPrice, h.TargetPrice, h.Thesis)), JsonOpts);
            day.Final = true;
            await UpsertAsync(day, ct);
        }

        // Báo cáo cuối ngày vào chuông thông báo của từng người dùng
        db.ChangeTracker.Clear();
        foreach (var (userId, lines) in summary)
            notifications.Add(userId, "system", $"📒 Chốt sổ phiên {today:dd/MM}: rổ BQ-35 {indexPct:+0.00;-0.00;0.00}%",
                string.Join(" · ", lines), "/history");
        await db.SaveChangesAsync(ct);
        log.LogInformation("Closed trading day {Date} for {Count} portfolios", today, ids.Count);
        return ids.Count;
    }

    /// <summary>Dựng lại các ngày giao dịch đã qua chưa có trong sổ, từ snapshot tài sản (tối đa 60 ngày gần nhất).</summary>
    public async Task<int> BackfillAsync(CancellationToken ct)
    {
        var today = PriceRules.VnToday();
        var from = today.AddDays(-60);
        var created = 0;
        foreach (var id in await db.Portfolios.Where(p => p.Kind != PortfolioKind.Demo).Select(p => p.Id).ToListAsync(ct))
        {
            db.ChangeTracker.Clear();
            var p = await db.Portfolios.AsNoTracking().FirstAsync(x => x.Id == id, ct);
            var have = (await db.TradingDays.Where(d => d.PortfolioId == id).Select(d => d.Date).ToListAsync(ct)).ToHashSet();
            var (fromUtc, _) = Bounds(from);
            var snaps = await db.Snapshots.AsNoTracking().Where(s => s.PortfolioId == id && s.Time >= fromUtc)
                .OrderBy(s => s.Time).Select(s => new { s.Time, s.Equity }).ToListAsync(ct);
            var lastByDay = snaps.GroupBy(s => PriceRules.VnDate(s.Time)).ToDictionary(g => g.Key, g => g.Last().Equity);
            foreach (var d in lastByDay.Keys.Where(d => d < today && PriceRules.IsTradingDay(d) && !have.Contains(d)).Order())
            {
                var day = await BuildAsync(p, d, lastByDay[d], await IndexChangeAsync(d, ct), ct);
                day.Final = false;
                await UpsertAsync(day, ct);
                created++;
            }
        }
        if (created > 0) log.LogInformation("Backfilled {Count} trading days from snapshots", created);
        return created;
    }

    /// <summary>Phần chung: lệnh, lượt AI, nhật ký trong ngày; tài sản đầu ngày = cuối ngày giao dịch trước.</summary>
    private async Task<TradingDay> BuildAsync(Portfolio p, DateOnly date, decimal endEquity, decimal? indexPct, CancellationToken ct)
    {
        var (from, to) = Bounds(date);
        var trades = await db.Trades.AsNoTracking()
            .Where(t => t.PortfolioId == p.Id && t.CreatedAt >= from && t.CreatedAt < to).ToListAsync(ct);
        var runs = await db.AiRuns.AsNoTracking()
            .Where(r => r.PortfolioId == p.Id && r.CreatedAt >= from && r.CreatedAt < to)
            .Select(r => new { r.Engine, r.Error }).ToListAsync(ct);
        var journal = await db.AiJournal.AsNoTracking()
            .Where(j => j.PortfolioId == p.Id && j.CreatedAt >= from && j.CreatedAt < to && (j.Kind == "plan" || j.Kind == "review"))
            .OrderBy(j => j.CreatedAt).ToListAsync(ct);

        var prev = await db.TradingDays.AsNoTracking().Where(d => d.PortfolioId == p.Id && d.Date < date)
            .OrderByDescending(d => d.Date).Select(d => (decimal?)d.EndEquity).FirstOrDefaultAsync(ct);
        prev ??= await db.Snapshots.AsNoTracking().Where(s => s.PortfolioId == p.Id && s.Time < from)
            .OrderByDescending(s => s.Time).Select(s => (decimal?)s.Equity).FirstOrDefaultAsync(ct);
        var start = prev ?? p.InitialCash;

        return new TradingDay
        {
            PortfolioId = p.Id,
            Date = date,
            StartEquity = start,
            EndEquity = endEquity,
            DayPnl = endEquity - start,
            DayChangePercent = start == 0 ? 0 : Math.Round((endEquity - start) / start * 100, 2),
            ReturnPercent = p.InitialCash == 0 ? 0 : Math.Round((endEquity - p.InitialCash) / p.InitialCash * 100, 2),
            IndexChangePercent = indexPct,
            Cash = 0, BuyingPower = 0, PendingCash = 0,
            HoldingsValue = 0,
            Buys = trades.Count(t => t.Side == OrderSide.Buy),
            Sells = trades.Count(t => t.Side == OrderSide.Sell),
            BuyValue = trades.Where(t => t.Side == OrderSide.Buy).Sum(t => t.Price * t.Quantity),
            SellValue = trades.Where(t => t.Side == OrderSide.Sell).Sum(t => t.Price * t.Quantity),
            Fees = trades.Sum(t => t.Fee),
            RealizedPnl = trades.Sum(t => t.RealizedPnl ?? 0),
            AiRuns = runs.Count(r => r.Engine != AiTraderService.RulesEngine),
            AiErrors = runs.Count(r => r.Error != null && !r.Error.StartsWith(AiTraderService.NotePrefix)),
            DayPlan = journal.LastOrDefault(j => j.Kind == "plan")?.Text,
            Review = journal.LastOrDefault(j => j.Kind == "review")?.Text,
            UpdatedAt = DateTime.UtcNow,
        };
    }

    private async Task UpsertAsync(TradingDay day, CancellationToken ct)
    {
        var existing = await db.TradingDays.FirstOrDefaultAsync(d => d.PortfolioId == day.PortfolioId && d.Date == day.Date, ct);
        if (existing is null)
        {
            db.TradingDays.Add(day);
        }
        else
        {
            day.Id = existing.Id;
            day.CreatedAt = existing.CreatedAt;
            db.Entry(existing).CurrentValues.SetValues(day);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>% thay đổi bình quân rổ trong ngày từ nến (đóng cửa ngày đó so với phiên trước).</summary>
    private async Task<decimal?> IndexChangeAsync(DateOnly date, CancellationToken ct)
    {
        var candles = await db.Candles.AsNoTracking().Where(c => c.Date <= date && c.Date >= date.AddDays(-10))
            .Select(c => new { c.Symbol, c.Date, c.Close }).ToListAsync(ct);
        var changes = candles.GroupBy(c => c.Symbol).Select(g =>
        {
            var l = g.OrderByDescending(c => c.Date).ToList();
            return l.Count >= 2 && l[0].Date == date && l[1].Close > 0 ? (l[0].Close - l[1].Close) / l[1].Close * 100 : (decimal?)null;
        }).Where(x => x is not null).Select(x => x!.Value).ToList();
        return changes.Count == 0 ? null : Math.Round(changes.Average(), 2);
    }

    // ---------- Đọc sổ ----------

    public async Task<List<TradingDayDto>> ListAsync(Portfolio p, int take, CancellationToken ct)
    {
        var days = await db.TradingDays.AsNoTracking().Where(d => d.PortfolioId == p.Id)
            .OrderByDescending(d => d.Date).Take(take).ToListAsync(ct);
        var list = days.Select(d => ToDto(d, false)).ToList();
        var today = PriceRules.VnToday();
        if (PriceRules.IsTradingDay(today) && days.All(d => d.Date != today))
            list.Insert(0, ToDto(await LiveTodayAsync(p, ct), true));
        return list;
    }

    public async Task<TradingDayDetailDto?> DetailAsync(Portfolio p, DateOnly date, CancellationToken ct)
    {
        var stored = await db.TradingDays.AsNoTracking().FirstOrDefaultAsync(d => d.PortfolioId == p.Id && d.Date == date, ct);
        var live = false;
        if (stored is null)
        {
            if (date != PriceRules.VnToday()) return null;
            stored = await LiveTodayAsync(p, ct);
            live = true;
        }

        var (from, to) = Bounds(date);
        var trades = await db.Trades.AsNoTracking().Where(t => t.PortfolioId == p.Id && t.CreatedAt >= from && t.CreatedAt < to)
            .OrderBy(t => t.CreatedAt).ToListAsync(ct);
        var runs = await db.AiRuns.AsNoTracking().Where(r => r.PortfolioId == p.Id && r.CreatedAt >= from && r.CreatedAt < to)
            .OrderBy(r => r.CreatedAt).ToListAsync(ct);
        var journal = await db.AiJournal.AsNoTracking().Where(j => j.PortfolioId == p.Id && j.CreatedAt >= from && j.CreatedAt < to)
            .OrderBy(j => j.CreatedAt)
            .Select(j => new AiJournalDto(j.Id, j.CreatedAt, j.Kind, j.Symbol, j.Text, j.AiRunId)).ToListAsync(ct);

        return new TradingDayDetailDto(ToDto(stored, live),
            JsonSerializer.Deserialize<List<DayHoldingDto>>(stored.HoldingsJson, JsonOpts) ?? [],
            trades.Select(TradingController.ToDto).ToList(),
            runs.Select(AiTraderService.ToDto).ToList(),
            journal);
    }

    /// <summary>Hôm nay chưa chốt sổ: tính tạm theo danh mục hiện tại (không lưu).</summary>
    private async Task<TradingDay> LiveTodayAsync(Portfolio p, CancellationToken ct)
    {
        var dto = await trading.ToDtoAsync(p, ct);
        var indexPct = market.All().Where(s => s.RefPrice > 0)
            .Select(s => (s.Price - s.RefPrice) / s.RefPrice * 100).DefaultIfEmpty(0).Average();
        var day = await BuildAsync(p, PriceRules.VnToday(), dto.Equity, Math.Round(indexPct, 2), ct);
        day.Cash = dto.Cash;
        day.BuyingPower = dto.BuyingPower;
        day.PendingCash = dto.PendingCash;
        day.HoldingsValue = dto.Holdings.Sum(h => h.MarketValue);
        day.HoldingsJson = JsonSerializer.Serialize(dto.Holdings.Select(h => new DayHoldingDto(h.Symbol, h.Quantity,
            h.AvgPrice, h.MarketPrice, h.MarketValue, h.UnrealizedPnlPercent, h.StopPrice, h.TargetPrice, h.Thesis)), JsonOpts);
        return day;
    }

    private static TradingDayDto ToDto(TradingDay d, bool live) => new(d.Date, d.Final, live, d.StartEquity, d.EndEquity,
        d.DayPnl, d.DayChangePercent, d.ReturnPercent, d.IndexChangePercent, d.Cash, d.BuyingPower, d.PendingCash,
        d.HoldingsValue, d.Buys, d.Sells, d.BuyValue, d.SellValue, d.Fees, d.RealizedPnl, d.AiRuns, d.AiErrors,
        d.DayPlan, d.Review);
}

/// <summary>Chốt sổ phiên lúc Trading:DayCloseTime (mặc định 15:05) các ngày giao dịch; lúc khởi động dựng lại các ngày còn thiếu.</summary>
public class TradingDayWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<TradingDayWorker> log) : BackgroundService
{
    private readonly TimeOnly CloseTime = TimeOnly.TryParse(config["Trading:DayCloseTime"], out var t) ? t : new(15, 5);
    private DateOnly _closed;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), ct); // chờ bảng giá nạp xong
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<TradingDayService>().BackfillAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogError(ex, "Trading day backfill failed"); }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            Heartbeat.Beat("daybook");
            var today = PriceRules.VnToday();
            var now = TimeOnly.FromDateTime(PriceRules.ToVn(DateTime.UtcNow));
            if (_closed == today || !PriceRules.IsTradingDay(today) || now < CloseTime) continue;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                // Đã chốt (vd trước khi khởi động lại) thì thôi
                var portfolios = await db.Portfolios.CountAsync(ct);
                var closeUtc = PriceRules.FromVn(today, CloseTime);
                var finals = await db.TradingDays.CountAsync(d => d.Date == today && d.Final && d.UpdatedAt >= closeUtc, ct);
                if (finals < portfolios)
                    await scope.ServiceProvider.GetRequiredService<TradingDayService>().CloseTodayAsync(ct);
                _closed = today;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogError(ex, "Closing trading day failed"); }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
