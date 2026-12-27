using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Dtos;
using Microsoft.Extensions.Caching.Memory;
using StockAI.Api.Services;
using StockAI.Api.Services.MarketData;

namespace StockAI.Api.Controllers;

[ApiController]
[Route("api/market")]
[Authorize]
public class MarketController(AppDbContext db, MarketState market, IMemoryCache cache, ILogger<MarketController> log) : ControllerBase
{
    [HttpGet("stocks")]
    public IEnumerable<StockDto> Stocks() => market.All().Select(ToDto);

    /// <summary>Phiên hiện tại (ATO, liên tục, nghỉ trưa, ATC...) và luật thanh toán T+n.</summary>
    [AllowAnonymous]
    [HttpGet("session")]
    public SessionDto Session()
    {
        var now = DateTime.UtcNow;
        return new SessionDto(PriceRules.ToVn(now), PriceRules.SessionName(now), PriceRules.IsTradingTime(now),
            PriceRules.EnforceSessionHours, PriceRules.SettlementDays, PriceRules.SettlementTime.ToString("HH:mm"),
            PriceRules.AddTradingDays(PriceRules.VnToday(), 1));
    }

    [HttpGet("stocks/{symbol}")]
    public ActionResult<StockDto> Stock(string symbol) =>
        market.Get(symbol) is { } s ? ToDto(s) : NotFound();

    [HttpGet("stocks/{symbol}/candles")]
    public async Task<IEnumerable<CandleDto>> Candles(string symbol, [FromQuery] int days = 180, CancellationToken ct = default)
    {
        symbol = symbol.ToUpperInvariant();
        var list = await db.Candles.AsNoTracking().Where(c => c.Symbol == symbol)
            .OrderByDescending(c => c.Date).Take(Math.Clamp(days, 5, 1000))
            .Select(c => new CandleDto(c.Date, c.Open, c.High, c.Low, c.Close, c.Volume))
            .ToListAsync(ct);
        list.Reverse();

        // Nến phiên hôm nay lấy từ giá realtime (chỉ ngày giao dịch và đã có khớp lệnh)
        var today = PriceRules.VnToday();
        if (market.Get(symbol) is { Volume: > 0 } s && PriceRules.IsTradingDay(today))
        {
            var live = new CandleDto(today, s.Open, s.High, s.Low, s.Price, s.Volume);
            if (list.Count > 0 && list[^1].Date == today) list[^1] = live;
            else if (list.Count == 0 || list[^1].Date < today) list.Add(live);
        }
        return list;
    }

    /// <summary>
    /// Biểu đồ giá theo khoảng (giống Google Finance): 1D (nến 1 phút), 5D (15 phút), 1M (1 giờ), 1Y (ngày), 5Y (tuần).
    /// Lấy từ DNSE (có cache); lỗi hoặc chế độ mô phỏng thì dùng nến ngày trong DB.
    /// </summary>
    [HttpGet("stocks/{symbol}/chart")]
    public async Task<ActionResult<ChartDto>> Chart(string symbol, [FromQuery] string range = "1D", CancellationToken ct = default)
    {
        symbol = symbol.ToUpperInvariant();
        range = range.ToUpperInvariant();
        if (market.Get(symbol) is null) return NotFound(new { message = $"Không có mã {symbol}." });
        var (resolution, lookback, intraday) = range switch
        {
            "1D" => ("1", TimeSpan.FromDays(7), true),
            "5D" => ("15", TimeSpan.FromDays(14), true),
            "1M" => ("1H", TimeSpan.FromDays(31), true),
            "1Y" => ("1D", TimeSpan.FromDays(366), false),
            "5Y" => ("1W", TimeSpan.FromDays(5 * 366), false),
            _ => ("", TimeSpan.Zero, false),
        };
        if (resolution == "") return BadRequest(new { message = "range phải là 1D, 5D, 1M, 1Y hoặc 5Y." });

        var key = $"chart:{symbol}:{range}";
        if (cache.TryGetValue(key, out ChartDto? cached) && cached is not null) return cached;

        var now = DateTime.UtcNow;
        List<ChartBar> bars = [];
        var source = "dnse";
        if (HttpContext.RequestServices.GetService<VnMarketDataClient>() is { } client)
        {
            try { bars = await client.GetBarsAsync(symbol, resolution, now - lookback, now, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogWarning("Chart {Symbol} {Range} failed: {Message}", symbol, range, ex.Message); }
        }
        if (bars.Count == 0)
        {
            // Dự phòng: nến ngày trong DB
            source = "db";
            intraday = false;
            var fromDate = PriceRules.VnDate(now - lookback);
            bars = (await db.Candles.AsNoTracking().Where(c => c.Symbol == symbol && c.Date >= fromDate).OrderBy(c => c.Date).ToListAsync(ct))
                .Select(c => new ChartBar(PriceRules.FromVn(c.Date, new TimeOnly(15, 0)), c.Open, c.High, c.Low, c.Close, c.Volume)).ToList();
            if (range == "1D") bars = bars.TakeLast(2).ToList();
        }

        // 1D: chỉ phiên gần nhất; 5D: 5 phiên gần nhất
        if (source == "dnse" && range is "1D" or "5D")
        {
            var keepDays = range == "1D" ? 1 : 5;
            var dates = bars.Select(b => PriceRules.VnDate(b.Time)).Distinct().OrderDescending().Take(keepDays).ToHashSet();
            bars = bars.Where(b => dates.Contains(PriceRules.VnDate(b.Time))).ToList();
        }
        if (bars.Count == 0) return new ChartDto(symbol, range, resolution, intraday, 0, 0, 0, 0, 0, 0, 0, source, []);

        // Mốc so sánh = giá đóng cửa phiên trước khoảng (1D: giá tham chiếu hôm nay)
        var firstDate = PriceRules.VnDate(bars[0].Time);
        decimal basePrice;
        if (range == "1D" && firstDate == PriceRules.VnToday() && market.Get(symbol) is { RefPrice: > 0 } st)
            basePrice = st.RefPrice;
        else
            basePrice = await db.Candles.AsNoTracking().Where(c => c.Symbol == symbol && c.Date < firstDate)
                .OrderByDescending(c => c.Date).Select(c => (decimal?)c.Close).FirstOrDefaultAsync(ct) ?? bars[0].Open;
        if (range == "5Y") basePrice = bars[0].Open; // DB không có đủ 5 năm

        var last = bars[^1].Close;
        var dto = new ChartDto(symbol, range, resolution, intraday, basePrice, last, last - basePrice,
            basePrice == 0 ? 0 : Math.Round((last - basePrice) / basePrice * 100, 2),
            bars.Max(b => b.High), bars.Min(b => b.Low), bars.Sum(b => b.Volume), source,
            bars.Select(b => new ChartPointDto(b.Time, b.Open, b.High, b.Low, b.Close, b.Volume)).ToList());

        var ttl = range switch
        {
            "1D" or "5D" => PriceRules.IsTradingTime(now) ? TimeSpan.FromSeconds(20) : TimeSpan.FromMinutes(10),
            "1M" => TimeSpan.FromMinutes(5),
            _ => TimeSpan.FromHours(1),
        };
        cache.Set(key, dto, ttl);
        return dto;
    }

    /// <summary>Lệnh đã khớp của mã này trong các danh mục của bạn (bạn + từng AI) — để đánh dấu điểm mua/bán trên biểu đồ.</summary>
    [HttpGet("stocks/{symbol}/my-trades")]
    public async Task<IEnumerable<ChartTradeDto>> MyTrades(string symbol, [FromQuery] int days = 1900,
        [FromServices] StockAI.Api.Services.Ai.AiBotRegistry? bots = null, CancellationToken ct = default)
    {
        symbol = symbol.ToUpperInvariant();
        var uid = User.UserId();
        var since = DateTime.UtcNow.AddDays(-Math.Clamp(days, 1, 4000));
        var rows = await (from t in db.Trades.AsNoTracking()
                          join p in db.Portfolios.AsNoTracking() on t.PortfolioId equals p.Id
                          where p.UserId == uid && t.Symbol == symbol && t.CreatedAt >= since
                          orderby t.CreatedAt
                          select new { t.Id, t.Side, t.Quantity, t.Price, t.RealizedPnl, t.CreatedAt, p.Kind, p.AiBot })
            .Take(1000).ToListAsync(ct);
        return rows.Select(r =>
        {
            var bot = r.Kind == PortfolioKind.Ai ? bots?.Get(r.AiBot) : null;
            return new ChartTradeDto(r.Id, r.CreatedAt, r.Side.ToString(), r.Quantity, r.Price, r.RealizedPnl,
                r.Kind switch { PortfolioKind.Human => "human", PortfolioKind.Demo => "demo", _ => r.AiBot },
                r.Kind switch { PortfolioKind.Human => "Bạn", PortfolioKind.Demo => "Bạn (demo)", _ => bot?.Name ?? r.AiBot },
                r.Kind switch { PortfolioKind.Human => "#3b82f6", PortfolioKind.Demo => "#94a3b8", _ => bot?.Config.Color ?? "#a371f7" });
        });
    }

    /// <summary>Chỉ số tự tính: bình quân thay đổi % của rổ cổ phiếu đang theo dõi (không phải VN-Index).</summary>
    [HttpGet("index")]
    public IndexDto Index()
    {
        var all = market.All();
        if (all.Count == 0) return new IndexDto("BQ-35", 1000, 0, 0, 0, 0, 0);
        var avgPct = all.Average(s => (s.Price - s.RefPrice) / s.RefPrice * 100);
        const decimal baseValue = 1250m;
        var value = Math.Round(baseValue * (1 + avgPct / 100), 2);
        return new IndexDto("BQ-35", value, Math.Round(value - baseValue, 2), Math.Round(avgPct, 2),
            all.Count(s => s.Price > s.RefPrice), all.Count(s => s.Price < s.RefPrice), all.Count(s => s.Price == s.RefPrice));
    }

    [HttpGet("news")]
    public async Task<IEnumerable<NewsDto>> News([FromQuery] string? symbol, [FromQuery] int take = 30, CancellationToken ct = default)
    {
        var q = db.News.AsNoTracking();
        IOrderedQueryable<NewsArticle> ordered;
        if (!string.IsNullOrWhiteSpace(symbol))
        {
            // Tin của mã đó trước, sau đó tin chung thị trường
            var sym = symbol.ToUpperInvariant();
            ordered = q.Where(n => n.Symbol == sym || n.Symbol == null)
                .OrderBy(n => n.Symbol == sym ? 0 : 1).ThenByDescending(n => n.PublishedAt);
        }
        else ordered = q.OrderByDescending(n => n.PublishedAt);

        return await ordered.Take(Math.Clamp(take, 1, 200))
            .Select(n => new NewsDto(n.Id, n.Symbol, n.Title, n.Summary, n.Source, n.Url, n.Sentiment, n.PublishedAt))
            .ToListAsync(ct);
    }

    [HttpGet("watchlist")]
    public async Task<IEnumerable<string>> Watchlist(CancellationToken ct) =>
        await db.Watchlist.Where(w => w.UserId == User.UserId()).Select(w => w.Symbol).ToListAsync(ct);

    [HttpPost("watchlist/{symbol}")]
    public async Task<IActionResult> AddWatch(string symbol, CancellationToken ct)
    {
        symbol = symbol.ToUpperInvariant();
        if (market.Get(symbol) is null) return NotFound();
        var uid = User.UserId();
        if (!await db.Watchlist.AnyAsync(w => w.UserId == uid && w.Symbol == symbol, ct))
        {
            db.Watchlist.Add(new WatchlistItem { UserId = uid, Symbol = symbol });
            await db.SaveChangesAsync(ct);
        }
        return NoContent();
    }

    [HttpDelete("watchlist/{symbol}")]
    public async Task<IActionResult> RemoveWatch(string symbol, CancellationToken ct)
    {
        symbol = symbol.ToUpperInvariant();
        var uid = User.UserId();
        await db.Watchlist.Where(w => w.UserId == uid && w.Symbol == symbol).ExecuteDeleteAsync(ct);
        return NoContent();
    }

    private static StockDto ToDto(Stock s)
    {
        var change = s.Price - s.RefPrice;
        return new StockDto(s.Symbol, s.Name, s.Exchange, s.Industry, s.RefPrice,
            PriceRules.Ceiling(s.RefPrice), PriceRules.Floor(s.RefPrice), s.Price, s.Open, s.High, s.Low,
            change, s.RefPrice == 0 ? 0 : Math.Round(change / s.RefPrice * 100, 2), s.Volume, s.UpdatedAt);
    }
}
