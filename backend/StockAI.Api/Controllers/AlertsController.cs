using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Services;

namespace StockAI.Api.Controllers;

public record PriceAlertDto(long Id, string Symbol, string Kind, decimal Value, string? Note, bool Active,
    DateTime CreatedAt, DateTime? TriggeredAt, decimal? TriggeredPrice);
public record CreateAlertRequest([Required] string Symbol, [Required] string Kind, decimal Value, string? Note);
public record NotificationDto(long Id, string Kind, string Title, string? Body, string? Link, bool Read, DateTime CreatedAt);
public record NotificationListDto(int Unread, List<NotificationDto> Items);

/// <summary>Cảnh báo giá của người dùng.</summary>
[ApiController]
[Route("api/alerts")]
[Authorize]
public class AlertsController(AppDbContext db, MarketState market) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<PriceAlertDto>> List([FromQuery] string? symbol, CancellationToken ct)
    {
        var uid = User.UserId();
        var q = db.PriceAlerts.AsNoTracking().Where(a => a.UserId == uid);
        if (!string.IsNullOrWhiteSpace(symbol)) { var s = symbol.Trim().ToUpperInvariant(); q = q.Where(a => a.Symbol == s); }
        return (await q.OrderByDescending(a => a.Active).ThenByDescending(a => a.CreatedAt).Take(200).ToListAsync(ct)).Select(ToDto);
    }

    [HttpPost]
    public async Task<ActionResult<PriceAlertDto>> Create(CreateAlertRequest req, CancellationToken ct)
    {
        var symbol = req.Symbol.Trim().ToUpperInvariant();
        if (market.Get(symbol) is not { } s) return BadRequest(new { message = $"Không có mã {symbol}." });
        if (!AlertWorker.Kinds.Contains(req.Kind)) return BadRequest(new { message = "Loại cảnh báo không hợp lệ." });
        if (req.Value <= 0) return BadRequest(new { message = "Giá trị phải lớn hơn 0." });
        if (req.Kind == "above" && s.Price >= req.Value)
            return BadRequest(new { message = $"Giá hiện tại {s.Price:N0} đã ≥ {req.Value:N0}. Chọn mức cao hơn." });
        if (req.Kind == "below" && s.Price <= req.Value)
            return BadRequest(new { message = $"Giá hiện tại {s.Price:N0} đã ≤ {req.Value:N0}. Chọn mức thấp hơn." });
        var uid = User.UserId();
        if (await db.PriceAlerts.CountAsync(a => a.UserId == uid && a.Active, ct) >= 100)
            return BadRequest(new { message = "Tối đa 100 cảnh báo đang bật." });

        var a = new PriceAlert { UserId = uid, Symbol = symbol, Kind = req.Kind, Value = req.Value, Note = req.Note?.Trim() };
        db.PriceAlerts.Add(a);
        await db.SaveChangesAsync(ct);
        return ToDto(a);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var uid = User.UserId();
        var n = await db.PriceAlerts.Where(a => a.Id == id && a.UserId == uid).ExecuteDeleteAsync(ct);
        return n == 0 ? NotFound() : NoContent();
    }

    private static PriceAlertDto ToDto(PriceAlert a) => new(a.Id, a.Symbol, a.Kind, a.Value, a.Note, a.Active,
        a.CreatedAt, a.TriggeredAt, a.TriggeredPrice);
}

/// <summary>Thông báo trong app (chuông).</summary>
[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<NotificationListDto> List([FromQuery] int take = 30, CancellationToken ct = default)
    {
        var uid = User.UserId();
        var unread = await db.Notifications.CountAsync(n => n.UserId == uid && !n.Read, ct);
        var items = await db.Notifications.AsNoTracking().Where(n => n.UserId == uid)
            .OrderByDescending(n => n.CreatedAt).Take(Math.Clamp(take, 1, 200))
            .Select(n => new NotificationDto(n.Id, n.Kind, n.Title, n.Body, n.Link, n.Read, n.CreatedAt)).ToListAsync(ct);
        return new NotificationListDto(unread, items);
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll(CancellationToken ct)
    {
        var uid = User.UserId();
        await db.Notifications.Where(n => n.UserId == uid && !n.Read).ExecuteUpdateAsync(s => s.SetProperty(n => n.Read, true), ct);
        return NoContent();
    }

    [HttpPost("{id:long}/read")]
    public async Task<IActionResult> Read(long id, CancellationToken ct)
    {
        var uid = User.UserId();
        await db.Notifications.Where(n => n.Id == id && n.UserId == uid).ExecuteUpdateAsync(s => s.SetProperty(n => n.Read, true), ct);
        return NoContent();
    }
}
