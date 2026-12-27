using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Services;

namespace StockAI.Api.Controllers;

/// <summary>Danh mục thật nhập tay: giao dịch, nạp/rút tiền, tổng hợp phân tích.</summary>
[ApiController]
[Route("api/real")]
[Authorize]
public class RealController(AppDbContext db, RealPortfolioService real) : ControllerBase
{
    private static readonly string[] Kinds = ["deposit", "withdraw", "dividend", "other"];

    [HttpGet("summary")]
    public Task<RealSummaryDto> Summary(CancellationToken ct) => real.SummaryAsync(User.UserId(), ct);

    [HttpGet("trades")]
    public Task<List<RealTradeDto>> Trades([FromQuery] string? symbol, CancellationToken ct) => real.TradesAsync(User.UserId(), symbol, ct);

    [HttpPost("trades")]
    public async Task<IActionResult> AddTrade(RealTradeInput input, CancellationToken ct)
    {
        var (t, err) = await real.BuildAsync(User.UserId(), input, null, ct);
        if (t is null) return BadRequest(new { message = err });
        if (await real.ValidateAsync(User.UserId(), [t], null, ct) is { } bad) return BadRequest(new { message = bad });
        db.RealTrades.Add(t);
        await db.SaveChangesAsync(ct);
        return Ok(new { t.Id });
    }

    [HttpPut("trades/{id:long}")]
    public async Task<IActionResult> UpdateTrade(long id, RealTradeInput input, CancellationToken ct)
    {
        var uid = User.UserId();
        var t = await db.RealTrades.FirstOrDefaultAsync(x => x.Id == id && x.UserId == uid, ct);
        if (t is null) return NotFound();
        var (built, err) = await real.BuildAsync(uid, input, t, ct);
        if (built is null) return BadRequest(new { message = err });
        if (await real.ValidateAsync(uid, [built], null, ct) is { } bad) return BadRequest(new { message = bad });
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("trades/{id:long}")]
    public async Task<IActionResult> DeleteTrade(long id, CancellationToken ct)
    {
        var uid = User.UserId();
        if (await real.ValidateAsync(uid, [], id, ct) is { } bad) return BadRequest(new { message = "Không xoá được: " + bad });
        var n = await db.RealTrades.Where(x => x.Id == id && x.UserId == uid).ExecuteDeleteAsync(ct);
        return n == 0 ? NotFound() : NoContent();
    }

    /// <summary>
    /// Nhập nhiều lệnh một lúc, mỗi dòng: ngày,MUA|BAN,mã,khối lượng,giá[,phí][,thuế][,ghi chú]
    /// (ngày dd/MM/yyyy hoặc yyyy-MM-dd; phân cách bằng dấu phẩy, chấm phẩy hoặc tab).
    /// </summary>
    [HttpPost("trades/import")]
    public async Task<IActionResult> Import([FromBody] ImportRequest req, CancellationToken ct)
    {
        var uid = User.UserId();
        var list = new List<RealTrade>();
        var lines = (req.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith('#')) continue;
            var c = line.Split(line.Contains('\t') ? '\t' : line.Contains(';') ? ';' : ',').Select(x => x.Trim()).ToArray();
            if (i == 0 && !char.IsDigit(c[0].FirstOrDefault())) continue; // dòng tiêu đề
            if (c.Length < 5) return BadRequest(new { message = $"Dòng {i + 1}: cần ít nhất 5 cột (ngày, mua/bán, mã, KL, giá)" });
            if (!DateOnly.TryParseExact(c[0], ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return BadRequest(new { message = $"Dòng {i + 1}: ngày '{c[0]}' không hợp lệ" });
            var sideWord = c[1].ToUpperInvariant();
            var side = sideWord is "MUA" or "BUY" or "B" or "M" ? "Buy" : sideWord is "BAN" or "BÁN" or "SELL" or "S" ? "Sell" : null;
            if (side is null) return BadRequest(new { message = $"Dòng {i + 1}: '{c[1]}' phải là MUA hoặc BAN" });
            if (!TryNum(c[3], out var qty) || !TryNum(c[4], out var price))
                return BadRequest(new { message = $"Dòng {i + 1}: khối lượng / giá không hợp lệ" });
            decimal? fee = c.Length > 5 && TryNum(c[5], out var f) ? f : null;
            decimal? tax = c.Length > 6 && TryNum(c[6], out var tx) ? tx : null;
            var (t, err) = await real.BuildAsync(uid, new RealTradeInput(c[2], side, (long)qty, price, fee, tax, date, c.Length > 7 ? c[7] : null), null, ct);
            if (t is null) return BadRequest(new { message = $"Dòng {i + 1}: {err}" });
            list.Add(t);
        }
        if (list.Count == 0) return BadRequest(new { message = "Không có dòng nào để nhập" });
        if (await real.ValidateAsync(uid, list, null, ct) is { } bad) return BadRequest(new { message = bad });
        db.RealTrades.AddRange(list);
        await db.SaveChangesAsync(ct);
        return Ok(new { imported = list.Count });
    }

    public record ImportRequest(string? Text);

    /// <summary>Số kiểu VN "47.700" / "1.000" hoặc "47,7" / "47.7".</summary>
    private static bool TryNum(string s, out decimal v)
    {
        s = s.Replace(" ", "").Replace("đ", "");
        // "47.700" / "1.000.000" (chấm ngăn nghìn) → bỏ chấm
        if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{1,3}(\.\d{3})+$")) s = s.Replace(".", "");
        else if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{1,3}(,\d{3})+$")) s = s.Replace(",", "");
        else s = s.Replace(',', '.');
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out v);
    }

    /// <summary>Tổng tài sản đọc từ app công ty chứng khoán (null = bỏ, tự tính từ nạp/rút).</summary>
    [HttpPut("total")]
    public async Task<IActionResult> SetTotal(RealTotalInput input, CancellationToken ct)
    {
        if (input.TotalAssets is < 0) return BadRequest(new { message = "Tổng tài sản không được âm" });
        await real.SetTotalAsync(User.UserId(), input.TotalAssets, ct);
        return NoContent();
    }

    /// <summary>Kế hoạch cho một mã: điểm cắt lỗ, mục tiêu, luận điểm (bỏ trống hết = xoá).</summary>
    [HttpPut("plans/{symbol}")]
    public async Task<IActionResult> SetPlan(string symbol, RealPlanInput input, CancellationToken ct)
    {
        if (await real.SetPlanAsync(User.UserId(), symbol, input, ct) is { } err) return BadRequest(new { message = err });
        return NoContent();
    }

    [HttpGet("cash")]
    public async Task<List<RealCashDto>> Cash(CancellationToken ct)
    {
        var uid = User.UserId();
        return await db.RealCashFlows.AsNoTracking().Where(c => c.UserId == uid)
            .OrderByDescending(c => c.Date).ThenByDescending(c => c.Id)
            .Select(c => new RealCashDto(c.Id, c.Date, c.Amount, c.Kind, c.Note)).ToListAsync(ct);
    }

    [HttpPost("cash")]
    public async Task<IActionResult> AddCash(RealCashInput input, CancellationToken ct)
    {
        var kind = (input.Kind ?? "").ToLowerInvariant();
        if (!Kinds.Contains(kind)) return BadRequest(new { message = "Loại phải là deposit, withdraw, dividend hoặc other" });
        if (input.Amount == 0) return BadRequest(new { message = "Số tiền phải khác 0" });
        if (input.Date > PriceRules.VnToday()) return BadRequest(new { message = "Ngày không được ở tương lai" });
        // Rút tiền luôn âm, nạp / cổ tức luôn dương
        var amount = kind == "withdraw" ? -Math.Abs(input.Amount) : kind == "other" ? input.Amount : Math.Abs(input.Amount);
        var c = new RealCashFlow { UserId = User.UserId(), Date = input.Date, Amount = amount, Kind = kind, Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim() };
        db.RealCashFlows.Add(c);
        await db.SaveChangesAsync(ct);
        return Ok(new { c.Id });
    }

    [HttpDelete("cash/{id:long}")]
    public async Task<IActionResult> DeleteCash(long id, CancellationToken ct)
    {
        var uid = User.UserId();
        var n = await db.RealCashFlows.Where(x => x.Id == id && x.UserId == uid).ExecuteDeleteAsync(ct);
        return n == 0 ? NotFound() : NoContent();
    }
}
