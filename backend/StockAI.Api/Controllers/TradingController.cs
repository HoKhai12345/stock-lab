using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Dtos;
using StockAI.Api.Services;
using StockAI.Api.Services.Ai;

namespace StockAI.Api.Controllers;

[ApiController]
[Route("api/trading")]
[Authorize]
public class TradingController(AppDbContext db, TradingService trading, AiBotRegistry bots, PositionService positions) : ControllerBase
{
    /// <summary>account=demo: tài khoản tập chơi (khớp 24/7, T+0, không tính thi đấu); mặc định: tài khoản thi đấu với AI.</summary>
    private static PortfolioKind Mine(string? account) =>
        string.Equals(account, "demo", StringComparison.OrdinalIgnoreCase) ? PortfolioKind.Demo : PortfolioKind.Human;

    private static PortfolioKind ParseKind(string kind) => kind.ToLowerInvariant() switch
    {
        "ai" => PortfolioKind.Ai,
        "demo" => PortfolioKind.Demo,
        _ => PortfolioKind.Human,
    };

    [HttpGet("portfolio")]
    public async Task<PortfolioDto> Portfolio([FromQuery] string? account, CancellationToken ct) =>
        await trading.ToDtoAsync(await trading.GetPortfolioAsync(User.UserId(), Mine(account), ct), ct);

    [HttpPost("orders")]
    public async Task<ActionResult<TradeDto>> PlaceOrder(PlaceOrderRequest req, [FromQuery] string? account, CancellationToken ct)
    {
        if (!Enum.TryParse<OrderSide>(req.Side, true, out var side))
            return BadRequest(new { message = "Side phải là Buy hoặc Sell." });

        var portfolio = await trading.GetPortfolioAsync(User.UserId(), Mine(account), ct);
        try
        {
            var t = await trading.PlaceMarketOrderAsync(portfolio.Id, req.Symbol, side, req.Quantity, ct: ct,
                anytime: portfolio.Kind == PortfolioKind.Demo);
            return ToDto(t);
        }
        catch (TradingException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Đặt lệnh chờ khớp: LO (giới hạn giá), ATO (giá mở cửa), ATC (giá đóng cửa). Đặt được cả ngoài giờ cho phiên tới.</summary>
    [HttpPost("pending-orders")]
    public async Task<ActionResult<OrderDto>> PlacePending(PlacePendingOrderRequest req, [FromQuery] string? account, CancellationToken ct)
    {
        if (Mine(account) == PortfolioKind.Demo)
            return BadRequest(new { message = "Tài khoản demo khớp lệnh ngay mọi lúc nên chỉ dùng lệnh thị trường (MP)." });
        if (!Enum.TryParse<OrderSide>(req.Side, true, out var side))
            return BadRequest(new { message = "Side phải là Buy hoặc Sell." });
        if (!Enum.TryParse<OrderType>(req.Type, true, out var type))
            return BadRequest(new { message = "Type phải là LO, ATO hoặc ATC." });
        var portfolio = await trading.GetPortfolioAsync(User.UserId(), PortfolioKind.Human, ct);
        try
        {
            return trading.ToDto(await trading.PlacePendingOrderAsync(portfolio.Id, req.Symbol, side, type, req.Quantity, req.Price, ct: ct));
        }
        catch (TradingException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Sổ lệnh: status = open (đang chờ) | all. symbol để lọc theo mã.</summary>
    [HttpGet("pending-orders")]
    public async Task<IEnumerable<OrderDto>> PendingOrders([FromQuery] string status = "open", [FromQuery] string? symbol = null,
        [FromQuery] int take = 100, [FromQuery] string? account = null, CancellationToken ct = default)
    {
        var portfolio = await trading.GetPortfolioAsync(User.UserId(), Mine(account), ct);
        var q = db.Orders.AsNoTracking().Where(o => o.PortfolioId == portfolio.Id);
        if (status == "open") q = q.Where(o => o.Status == OrderStatus.Pending);
        if (!string.IsNullOrWhiteSpace(symbol)) { var s = symbol.Trim().ToUpperInvariant(); q = q.Where(o => o.Symbol == s); }
        var list = await q.OrderByDescending(o => o.CreatedAt).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
        return list.Select(trading.ToDto);
    }

    [HttpDelete("pending-orders/{id:long}")]
    public async Task<ActionResult<OrderDto>> CancelPending(long id, [FromQuery] string? account, CancellationToken ct)
    {
        var portfolio = await trading.GetPortfolioAsync(User.UserId(), Mine(account), ct);
        try { return trading.ToDto(await trading.CancelOrderAsync(portfolio.Id, id, ct)); }
        catch (TradingException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("orders")]
    public async Task<IEnumerable<TradeDto>> Orders([FromQuery] string kind = "human", [FromQuery] string? bot = null,
        [FromQuery] int take = 100, CancellationToken ct = default)
    {
        var k = ParseKind(kind);
        if (k == PortfolioKind.Ai && (bot is null || bots.Get(bot) is null)) return [];
        var p = await trading.GetPortfolioAsync(User.UserId(), k, ct, bots.Get(bot ?? "")?.Id ?? "");
        var list = await db.Trades.AsNoTracking().Where(t => t.PortfolioId == p.Id)
            .OrderByDescending(t => t.CreatedAt).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
        return list.Select(ToDto);
    }

    /// <summary>Nhật ký vị thế: mỗi vòng mua → bán hết của từng mã, kèm lãi/lỗ và các lệnh trong vòng đó.</summary>
    [HttpGet("positions")]
    public async Task<ActionResult<PositionSummaryDto>> Positions([FromQuery] string kind = "human", [FromQuery] string? bot = null,
        CancellationToken ct = default)
    {
        var k = ParseKind(kind);
        if (k == PortfolioKind.Ai && (bot is null || bots.Get(bot) is null)) return NotFound(new { message = $"Không có AI '{bot}'." });
        var p = await trading.GetPortfolioAsync(User.UserId(), k, ct, bots.Get(bot ?? "")?.Id ?? "");
        return await positions.GetAsync(p, ct);
    }

    /// <summary>Làm lại từ đầu: xoá lệnh, trả về vốn ban đầu. account=demo: chỉ tài khoản demo; mặc định: danh mục thi đấu của bạn và các AI.</summary>
    [HttpPost("reset")]
    public async Task<IActionResult> Reset([FromQuery] string? account, CancellationToken ct)
    {
        var uid = User.UserId();
        var demo = Mine(account) == PortfolioKind.Demo;
        var ids = await db.Portfolios.Where(p => p.UserId == uid && (p.Kind == PortfolioKind.Demo) == demo).Select(p => p.Id).ToListAsync(ct);
        await db.Trades.Where(t => ids.Contains(t.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.Holdings.Where(h => ids.Contains(h.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.Snapshots.Where(s => ids.Contains(s.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.AiRuns.Where(r => ids.Contains(r.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.AiJournal.Where(j => ids.Contains(j.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.TradingDays.Where(d => ids.Contains(d.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.Orders.Where(o => ids.Contains(o.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.Portfolios.Where(p => ids.Contains(p.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Cash, p => p.InitialCash).SetProperty(p => p.LastAiRunAt, (DateTime?)null)
                .SetProperty(p => p.PausedUntil, (DateTime?)null).SetProperty(p => p.PauseReason, (string?)null), ct);
        return NoContent();
    }

    internal static TradeDto ToDto(Trade t) => new(t.Id, t.Symbol, t.Side.ToString(), t.Quantity, t.Price, t.Fee,
        t.RealizedPnl, t.Note, t.AiRunId, t.CreatedAt, t.SettleAt);
}
