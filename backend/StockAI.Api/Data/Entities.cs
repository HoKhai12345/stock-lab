namespace StockAI.Api.Data;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    // Phân quyền — do service StockAI.Auth ghi, API chính chỉ đọc
    public string Role { get; set; } = "User";
    public bool IsLocked { get; set; }
    public int TokenVersion { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public List<Portfolio> Portfolios { get; set; } = [];
}

public class Stock
{
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string Exchange { get; set; } = "HOSE";
    public string Industry { get; set; } = "";
    /// <summary>Giá tham chiếu (đóng cửa phiên trước).</summary>
    public decimal RefPrice { get; set; }
    public decimal Price { get; set; }
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public long Volume { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class PriceCandle
{
    public long Id { get; set; }
    public string Symbol { get; set; } = "";
    public DateOnly Date { get; set; }
    public decimal Open { get; set; }
    public decimal High { get; set; }
    public decimal Low { get; set; }
    public decimal Close { get; set; }
    public long Volume { get; set; }
}

/// <summary>Demo: tài khoản tập chơi của người dùng — khớp lệnh 24/7, T+0, không tính thi đấu với AI.</summary>
public enum PortfolioKind { Human = 0, Ai = 1, Demo = 2 }

public class Portfolio
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public PortfolioKind Kind { get; set; }
    /// <summary>Id của AI sở hữu danh mục (gemini, chatgpt, heuristic...); rỗng với danh mục người chơi.</summary>
    public string AiBot { get; set; } = "";
    public decimal InitialCash { get; set; }
    public decimal Cash { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Chỉ dùng cho portfolio AI
    public bool AutoTrade { get; set; } = true;
    /// <summary>conservative | balanced | aggressive</summary>
    public string RiskLevel { get; set; } = "balanced";
    public DateTime? LastAiRunAt { get; set; }
    /// <summary>Cấu hình chơi của AI do người dùng đặt (AiPlayConfig dạng JSON).</summary>
    public string AiConfigJson { get; set; } = "{}";
    /// <summary>Cầu dao an toàn: AI tạm dừng giao dịch tới thời điểm này (null = đang chạy).</summary>
    public DateTime? PausedUntil { get; set; }
    public string? PauseReason { get; set; }

    public List<Holding> Holdings { get; set; } = [];
}

public enum OrderType { LO = 0, ATO = 1, ATC = 2 }
public enum OrderStatus { Pending = 0, Filled = 1, Cancelled = 2, Expired = 3, Rejected = 4 }

/// <summary>
/// Lệnh chờ khớp (lệnh thị trường khớp ngay nên không cần lưu ở đây):
/// - LO: giới hạn giá, khớp khi giá thị trường chạm/vượt giá đặt (mua: giá ≤ giá đặt; bán: giá ≥ giá đặt).
/// - ATO: khớp ở giá mở cửa (9:15). ATC: khớp ở giá đóng cửa (14:45).
/// Lệnh có hiệu lực trong ngày giao dịch TradeDate, hết phiên chưa khớp thì hết hạn.
/// Khi chờ, lệnh mua giữ (phong toả) tiền, lệnh bán giữ cổ phiếu.
/// </summary>
public class Order
{
    public long Id { get; set; }
    public int PortfolioId { get; set; }
    public string Symbol { get; set; } = "";
    public OrderSide Side { get; set; }
    public OrderType Type { get; set; }
    public long Quantity { get; set; }
    /// <summary>Giá đặt (LO); null với ATO/ATC.</summary>
    public decimal? LimitPrice { get; set; }
    public DateOnly TradeDate { get; set; }
    public OrderStatus Status { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public long? TradeId { get; set; }
    public decimal? FilledPrice { get; set; }
    /// <summary>Lý do huỷ / từ chối / hết hạn.</summary>
    public string? Message { get; set; }
    public string? Note { get; set; }
}

/// <summary>Cảnh báo giá do người dùng đặt. Kind: above | below | changeUp | changeDown | volume.</summary>
public class PriceAlert
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public string Symbol { get; set; } = "";
    public string Kind { get; set; } = "above";
    /// <summary>Giá (above/below), % (changeUp/changeDown) hoặc số lần khối lượng TB 20 phiên (volume).</summary>
    public decimal Value { get; set; }
    public string? Note { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? TriggeredAt { get; set; }
    public decimal? TriggeredPrice { get; set; }
}

/// <summary>Thông báo trong app (chuông). Kind: alert | order | ai | breaker | system.</summary>
public class Notification
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public string Kind { get; set; } = "system";
    public string Title { get; set; } = "";
    public string? Body { get; set; }
    /// <summary>Đường dẫn trong app để mở khi bấm (vd /stock/FPT).</summary>
    public string? Link { get; set; }
    public bool Read { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Holding
{
    public int Id { get; set; }
    public int PortfolioId { get; set; }
    public string Symbol { get; set; } = "";
    public long Quantity { get; set; }
    public decimal AvgPrice { get; set; }
    public DateTime? OpenedAt { get; set; }

    // Kế hoạch vị thế do AI đặt (chỉ danh mục AI)
    /// <summary>Luận điểm: vì sao nắm giữ, kỳ vọng gì.</summary>
    public string? Thesis { get; set; }
    /// <summary>Giá cắt lỗ riêng của vị thế: giá ≤ mức này → hệ thống tự bán phần đã về.</summary>
    public decimal? StopPrice { get; set; }
    /// <summary>Giá mục tiêu: giá ≥ mức này → hệ thống tự chốt lời phần đã về.</summary>
    public decimal? TargetPrice { get; set; }
    public int? HorizonDays { get; set; }
    public DateTime? PlanUpdatedAt { get; set; }
}

public enum OrderSide { Buy = 0, Sell = 1 }

public class Trade
{
    public long Id { get; set; }
    public int PortfolioId { get; set; }
    public string Symbol { get; set; } = "";
    public OrderSide Side { get; set; }
    public long Quantity { get; set; }
    public decimal Price { get; set; }
    public decimal Fee { get; set; }
    /// <summary>Lãi/lỗ đã chốt (chỉ với lệnh bán).</summary>
    public decimal? RealizedPnl { get; set; }
    public string? Note { get; set; }
    public long? AiRunId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>
    /// Thời điểm thanh toán T+2: lệnh mua → cổ phiếu về tài khoản (mới bán được);
    /// lệnh bán → tiền về tài khoản (mới dùng mua được).
    /// </summary>
    public DateTime SettleAt { get; set; } = DateTime.UtcNow;
}

public class NewsArticle
{
    public long Id { get; set; }
    public string? Symbol { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Source { get; set; } = "";
    /// <summary>Link bài gốc (tin RSS); null với tin mô phỏng.</summary>
    public string? Url { get; set; }
    /// <summary>-1 (rất tiêu cực) .. 1 (rất tích cực)</summary>
    public double Sentiment { get; set; }
    public DateTime PublishedAt { get; set; } = DateTime.UtcNow;
}

public class AiRun
{
    public long Id { get; set; }
    public int PortfolioId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>"claude" hoặc "heuristic"</summary>
    public string Engine { get; set; } = "heuristic";
    public string Model { get; set; } = "";
    public string NewsDigest { get; set; } = "";
    public string MarketView { get; set; } = "";
    public string DecisionsJson { get; set; } = "[]";
    /// <summary>Danh mục mục tiêu AI đề xuất (mã + tỷ trọng), JSON.</summary>
    public string TargetsJson { get; set; } = "[]";
    public string? Error { get; set; }
    /// <summary>Vai trò của lượt theo thời điểm: premarket, opening, morning, lunch, afternoon, closing, postmarket, holiday.</summary>
    public string Phase { get; set; } = "";
}

/// <summary>
/// Sổ phiên giao dịch: tổng kết mỗi ngày giao dịch của một danh mục (AI hoặc người chơi).
/// Final = chốt lúc đóng cửa với danh mục thật; false = dựng lại sau từ snapshot (không có danh mục cuối ngày).
/// </summary>
public class TradingDay
{
    public long Id { get; set; }
    public int PortfolioId { get; set; }
    public DateOnly Date { get; set; }
    public decimal StartEquity { get; set; }
    public decimal EndEquity { get; set; }
    public decimal DayPnl { get; set; }
    public decimal DayChangePercent { get; set; }
    /// <summary>Lợi nhuận luỹ kế so với vốn ban đầu.</summary>
    public decimal ReturnPercent { get; set; }
    /// <summary>% thay đổi bình quân rổ BQ-35 trong ngày, để so sánh.</summary>
    public decimal? IndexChangePercent { get; set; }
    public decimal Cash { get; set; }
    public decimal BuyingPower { get; set; }
    public decimal PendingCash { get; set; }
    public decimal HoldingsValue { get; set; }
    public int Buys { get; set; }
    public int Sells { get; set; }
    public decimal BuyValue { get; set; }
    public decimal SellValue { get; set; }
    public decimal Fees { get; set; }
    public decimal RealizedPnl { get; set; }
    public int AiRuns { get; set; }
    public int AiErrors { get; set; }
    /// <summary>Danh mục cuối ngày (JSON).</summary>
    public string HoldingsJson { get; set; } = "[]";
    public string? DayPlan { get; set; }
    public string? Review { get; set; }
    public bool Final { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Nhật ký của AI: kế hoạch ngày, tổng kết phiên, bài học sau khi đóng vị thế.</summary>
public class AiJournalEntry
{
    public long Id { get; set; }
    public int PortfolioId { get; set; }
    public long? AiRunId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>plan | review | lesson</summary>
    public string Kind { get; set; } = "";
    public string? Symbol { get; set; }
    public string Text { get; set; } = "";
}

public class PortfolioSnapshot
{
    public long Id { get; set; }
    public int PortfolioId { get; set; }
    public DateTime Time { get; set; }
    public decimal Equity { get; set; }
}

public class WatchlistItem
{
    public int UserId { get; set; }
    public string Symbol { get; set; } = "";
}

/// <summary>Một tin nhắn trong cuộc trò chuyện giữa người dùng và một AI. Role: user | assistant.</summary>
public class AiChatMessage
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public string BotId { get; set; } = "";
    public string Role { get; set; } = "";
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Giao dịch THẬT người dùng tự nhập tay (sao kê từ công ty chứng khoán) để theo dõi / phân tích — không khớp lệnh gì cả.</summary>
public class RealTrade
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public string Symbol { get; set; } = "";
    public OrderSide Side { get; set; }
    public long Quantity { get; set; }
    public decimal Price { get; set; }
    /// <summary>Phí môi giới (VND).</summary>
    public decimal Fee { get; set; }
    /// <summary>Thuế bán (VND, thường 0,1% giá trị bán).</summary>
    public decimal Tax { get; set; }
    public DateOnly TradeDate { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Nạp (+) / rút (−) tiền ở tài khoản chứng khoán thật, cổ tức tiền mặt (+) — để tính tiền mặt và lãi/lỗ tổng.</summary>
public class RealCashFlow
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    /// <summary>deposit | withdraw | dividend | other</summary>
    public string Kind { get; set; } = "deposit";
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Thông tin tài khoản thật do người dùng tự nhập: tổng tài sản đọc từ app công ty chứng khoán.</summary>
public class RealAccount
{
    public int UserId { get; set; }
    /// <summary>Tổng tài sản (tiền + cổ phiếu) người dùng nhập; null = tự tính từ nạp/rút.</summary>
    public decimal? TotalAssets { get; set; }
    /// <summary>Ngày nhập tổng tài sản: lệnh / nạp rút SAU ngày này được cộng trừ tiếp vào tiền mặt.</summary>
    public DateOnly? TotalAssetsDate { get; set; }
    /// <summary>Giá trị cổ phiếu (theo giá lúc nhập) để suy ra tiền mặt = tổng tài sản − giá trị cổ phiếu.</summary>
    public decimal HoldingsValueAtSet { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Kế hoạch của người dùng cho một mã đang giữ (danh mục thật): điểm cắt lỗ, mục tiêu, luận điểm.</summary>
public class RealPlan
{
    public int UserId { get; set; }
    public string Symbol { get; set; } = "";
    public decimal? StopPrice { get; set; }
    public decimal? TargetPrice { get; set; }
    public string? Thesis { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
