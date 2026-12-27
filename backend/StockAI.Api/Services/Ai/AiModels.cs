namespace StockAI.Api.Services.Ai;

/// <summary>Một mã trong bảng giá, kèm chỉ báo kỹ thuật (tech).</summary>
public record AiStockContext(string Symbol, string Name, string Industry, decimal Price, decimal RefPrice,
    decimal Ceiling, decimal Floor, decimal ChangePercent, long Volume,
    decimal Return5dPercent, decimal Return20dPercent, double NewsSentiment, int NewsCount, TechSnapshot Tech);

public record AiNewsContext(string? Symbol, string Title, string Source, double Sentiment, DateTime PublishedAt);

public record AiTargetContext(string Symbol, double Weight);

/// <summary>
/// Một vị thế đang nắm giữ: Available = đã về (bán được), Pending = chờ về T+2.
/// Thesis/StopPrice/TargetPrice = kế hoạch bạn (AI) đã đặt cho vị thế này.
/// </summary>
public record AiHoldingContext(string Symbol, long Quantity, long Available, long Pending, string? NextSettleVn,
    decimal AvgPrice, decimal Price, decimal PnlPercent, double WeightPercent, int? DaysHeld,
    string? Thesis, decimal? StopPrice, decimal? TargetPrice, int? HorizonDays);

public record AiPortfolioContext(decimal Equity, decimal ReturnPercent, decimal Cash, decimal BuyingPower,
    decimal PendingCash, IReadOnlyList<AiHoldingContext> Holdings);

/// <summary>Cấu hình người dùng đặt cho AI, gửi kèm để AI tuân theo.</summary>
public record AiRulesContext(string Style, string StyleDescription, double MaxWeightPerStock, int MaxPositions,
    double MinCashPercent, double? StopLossPercent, double? TakeProfitPercent, string UserInstructions,
    IReadOnlyList<string>? AllowedSymbols);

/// <summary>Thời điểm hiện tại và vai trò của lượt này (phase).</summary>
public record AiSessionContext(DateTime TimeVn, string Session, bool IsTradingTime, bool CanTradeNow,
    string Phase, string PhaseInstruction, int SettlementDays, string SettlementTime);

/// <summary>Vị thế vừa đóng (bán) từ lượt trước: để AI rút kinh nghiệm.</summary>
public record AiClosedContext(string Symbol, long Quantity, decimal SellPrice, decimal RealizedPnl,
    decimal? RealizedPnlPercent, string? BuyReason, string? SellReason, DateTime SoldAtVn);

public record AiMemoryContext(
    string? TodayPlan,
    string? PreviousMarketView,
    IReadOnlyList<AiTargetContext> PreviousTargets,
    IReadOnlyList<AiClosedContext> RecentlyClosed,
    IReadOnlyList<string> Lessons);

/// <summary>Toàn bộ dữ liệu AI nhận trong một lượt của một danh mục.</summary>
public record AiContext(
    AiSessionContext Session,
    AiRulesContext Rules,
    AiPortfolioContext Portfolio,
    AiMemoryContext Memory,
    IReadOnlyList<AiStockContext> Market,
    IReadOnlyList<AiNewsContext> News);

public class AiPlan
{
    public string NewsDigest { get; set; } = "";
    public string MarketView { get; set; } = "";
    /// <summary>Kế hoạch trong ngày (bắt buộc ở lượt trước phiên / đầu phiên).</summary>
    public string? DayPlan { get; set; }
    /// <summary>Danh mục mục tiêu: các mã muốn nắm giữ và tỷ trọng (0..1) trên tổng tài sản; phần còn lại giữ tiền mặt.</summary>
    public List<AiTarget> Targets { get; set; } = [];
    /// <summary>Bài học rút ra từ các vị thế vừa đóng.</summary>
    public List<AiLesson> Lessons { get; set; } = [];
}

public class AiTarget
{
    public string Symbol { get; set; } = "";
    public double Weight { get; set; }
    public string Reason { get; set; } = "";
    public double Confidence { get; set; }
    /// <summary>Luận điểm nắm giữ (vì sao, kỳ vọng gì, điều gì khiến luận điểm sai).</summary>
    public string? Thesis { get; set; }
    /// <summary>Giá cắt lỗ (VND).</summary>
    public decimal? StopLoss { get; set; }
    /// <summary>Giá mục tiêu chốt lời (VND).</summary>
    public decimal? TakeProfit { get; set; }
    public int? HorizonDays { get; set; }
}

public class AiLesson
{
    public string? Symbol { get; set; }
    public string Lesson { get; set; } = "";
}

public interface IAiAdvisor
{
    Task<AiPlan> PlanAsync(AiContext context, CancellationToken ct);
}

/// <summary>Một lượt trong hội thoại. Role: user | assistant.</summary>
public record ChatTurn(string Role, string Text);

/// <summary>AI trò chuyện được với người dùng (LLM thật; Heuristic thì không).</summary>
public interface IAiChat
{
    Task<string> ChatAsync(string system, IReadOnlyList<ChatTurn> turns, CancellationToken ct);
}

/// <summary>Lỗi từ nhà cung cấp AI (key sai, hết hạn mức, model không tồn tại...).</summary>
public class AiProviderException(string message) : Exception(message)
{
    /// <summary>Lỗi tạm thời (quá tải, rate limit, mạng) — thử lại sau có thể thành công.</summary>
    public bool Transient { get; init; }
}
