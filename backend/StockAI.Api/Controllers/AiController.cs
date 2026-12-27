using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Dtos;
using StockAI.Api.Services;
using StockAI.Api.Services.Ai;

namespace StockAI.Api.Controllers;

[ApiController]
[Route("api/ai")]
[Authorize]
public class AiController(AppDbContext db, TradingService trading, AiTraderService ai, AiBotRegistry bots,
    PerformanceService perf, AiPlanCache cache, AiChatService chat) : ControllerBase
{
    /// <summary>Danh sách AI đối thủ và trạng thái (thiếu key, đã tắt...).</summary>
    [HttpGet("bots")]
    public IEnumerable<AiBotDto> Bots() => bots.All.Select(b => new AiBotDto(b.Id, b.Name, b.Config.Provider,
        b.Config.Model, b.Config.Color, b.IsActive, b.DisabledReason));

    [HttpGet("{bot}/portfolio")]
    public async Task<ActionResult<PortfolioDto>> Portfolio(string bot, CancellationToken ct) =>
        bots.Get(bot) is { } b
            ? await trading.ToDtoAsync(await trading.GetPortfolioAsync(User.UserId(), PortfolioKind.Ai, ct, b.Id), ct)
            : NotFound(new { message = $"Không có AI '{bot}'." });

    /// <summary>Lưu cấu hình chơi: tự động, lịch theo phiên, tỷ trọng, số mã, tiền mặt tối thiểu, cắt lỗ/chốt lời, phạm vi mã, phong cách, chỉ dẫn.</summary>
    [Authorize(Policy = "Admin")]
    [HttpPut("{bot}/settings")]
    public async Task<ActionResult<PortfolioDto>> Settings(string bot, AiSettingsRequest req, CancellationToken ct)
    {
        if (bots.Get(bot) is not { } b) return NotFound(new { message = $"Không có AI '{bot}'." });
        var cfg = req.Config.Normalize();
        var p = await trading.GetPortfolioAsync(User.UserId(), PortfolioKind.Ai, ct, b.Id);
        p.AutoTrade = req.AutoTrade;
        p.RiskLevel = cfg.RiskLevel;
        p.AiConfigJson = cfg.ToJson();
        await db.SaveChangesAsync(ct);
        cache.Clear(p.Id); // cấu hình mới → lượt sau phân tích lại
        return await trading.ToDtoAsync(p, ct);
    }

    /// <summary>Bật lại AI sau khi cầu dao an toàn ngắt.</summary>
    [Authorize(Policy = "Admin")]
    [HttpPost("{bot}/resume")]
    public async Task<ActionResult<PortfolioDto>> Resume(string bot, CancellationToken ct)
    {
        if (bots.Get(bot) is not { } b) return NotFound(new { message = $"Không có AI '{bot}'." });
        var p = await trading.GetPortfolioAsync(User.UserId(), PortfolioKind.Ai, ct, b.Id);
        p.PausedUntil = null;
        p.PauseReason = null;
        await db.SaveChangesAsync(ct);
        return await trading.ToDtoAsync(p, ct);
    }

    /// <summary>Cho AI chơi ngay một lượt (đọc tin + bảng giá → danh mục mục tiêu → khớp lệnh).</summary>
    [Authorize(Policy = "Admin")]
    [HttpPost("{bot}/run")]
    public async Task<ActionResult<AiRunDto>> Run(string bot, CancellationToken ct)
    {
        if (bots.Get(bot) is not { } b) return NotFound(new { message = $"Không có AI '{bot}'." });
        if (!b.IsActive) return BadRequest(new { message = $"{b.Name} chưa hoạt động: {b.DisabledReason}" });
        return await ai.RunForUserAsync(User.UserId(), b, ct);
    }

    [HttpGet("{bot}/runs")]
    public async Task<ActionResult<IEnumerable<AiRunDto>>> Runs(string bot, [FromQuery] int take = 20, CancellationToken ct = default)
    {
        if (bots.Get(bot) is not { } b) return NotFound(new { message = $"Không có AI '{bot}'." });
        var p = await trading.GetPortfolioAsync(User.UserId(), PortfolioKind.Ai, ct, b.Id);
        var runs = await db.AiRuns.AsNoTracking().Where(r => r.PortfolioId == p.Id)
            .OrderByDescending(r => r.CreatedAt).Take(Math.Clamp(take, 1, 100)).ToListAsync(ct);
        return runs.Select(AiTraderService.ToDto).ToList();
    }

    /// <summary>Nhật ký của AI: kế hoạch ngày, tổng kết sau phiên, bài học sau khi đóng vị thế.</summary>
    [HttpGet("{bot}/journal")]
    public async Task<ActionResult<IEnumerable<AiJournalDto>>> Journal(string bot, [FromQuery] int take = 40, CancellationToken ct = default)
    {
        if (bots.Get(bot) is not { } b) return NotFound(new { message = $"Không có AI '{bot}'." });
        var p = await trading.GetPortfolioAsync(User.UserId(), PortfolioKind.Ai, ct, b.Id);
        return await db.AiJournal.AsNoTracking().Where(j => j.PortfolioId == p.Id)
            .OrderByDescending(j => j.CreatedAt).Take(Math.Clamp(take, 1, 200))
            .Select(j => new AiJournalDto(j.Id, j.CreatedAt, j.Kind, j.Symbol, j.Text, j.AiRunId))
            .ToListAsync(ct);
    }

    /// <summary>Lịch sử trò chuyện với một AI.</summary>
    [HttpGet("{bot}/chat")]
    public async Task<ActionResult<List<ChatMessageDto>>> ChatHistory(string bot, CancellationToken ct) =>
        bots.Get(bot) is { } b ? await chat.HistoryAsync(User.UserId(), b.Id, ct) : NotFound(new { message = $"Không có AI '{bot}'." });

    /// <summary>Hỏi AI một câu: AI trả lời dựa trên danh mục, lệnh, trí nhớ của nó, bảng giá, tin tức và danh mục của bạn.</summary>
    [HttpPost("{bot}/chat")]
    public async Task<ActionResult<ChatReplyDto>> Chat(string bot, ChatRequest req, CancellationToken ct)
    {
        if (bots.Get(bot) is not { } b) return NotFound(new { message = $"Không có AI '{bot}'." });
        if (!b.IsActive) return BadRequest(new { message = $"{b.Name} chưa hoạt động: {b.DisabledReason}" });
        var text = (req.Message ?? "").Trim();
        if (text.Length == 0) return BadRequest(new { message = "Nhập câu hỏi." });
        if (text.Length > AiChatService.MaxMessageLength) return BadRequest(new { message = $"Câu hỏi tối đa {AiChatService.MaxMessageLength} ký tự." });
        try { return await chat.AskAsync(User.UserId(), b, text, ct); }
        catch (AiProviderException ex) { return StatusCode(502, new { message = ex.Message }); }
    }

    [HttpDelete("{bot}/chat")]
    public async Task<IActionResult> ClearChat(string bot, CancellationToken ct)
    {
        if (bots.Get(bot) is not { } b) return NotFound(new { message = $"Không có AI '{bot}'." });
        await chat.ClearAsync(User.UserId(), b.Id, ct);
        return NoContent();
    }

    /// <summary>Thêm một dòng vào "chỉ dẫn của bạn" trong cấu hình AI — lượt chơi sau AI sẽ làm theo.</summary>
    [Authorize(Policy = "Admin")]
    [HttpPost("{bot}/instructions")]
    public async Task<ActionResult<PortfolioDto>> AddInstruction(string bot, AddInstructionRequest req, CancellationToken ct)
    {
        if (bots.Get(bot) is not { } b) return NotFound(new { message = $"Không có AI '{bot}'." });
        var line = (req.Text ?? "").Trim().ReplaceLineEndings(" ");
        if (line.Length == 0) return BadRequest(new { message = "Chỉ dẫn trống." });
        var p = await trading.GetPortfolioAsync(User.UserId(), PortfolioKind.Ai, ct, b.Id);
        var cfg = AiPlayConfig.Parse(p.AiConfigJson);
        var merged = string.IsNullOrWhiteSpace(cfg.Instructions) ? "- " + line : cfg.Instructions.TrimEnd() + "\n- " + line;
        if (merged.Length > 1000)
            return BadRequest(new { message = "Chỉ dẫn đã gần đầy (tối đa 1000 ký tự). Vào Cấu hình AI để rút gọn bớt rồi thử lại." });
        cfg.Instructions = merged;
        p.AiConfigJson = cfg.Normalize().ToJson();
        await db.SaveChangesAsync(ct);
        cache.Clear(p.Id);
        return await trading.ToDtoAsync(p, ct);
    }

    [HttpGet("compare")]
    public Task<CompareDto> Compare(CancellationToken ct) => perf.CompareAsync(User.UserId(), ct);
}
