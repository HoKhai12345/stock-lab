using System.ComponentModel.DataAnnotations;

namespace StockAI.Api.Dtos;


public record StockDto(string Symbol, string Name, string Exchange, string Industry,
    decimal RefPrice, decimal Ceiling, decimal Floor, decimal Price, decimal Open, decimal High, decimal Low,
    decimal Change, decimal ChangePercent, long Volume, DateTime UpdatedAt);

public record CandleDto(DateOnly Date, decimal Open, decimal High, decimal Low, decimal Close, long Volume);
public record IndexDto(string Name, decimal Value, decimal Change, decimal ChangePercent, int Advancers, int Decliners, int Unchanged);
public record NewsDto(long Id, string? Symbol, string Title, string Summary, string Source, string? Url, double Sentiment, DateTime PublishedAt);

/// <summary>Lô cổ phiếu đã mua nhưng chưa về tài khoản (T+2).</summary>
public record PendingLotDto(long Quantity, DateTime SettleAt);

/// <summary>Quantity = tổng; Available = đã về, bán được; Pending = đang chờ về (T+2).</summary>
public record HoldingDto(string Symbol, long Quantity, long Available, long Pending, List<PendingLotDto> PendingLots,
    decimal AvgPrice, decimal MarketPrice, decimal MarketValue, decimal UnrealizedPnl, decimal UnrealizedPnlPercent,
    DateTime? OpenedAt, string? Thesis, decimal? StopPrice, decimal? TargetPrice, int? HorizonDays);

/// <summary>Cash = tổng tiền (kể cả tiền bán chờ về); BuyingPower = tiền dùng mua được ngay; PendingCash = tiền bán chờ về T+2.</summary>
public record PortfolioDto(int Id, string Kind, decimal InitialCash, decimal Cash, decimal BuyingPower, decimal PendingCash,
    decimal Equity, decimal Pnl, decimal ReturnPercent, List<HoldingDto> Holdings,
    bool AutoTrade, string RiskLevel, DateTime? LastAiRunAt, StockAI.Api.Services.Ai.AiPlayConfig? Config,
    DateTime? PausedUntil = null, string? PauseReason = null, decimal ReservedCash = 0, int OpenOrders = 0);

public record PlaceOrderRequest([Required] string Symbol, [Required] string Side, [Range(100, 500_000)] long Quantity);

/// <summary>Đặt lệnh chờ: Type = LO (cần Price) | ATO | ATC.</summary>
public record PlacePendingOrderRequest([Required] string Symbol, [Required] string Side, [Required] string Type,
    [Range(100, 500_000)] long Quantity, decimal? Price);
public record OrderDto(long Id, string Symbol, string Side, string Type, long Quantity, decimal? LimitPrice, DateOnly TradeDate,
    string Status, DateTime CreatedAt, DateTime UpdatedAt, decimal? FilledPrice, long? TradeId, string? Message, decimal Reserved);
public record TradeDto(long Id, string Symbol, string Side, long Quantity, decimal Price, decimal Fee,
    decimal? RealizedPnl, string? Note, long? AiRunId, DateTime CreatedAt, DateTime SettleAt);

/// <summary>Phiên giao dịch hiện tại và luật thanh toán.</summary>
public record SessionDto(DateTime TimeVn, string Session, bool IsTradingTime, bool EnforceSessionHours,
    int SettlementDays, string SettlementTime, DateOnly NextTradingDay);

public record AiSettingsRequest(bool AutoTrade, [Required] StockAI.Api.Services.Ai.AiPlayConfig Config);
public record AiDecisionDto(string Symbol, string Action, long Quantity, string Reason, double Confidence,
    bool Executed, string? Error);
public record AiTargetDto(string Symbol, double Weight, string Reason, double Confidence,
    string? Thesis, decimal? StopLoss, decimal? TakeProfit, int? HorizonDays);
public record AiRunDto(long Id, DateTime CreatedAt, string Engine, string Model, string Phase, string NewsDigest,
    string MarketView, List<AiTargetDto> Targets, List<AiDecisionDto> Decisions, string? Error);
/// <summary>Lệnh đã khớp để đánh dấu trên biểu đồ. Who = human | id AI.</summary>
public record ChartTradeDto(long Id, DateTime Time, string Side, long Quantity, decimal Price, decimal? RealizedPnl,
    string Who, string WhoName, string Color);

/// <summary>Một điểm trên biểu đồ giá. Time là UTC.</summary>
public record ChartPointDto(DateTime Time, decimal Open, decimal High, decimal Low, decimal Close, long Volume);
/// <summary>
/// Biểu đồ theo khoảng: 1D, 5D, 1M, 1Y, 5Y. BasePrice = mốc so sánh (giá tham chiếu với 1D, giá đầu kỳ với các khoảng khác).
/// Intraday = true khi điểm là nến trong ngày (cần hiện giờ:phút).
/// </summary>
public record ChartDto(string Symbol, string Range, string Resolution, bool Intraday, decimal BasePrice, decimal LastPrice,
    decimal Change, decimal ChangePercent, decimal High, decimal Low, long Volume, string Source, List<ChartPointDto> Points);

/// <summary>Lệnh kèm nguồn: "ai" (AI quyết định), "stop" (cắt lỗ/chốt lời tự động), "manual" (người chơi đặt).</summary>
public record TradeRowDto(TradeDto Trade, string Source, string? Phase);
public record TradeSummaryDto(int Buys, int Sells, decimal BuyValue, decimal SellValue, decimal Fees, decimal RealizedPnl,
    int ClosedTrades, int Wins, decimal WinRate);
public record TradePageDto(int Total, int Page, int PageSize, List<TradeRowDto> Items, TradeSummaryDto Summary, List<string> Symbols);

/// <summary>
/// Một dòng trong nhật ký hoạt động. Type: analysis | trade | stop | plan | review | lesson | error.
/// Level: info | success | warn | error.
/// </summary>
public record ActivityDto(DateTime Time, string Type, string Level, string Title, string? Detail, string? Symbol,
    long? RunId, string? Phase, List<AiDecisionDto>? Decisions);
public record ActivityPageDto(int Total, int Page, int PageSize, List<ActivityDto> Items, Dictionary<string, int> Counts);

/// <summary>Một ngày trong sổ phiên. Live = ngày hôm nay chưa chốt (tính tại thời điểm xem).</summary>
public record TradingDayDto(DateOnly Date, bool Final, bool Live, decimal StartEquity, decimal EndEquity, decimal DayPnl,
    decimal DayChangePercent, decimal ReturnPercent, decimal? IndexChangePercent, decimal Cash, decimal BuyingPower,
    decimal PendingCash, decimal HoldingsValue, int Buys, int Sells, decimal BuyValue, decimal SellValue, decimal Fees,
    decimal RealizedPnl, int AiRuns, int AiErrors, string? DayPlan, string? Review);

public record DayHoldingDto(string Symbol, long Quantity, decimal AvgPrice, decimal ClosePrice, decimal Value,
    decimal PnlPercent, decimal? StopPrice, decimal? TargetPrice, string? Thesis);

public record TradingDayDetailDto(TradingDayDto Day, List<DayHoldingDto> Holdings, List<TradeDto> Trades,
    List<AiRunDto> Runs, List<AiJournalDto> Journal);

public record AiJournalDto(long Id, DateTime CreatedAt, string Kind, string? Symbol, string Text, long? AiRunId);
public record AiBotDto(string Id, string Name, string Provider, string Model, string Color, bool Active, string? DisabledReason);

public record EquityPointDto(DateTime Time, decimal Equity);
/// <summary>Id = "human" hoặc id của AI.</summary>
public record PerformanceDto(string Id, string Name, string Color, decimal Equity, decimal ReturnPercent, int TradeCount,
    int ClosedTrades, double WinRate, decimal RealizedPnl, decimal MaxDrawdownPercent, List<EquityPointDto> Curve);
/// <summary>Các đấu thủ xếp theo lợi nhuận giảm dần.</summary>
public record CompareDto(List<PerformanceDto> Participants, string LeaderId, string Verdict);

/// <summary>Một lệnh khớp trong vòng đời vị thế.</summary>
public record PositionEventDto(long Id, DateTime Time, string Side, long Quantity, decimal Price, decimal Fee,
    decimal? RealizedPnl, string? Note, long QuantityAfter);

/// <summary>
/// Một vị thế = một vòng mua → (mua thêm/bán bớt) → bán hết. Open = đang giữ.
/// TotalPnl = lãi/lỗ đã chốt + lãi/lỗ tạm tính của phần còn giữ.
/// </summary>
public record PositionDto(string Symbol, string Name, bool Open, DateTime OpenedAt, DateTime? ClosedAt, int DaysHeld,
    long Quantity, long MaxQuantity, long BoughtQuantity, long SoldQuantity,
    decimal AvgBuyPrice, decimal? AvgSellPrice, decimal? MarketPrice, decimal BuyValue, decimal SellValue, decimal Fees,
    decimal RealizedPnl, decimal? UnrealizedPnl, decimal TotalPnl, decimal? TotalPnlPercent, List<PositionEventDto> Events);

public record PositionSummaryDto(int OpenCount, int ClosedCount, int WinCount, int LossCount,
    decimal RealizedPnl, decimal UnrealizedPnl, List<PositionDto> Positions);

public record ChatMessageDto(long Id, string Role, string Content, DateTime CreatedAt);
public record ChatRequest(string Message);
public record ChatReplyDto(ChatMessageDto Question, ChatMessageDto Answer);
public record AddInstructionRequest(string Text);
