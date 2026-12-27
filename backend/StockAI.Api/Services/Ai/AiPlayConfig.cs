using System.Text.Json;

namespace StockAI.Api.Services.Ai;

/// <summary>
/// Cấu hình chơi của một AI trong danh mục của một người dùng (người dùng tự đặt trong AI Arena).
/// Phần trăm lưu dạng số % (vd 25 = 25%).
/// </summary>
public class AiPlayConfig
{
    /// <summary>conservative | balanced | aggressive | custom — chỉ là nhãn mẫu cho giao diện.</summary>
    public string RiskLevel { get; set; } = "balanced";
    /// <summary>Tỷ trọng tối đa mỗi mã (% tổng tài sản).</summary>
    public double MaxWeightPercent { get; set; } = 25;
    /// <summary>Số mã nắm giữ tối đa.</summary>
    public int MaxPositions { get; set; } = 5;
    /// <summary>Luôn giữ tối thiểu bấy nhiêu % tài sản bằng tiền mặt.</summary>
    public double MinCashPercent { get; set; } = 5;
    /// <summary>Tự cắt lỗ khi một mã lỗ quá X% so với giá vốn (null = tắt). Chỉ bán được phần CP đã về.</summary>
    public double? StopLossPercent { get; set; } = 7;
    /// <summary>Tự chốt lời khi một mã lãi quá X% (null = tắt).</summary>
    public double? TakeProfitPercent { get; set; } = 20;
    /// <summary>all | watchlist | custom — phạm vi mã AI được mua.</summary>
    public string Universe { get; set; } = "all";
    /// <summary>Danh sách mã khi Universe = custom.</summary>
    public List<string> Symbols { get; set; } = [];
    /// <summary>short (lướt T+) | swing (vài tuần) | position (trung hạn) | value (giá trị dài hạn).</summary>
    public string Style { get; set; } = "swing";
    /// <summary>Chỉ dẫn thêm cho AI (tiếng Việt), vd "ưu tiên ngân hàng, tránh bất động sản".</summary>
    public string Instructions { get; set; } = "";
    /// <summary>Giờ AI chạy trong ngày giao dịch (giờ VN, HH:mm, 08:00–16:00). Mặc định: trước phiên, đầu phiên, phiên chiều, trước ATC, sau phiên.</summary>
    public List<string> Schedule { get; set; } = ["08:45", "09:20", "13:15", "14:20", "15:00"];

    // ---- Cầu dao an toàn (null/0 = tắt) ----
    /// <summary>Tài sản giảm quá X% so với đầu ngày → AI dừng mua/bán tới phiên sau.</summary>
    public double? MaxDailyLossPercent { get; set; } = 5;
    /// <summary>Tài sản giảm quá X% so với đỉnh cao nhất → AI dừng hẳn, chờ bạn bật lại.</summary>
    public double? MaxDrawdownPercent { get; set; } = 20;
    /// <summary>Số lệnh AI tối đa mỗi ngày (không tính lệnh cắt lỗ/chốt lời tự động).</summary>
    public int MaxTradesPerDay { get; set; } = 20;
    /// <summary>Số lượt AI lỗi liên tiếp → dừng tới phiên sau.</summary>
    public int MaxErrorsInRow { get; set; } = 5;
    /// <summary>Giới hạn thanh khoản: mỗi lệnh tối đa X% khối lượng giao dịch bình quân 20 phiên của mã.</summary>
    public double MaxVolumePercent { get; set; } = 5;

    public static readonly string[] Styles = ["short", "swing", "position", "value"];
    public static readonly string[] Universes = ["all", "watchlist", "custom"];

    public static string StyleText(string style) => style switch
    {
        "short" => "Lướt sóng ngắn hạn: mua theo động lượng/tin tức, chốt nhanh ngay khi cổ phiếu về (chiều T+2), chấp nhận giao dịch nhiều hơn.",
        "position" => "Trung hạn (1–3 tháng): chọn doanh nghiệp có câu chuyện tăng trưởng, ít giao dịch, chịu được dao động ngắn hạn.",
        "value" => "Đầu tư giá trị dài hạn: ưu tiên doanh nghiệp đầu ngành, định giá hợp lý; rất ít giao dịch, không phản ứng với nhiễu ngắn hạn.",
        _ => "Swing trading (vài ngày đến vài tuần): kết hợp xu hướng giá và tin tức, giữ vị thế khi xu hướng còn.",
    };

    public static AiPlayConfig Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "{}") return new AiPlayConfig();
        try { return (JsonSerializer.Deserialize<AiPlayConfig>(json, LlmPrompt.Json) ?? new AiPlayConfig()).Normalize(); }
        catch (JsonException) { return new AiPlayConfig(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, LlmPrompt.Json);

    /// <summary>Đưa mọi giá trị về khoảng hợp lệ.</summary>
    public AiPlayConfig Normalize()
    {
        MaxWeightPercent = Math.Round(Math.Clamp(MaxWeightPercent, 5, 100), 1);
        MaxPositions = Math.Clamp(MaxPositions, 1, 15);
        MinCashPercent = Math.Round(Math.Clamp(MinCashPercent, 0, 90), 1);
        StopLossPercent = StopLossPercent is > 0 ? Math.Round(Math.Clamp(StopLossPercent.Value, 1, 50), 1) : null;
        TakeProfitPercent = TakeProfitPercent is > 0 ? Math.Round(Math.Clamp(TakeProfitPercent.Value, 1, 300), 1) : null;
        MaxDailyLossPercent = MaxDailyLossPercent is > 0 ? Math.Round(Math.Clamp(MaxDailyLossPercent.Value, 0.5, 50), 1) : null;
        MaxDrawdownPercent = MaxDrawdownPercent is > 0 ? Math.Round(Math.Clamp(MaxDrawdownPercent.Value, 1, 90), 1) : null;
        MaxTradesPerDay = Math.Clamp(MaxTradesPerDay, 1, 200);
        MaxErrorsInRow = Math.Clamp(MaxErrorsInRow, 1, 50);
        MaxVolumePercent = Math.Round(Math.Clamp(MaxVolumePercent, 0.1, 100), 1);
        if (!Universes.Contains(Universe)) Universe = "all";
        if (!Styles.Contains(Style)) Style = "swing";
        if (RiskLevel is not ("conservative" or "balanced" or "aggressive" or "custom")) RiskLevel = "custom";
        Symbols = Symbols.Select(s => s.Trim().ToUpperInvariant()).Where(s => s.Length is > 0 and <= 10).Distinct().Take(50).ToList();
        Instructions = (Instructions ?? "").Trim();
        if (Instructions.Length > 1000) Instructions = Instructions[..1000];
        Schedule = Schedule
            .Select(s => TimeOnly.TryParse(s, out var t) ? t : (TimeOnly?)null)
            .Where(t => t is { } x && IsScheduleTime(x))
            .Select(t => t!.Value).Distinct().Order().Take(8)
            .Select(t => t.ToString("HH:mm")).ToList();
        return this;
    }

    /// <summary>Mốc lịch hợp lệ: 08:00–16:00 (trước phiên → sau phiên). Ngoài giờ khớp lệnh AI chỉ phân tích.</summary>
    public static bool IsScheduleTime(TimeOnly t) => t >= new TimeOnly(8, 0) && t <= new TimeOnly(16, 0);
}
