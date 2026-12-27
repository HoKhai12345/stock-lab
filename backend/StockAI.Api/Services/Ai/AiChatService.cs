using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Dtos;

namespace StockAI.Api.Services.Ai;

/// <summary>
/// Trò chuyện với một AI: mỗi câu hỏi gửi kèm dữ liệu AI đang thấy (danh mục của AI, trí nhớ, quyết định gần đây,
/// bảng giá, tin tức) và danh mục của người dùng, để AI trả lời dựa trên số liệu thật thay vì bịa.
/// </summary>
public class AiChatService(AppDbContext db, TradingService trading, AiTraderService ai)
{
    public const int MaxMessageLength = 2000;
    private const int HistoryTurns = 16;
    private static readonly JsonSerializerOptions PromptJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<List<ChatMessageDto>> HistoryAsync(int userId, string botId, CancellationToken ct) =>
        (await db.AiChat.AsNoTracking().Where(m => m.UserId == userId && m.BotId == botId)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(200).ToListAsync(ct))
        .AsEnumerable().Reverse().Select(ToDto).ToList();

    public Task ClearAsync(int userId, string botId, CancellationToken ct) =>
        db.AiChat.Where(m => m.UserId == userId && m.BotId == botId).ExecuteDeleteAsync(ct);

    public async Task<ChatReplyDto> AskAsync(int userId, AiBot bot, string message, CancellationToken ct)
    {
        if (bot.Advisor is not IAiChat chat)
            throw new AiProviderException($"{bot.Name} là AI theo luật (không dùng mô hình ngôn ngữ) nên không trò chuyện được.");

        var history = await db.AiChat.AsNoTracking().Where(m => m.UserId == userId && m.BotId == bot.Id)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(HistoryTurns).ToListAsync(ct);
        history.Reverse();
        var turns = history.Select(m => new ChatTurn(m.Role, m.Content)).ToList();
        turns.Add(new ChatTurn("user", message));

        var system = await SystemPromptAsync(userId, bot, ct);
        var answer = (await chat.ChatAsync(system, turns, ct)).Trim();
        if (answer.Length == 0) throw new AiProviderException($"{bot.Name} trả lời rỗng.");

        var now = DateTime.UtcNow;
        var q = new AiChatMessage { UserId = userId, BotId = bot.Id, Role = "user", Content = message, CreatedAt = now };
        var a = new AiChatMessage { UserId = userId, BotId = bot.Id, Role = "assistant", Content = answer, CreatedAt = now.AddMilliseconds(1) };
        db.AiChat.AddRange(q, a);
        await db.SaveChangesAsync(ct);
        return new ChatReplyDto(ToDto(q), ToDto(a));
    }

    private async Task<string> SystemPromptAsync(int userId, AiBot bot, CancellationToken ct)
    {
        var aiPortfolio = await trading.GetPortfolioAsync(userId, PortfolioKind.Ai, ct, bot.Id);
        var context = await ai.BuildContextForChatAsync(aiPortfolio, ct);

        var recentRuns = await db.AiRuns.AsNoTracking()
            .Where(r => r.PortfolioId == aiPortfolio.Id && r.Engine != AiTraderService.RulesEngine)
            .OrderByDescending(r => r.CreatedAt).Take(3).ToListAsync(ct);
        var recentTrades = await db.Trades.AsNoTracking().Where(t => t.PortfolioId == aiPortfolio.Id)
            .OrderByDescending(t => t.CreatedAt).Take(20).ToListAsync(ct);

        var human = await trading.ToDtoAsync(await trading.GetPortfolioAsync(userId, PortfolioKind.Human, ct), ct);
        var humanTrades = await db.Trades.AsNoTracking().Where(t => t.PortfolioId == human.Id)
            .OrderByDescending(t => t.CreatedAt).Take(15).ToListAsync(ct);

        var data = new
        {
            ai = context,
            aiRecentRuns = recentRuns.Select(r => new
            {
                timeVn = PriceRules.ToVn(r.CreatedAt), phase = SessionPhase.NameOf(r.Phase), r.MarketView, r.NewsDigest, error = r.Error,
                decisions = AiTraderService.ToDto(r).Decisions.Select(d => new { d.Symbol, d.Action, d.Quantity, d.Reason, d.Executed }),
            }),
            aiRecentTrades = recentTrades.Select(TradeLine),
            userPortfolio = new
            {
                human.Equity, human.ReturnPercent, human.Cash, human.BuyingPower, human.PendingCash,
                holdings = human.Holdings.Select(h => new
                {
                    h.Symbol, h.Quantity, h.Available, h.Pending, h.AvgPrice, h.MarketPrice, h.UnrealizedPnl, h.UnrealizedPnlPercent,
                }),
            },
            userRecentTrades = humanTrades.Select(TradeLine),
        };

        return $"""
            Bạn là "{bot.Name}", một AI đang chơi cổ phiếu Việt Nam (sàn HOSE) bằng TIỀN ẢO trong ứng dụng giả lập StockAI,
            thi đấu với chính người dùng đang trò chuyện với bạn. Người dùng hỏi để hiểu bạn đang làm gì: danh mục của bạn,
            vì sao bạn mua/bán, kế hoạch, nhận định thị trường, tin tức; hoặc xin ý kiến về danh mục của chính họ.

            Cách trả lời:
            - Tiếng Việt, xưng "mình", ngắn gọn, đi thẳng vào câu hỏi; dùng gạch đầu dòng khi liệt kê.
            - CHỈ dựa vào dữ liệu JSON bên dưới (giá, danh mục, lệnh, tin, chỉ báo). Không có dữ liệu thì nói rõ là không có, KHÔNG bịa số.
            - Khi nói về giá dùng đơn vị đồng (VND), ví dụ 47.600đ; thời gian theo giờ Việt Nam.
            - Lý do mua/bán của bạn nằm ở aiRecentTrades[].note và aiRecentRuns[].decisions; luận điểm vị thế ở ai.portfolio.holdings[].thesis.
            - Bạn KHÔNG đặt lệnh trong cuộc trò chuyện. Nếu người dùng muốn bạn đổi cách chơi (tránh mã nào, giữ nhiều tiền mặt hơn...),
              hãy xác nhận và nhắc họ bấm "📌 Ghi thành chỉ dẫn" dưới tin nhắn của họ để lượt chơi sau bạn làm theo.
            - Đây là trò chơi giả lập; chỉ khi người dùng hỏi về đầu tư tiền thật mới nhắc rằng đây không phải lời khuyên đầu tư.

            Dữ liệu hiện tại (JSON, cập nhật đến lúc người dùng hỏi):
            {JsonSerializer.Serialize(data, PromptJson)}
            """;
    }

    private static object TradeLine(Trade t) => new
    {
        timeVn = PriceRules.ToVn(t.CreatedAt).ToString("HH:mm dd/MM/yyyy"),
        side = t.Side == OrderSide.Buy ? "MUA" : "BÁN",
        t.Symbol, t.Quantity, t.Price, t.RealizedPnl, note = t.Note,
    };

    private static ChatMessageDto ToDto(AiChatMessage m) => new(m.Id, m.Role, m.Content, m.CreatedAt);
}
