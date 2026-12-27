using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Services;

namespace StockAI.Api.Controllers;

/// <summary>
/// Thao tác quản trị trên dữ liệu nghiệp vụ. Tài khoản do microservice StockAI.Auth quản lý;
/// khi xoá tài khoản, service auth gọi endpoint này (chuyển tiếp token của Admin) để xoá dữ liệu trước.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = "Admin")]
public class AdminController(AppDbContext db) : ControllerBase
{
    [HttpDelete("users/{id:int}/data")]
    public async Task<IActionResult> PurgeUserData(int id, CancellationToken ct)
    {
        if (id == User.UserId()) return BadRequest(new { message = "Không thể xoá dữ liệu của chính mình." });
        var target = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (target is null) return NoContent();
        // Cùng luật với service auth: không ai xoá SuperAdmin, Admin chỉ xoá được User
        if (target.Role == "SuperAdmin" || (!User.IsInRole("SuperAdmin") && target.Role != "User"))
            return StatusCode(403, new { message = "Bạn không có quyền xoá dữ liệu tài khoản này." });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var portfolios = db.Portfolios.Where(p => p.UserId == id).Select(p => p.Id);
        await db.Orders.Where(x => portfolios.Contains(x.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.Trades.Where(x => portfolios.Contains(x.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.Holdings.Where(x => portfolios.Contains(x.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.AiRuns.Where(x => portfolios.Contains(x.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.AiJournal.Where(x => portfolios.Contains(x.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.TradingDays.Where(x => portfolios.Contains(x.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.Snapshots.Where(x => portfolios.Contains(x.PortfolioId)).ExecuteDeleteAsync(ct);
        await db.Portfolios.Where(p => p.UserId == id).ExecuteDeleteAsync(ct);
        await db.PriceAlerts.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        await db.Notifications.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        await db.Watchlist.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        await db.AiChat.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        await db.RealTrades.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        await db.RealCashFlows.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        await db.RealAccounts.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        await db.RealPlans.Where(x => x.UserId == id).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }
}
