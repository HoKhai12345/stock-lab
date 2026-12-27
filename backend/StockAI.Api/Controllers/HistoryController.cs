using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Dtos;
using StockAI.Api.Services;
using StockAI.Api.Services.Ai;

namespace StockAI.Api.Controllers;

/// <summary>
/// Lịch sử của từng người chơi. {who} = "human" (danh mục của bạn) hoặc id AI (gemini, chatgpt, heuristic...).
/// - Sổ phiên theo ngày
/// - Lịch sử lệnh (lọc, phân trang, thống kê)
/// - Nhật ký hoạt động (lượt phân tích, lệnh, cắt lỗ tự động, kế hoạch, tổng kết, bài học, lỗi)
/// </summary>
[ApiController]
[Route("api/history")]
[Authorize]
public class HistoryController(AppDbContext db, TradingService trading, TradingDayService days, AiBotRegistry bots) : ControllerBase
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    [HttpGet("{who}/days")]
    public async Task<ActionResult<List<TradingDayDto>>> Days(string who, [FromQuery] int take = 60, CancellationToken ct = default)
    {
        var p = await PortfolioOf(who, ct);
        return p is null ? NotFound(new { message = $"Không có người chơi '{who}'." }) : await days.ListAsync(p, Math.Clamp(take, 1, 400), ct);
    }

    [HttpGet("{who}/days/{date}")]
    public async Task<ActionResult<TradingDayDetailDto>> Day(string who, DateOnly date, CancellationToken ct)
    {
        var p = await PortfolioOf(who, ct);
        if (p is null) return NotFound(new { message = $"Không có người chơi '{who}'." });
        var d = await days.DetailAsync(p, date, ct);
        return d is null ? NotFound(new { message = $"Chưa có sổ phiên ngày {date:dd/MM/yyyy}." }) : d;
    }

    /// <summary>Lịch sử lệnh. side = buy|sell; source = ai|stop|manual; from/to = ngày (giờ VN).</summary>
    [HttpGet("{who}/trades")]
    public async Task<ActionResult<TradePageDto>> Trades(string who, [FromQuery] string? symbol, [FromQuery] string? side,
        [FromQuery] string? source, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        var p = await PortfolioOf(who, ct);
        if (p is null) return NotFound(new { message = $"Không có người chơi '{who}'." });
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 10, 200);

        var q = from t in db.Trades.AsNoTracking().Where(t => t.PortfolioId == p.Id)
                join r in db.AiRuns.AsNoTracking() on t.AiRunId equals r.Id into rs
                from r in rs.DefaultIfEmpty()
                select new { t, Engine = r == null ? null : r.Engine, Phase = r == null ? null : r.Phase };

        if (!string.IsNullOrWhiteSpace(symbol)) { var s = symbol.Trim().ToUpperInvariant(); q = q.Where(x => x.t.Symbol == s); }
        if (Enum.TryParse<OrderSide>(side, true, out var sd)) q = q.Where(x => x.t.Side == sd);
        q = source?.ToLowerInvariant() switch
        {
            "manual" => q.Where(x => x.t.AiRunId == null),
            "stop" => q.Where(x => x.Engine == AiTraderService.RulesEngine),
            "ai" => q.Where(x => x.t.AiRunId != null && x.Engine != AiTraderService.RulesEngine),
            _ => q,
        };
        if (from is { } f) { var u = PriceRules.FromVn(f, TimeOnly.MinValue); q = q.Where(x => x.t.CreatedAt >= u); }
        if (to is { } tt) { var u = PriceRules.FromVn(tt.AddDays(1), TimeOnly.MinValue); q = q.Where(x => x.t.CreatedAt < u); }

        var stats = await q.Select(x => new { x.t.Side, Value = x.t.Price * x.t.Quantity, x.t.Fee, x.t.RealizedPnl }).ToListAsync(ct);
        var closed = stats.Where(x => x.RealizedPnl != null).ToList();
        var wins = closed.Count(x => x.RealizedPnl > 0);
        var summary = new TradeSummaryDto(
            stats.Count(x => x.Side == OrderSide.Buy), stats.Count(x => x.Side == OrderSide.Sell),
            stats.Where(x => x.Side == OrderSide.Buy).Sum(x => x.Value), stats.Where(x => x.Side == OrderSide.Sell).Sum(x => x.Value),
            stats.Sum(x => x.Fee), closed.Sum(x => x.RealizedPnl ?? 0), closed.Count, wins,
            closed.Count == 0 ? 0 : Math.Round(wins * 100m / closed.Count, 1));

        var rows = await q.OrderByDescending(x => x.t.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var items = rows.Select(x => new TradeRowDto(TradingController.ToDto(x.t),
            x.t.AiRunId == null ? "manual" : x.Engine == AiTraderService.RulesEngine ? "stop" : "ai", x.Phase)).ToList();
        var symbols = await db.Trades.AsNoTracking().Where(t => t.PortfolioId == p.Id)
            .Select(t => t.Symbol).Distinct().OrderBy(s => s).ToListAsync(ct);

        return new TradePageDto(stats.Count, page, pageSize, items, summary, symbols);
    }

    /// <summary>
    /// Nhật ký hoạt động (mới nhất trước). types = danh sách cách nhau dấu phẩy trong
    /// analysis, trade, stop, plan, review, lesson, error. Mặc định 7 ngày gần nhất, tối đa 92 ngày.
    /// </summary>
    [HttpGet("{who}/activity")]
    public async Task<ActionResult<ActivityPageDto>> Activity(string who, [FromQuery] string? types,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? symbol,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        var p = await PortfolioOf(who, ct);
        if (p is null) return NotFound(new { message = $"Không có người chơi '{who}'." });
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 10, 200);

        var toDate = to ?? PriceRules.VnToday();
        var fromDate = from ?? toDate.AddDays(-6);
        if (fromDate < toDate.AddDays(-92)) fromDate = toDate.AddDays(-92);
        var fromUtc = PriceRules.FromVn(fromDate, TimeOnly.MinValue);
        var toUtc = PriceRules.FromVn(toDate.AddDays(1), TimeOnly.MinValue);
        var sym = string.IsNullOrWhiteSpace(symbol) ? null : symbol.Trim().ToUpperInvariant();

        var items = new List<ActivityDto>();

        var runs = await db.AiRuns.AsNoTracking()
            .Where(r => r.PortfolioId == p.Id && r.CreatedAt >= fromUtc && r.CreatedAt < toUtc).ToListAsync(ct);
        foreach (var dto in runs.Select(AiTraderService.ToDto))
        {
            var executed = dto.Decisions.Count(d => d.Executed);
            if (dto.Engine == AiTraderService.RulesEngine)
            {
                items.Add(new ActivityDto(dto.CreatedAt, "stop", "warn", $"Cắt lỗ / chốt lời tự động — {executed} lệnh",
                    dto.Error, dto.Decisions.FirstOrDefault()?.Symbol, dto.Id, dto.Phase, dto.Decisions));
            }
            else if (dto.Error is { } err && !err.StartsWith(AiTraderService.NotePrefix) && !err.StartsWith("Dùng lại"))
            {
                items.Add(new ActivityDto(dto.CreatedAt, "error", "error", $"Lượt AI lỗi — {SessionPhase.NameOf(dto.Phase)}",
                    err, null, dto.Id, dto.Phase, dto.Decisions.Count > 0 ? dto.Decisions : null));
            }
            else
            {
                var title = $"AI phân tích — {SessionPhase.NameOf(dto.Phase)}" +
                    (dto.Decisions.Count > 0 ? $" · {executed}/{dto.Decisions.Count} lệnh khớp" : " · không đặt lệnh");
                var detail = string.Join("\n", new[] { dto.MarketView, dto.Error }.Where(s => !string.IsNullOrWhiteSpace(s)));
                items.Add(new ActivityDto(dto.CreatedAt, "analysis", "info", title, detail, null, dto.Id, dto.Phase, dto.Decisions));
            }
        }

        var trades = await db.Trades.AsNoTracking()
            .Where(t => t.PortfolioId == p.Id && t.CreatedAt >= fromUtc && t.CreatedAt < toUtc).ToListAsync(ct);
        foreach (var t in trades)
        {
            var buy = t.Side == OrderSide.Buy;
            var title = $"{(buy ? "MUA" : "BÁN")} {t.Quantity.ToString("N0", Vi)} {t.Symbol} @ {t.Price.ToString("N0", Vi)}" +
                (t.RealizedPnl is { } pnl ? $" · lãi/lỗ {(pnl > 0 ? "+" : "")}{pnl.ToString("N0", Vi)}" : "");
            var level = t.RealizedPnl is { } r ? (r >= 0 ? "success" : "error") : "success";
            items.Add(new ActivityDto(t.CreatedAt, "trade", level, title, t.Note, t.Symbol, t.AiRunId, null, null));
        }

        var journal = await db.AiJournal.AsNoTracking()
            .Where(j => j.PortfolioId == p.Id && j.CreatedAt >= fromUtc && j.CreatedAt < toUtc).ToListAsync(ct);
        foreach (var j in journal)
        {
            var title = j.Kind switch
            {
                "plan" => "Kế hoạch ngày",
                "review" => "Tổng kết sau phiên",
                "lesson" => j.Symbol is null ? "Bài học" : $"Bài học — {j.Symbol}",
                _ => j.Kind,
            };
            items.Add(new ActivityDto(j.CreatedAt, j.Kind, "info", title, j.Text, j.Symbol, j.AiRunId, null, null));
        }

        if (sym is not null)
            items = items.Where(i => i.Symbol == sym || (i.Decisions?.Any(d => d.Symbol == sym) ?? false)).ToList();

        var counts = items.GroupBy(i => i.Type).ToDictionary(g => g.Key, g => g.Count());
        var wanted = (types ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToLowerInvariant()).ToHashSet();
        if (wanted.Count > 0) items = items.Where(i => wanted.Contains(i.Type)).ToList();

        var ordered = items.OrderByDescending(i => i.Time).ToList();
        return new ActivityPageDto(ordered.Count, page, pageSize,
            ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList(), counts);
    }

    private async Task<Portfolio?> PortfolioOf(string who, CancellationToken ct)
    {
        if (who.Equals("human", StringComparison.OrdinalIgnoreCase))
            return await trading.GetPortfolioAsync(User.UserId(), PortfolioKind.Human, ct);
        return bots.Get(who) is { } b ? await trading.GetPortfolioAsync(User.UserId(), PortfolioKind.Ai, ct, b.Id) : null;
    }
}
