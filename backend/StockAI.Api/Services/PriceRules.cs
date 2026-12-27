namespace StockAI.Api.Services;

/// <summary>
/// Quy tắc giá/giao dịch mô phỏng theo sàn HOSE.
/// Cấu hình ở mục "Trading" trong appsettings (chu kỳ thanh toán, giờ CP về, ngày nghỉ lễ...).
/// </summary>
public static class PriceRules
{
    public const int LotSize = 100;
    public const long MaxOrderQuantity = 500_000;  // HOSE: tối đa 500.000 cp/lệnh
    public const decimal BandPercent = 0.07m;      // biên độ ±7%
    public const decimal FeeRate = 0.0015m;        // phí môi giới 0.15%
    public const decimal SellTaxRate = 0.001m;     // thuế TNCN khi bán 0.1%

    /// <summary>Chu kỳ thanh toán T+n (ngày làm việc). VN: T+2.</summary>
    public static int SettlementDays { get; private set; } = 2;
    /// <summary>Giờ cổ phiếu mua / tiền bán về tài khoản ngày T+n (VN: 13:00, bán được từ phiên chiều T+2).</summary>
    public static TimeOnly SettlementTime { get; private set; } = new(13, 0);
    /// <summary>Chỉ khớp lệnh trong giờ giao dịch.</summary>
    public static bool EnforceSessionHours { get; private set; } = true;
    private static HashSet<DateOnly> _holidays = [];

    public static void Configure(IConfiguration config)
    {
        SettlementDays = Math.Clamp(config.GetValue("Trading:SettlementDays", 2), 0, 5);
        if (TimeOnly.TryParse(config["Trading:SettlementTime"], out var t)) SettlementTime = t;
        EnforceSessionHours = config.GetValue("Trading:EnforceSessionHours", true);
        _holidays = (config.GetSection("Trading:Holidays").Get<string[]>() ?? [])
            .Select(s => DateOnly.TryParse(s, out var d) ? d : (DateOnly?)null)
            .Where(d => d is not null).Select(d => d!.Value).ToHashSet();
    }

    public static decimal TickSize(decimal price) => price switch
    {
        < 10_000 => 10,
        < 50_000 => 50,
        _ => 100,
    };

    public static decimal RoundTick(decimal price)
    {
        var tick = TickSize(price);
        return Math.Round(price / tick, MidpointRounding.AwayFromZero) * tick;
    }

    public static decimal Ceiling(decimal refPrice) => Math.Floor(refPrice * (1 + BandPercent) / TickSize(refPrice)) * TickSize(refPrice);
    public static decimal Floor(decimal refPrice) => Math.Ceiling(refPrice * (1 - BandPercent) / TickSize(refPrice)) * TickSize(refPrice);

    public static TimeZoneInfo VnTime { get; } = FindVnZone();

    public static DateTime ToVn(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), VnTime);
    public static DateTime FromVn(DateOnly d, TimeOnly t) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(d.ToDateTime(t), DateTimeKind.Unspecified), VnTime);

    public static DateOnly VnToday() => DateOnly.FromDateTime(ToVn(DateTime.UtcNow));
    public static DateOnly VnDate(DateTime utc) => DateOnly.FromDateTime(ToVn(utc));

    /// <summary>Thứ 2–6 và không phải ngày nghỉ lễ (Trading:Holidays).</summary>
    public static bool IsTradingDay(DateOnly d) =>
        d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !_holidays.Contains(d);

    /// <summary>Cộng n ngày giao dịch (bỏ qua cuối tuần, ngày lễ).</summary>
    public static DateOnly AddTradingDays(DateOnly d, int n)
    {
        while (n > 0)
        {
            d = d.AddDays(1);
            if (IsTradingDay(d)) n--;
        }
        return d;
    }

    /// <summary>Thời điểm (UTC) cổ phiếu mua / tiền bán của lệnh khớp lúc tradeUtc về tài khoản: 13:00 ngày T+2.</summary>
    public static DateTime SettleAt(DateTime tradeUtc) =>
        FromVn(AddTradingDays(VnDate(tradeUtc), SettlementDays), SettlementTime);

    // Mốc phiên HOSE (giờ VN)
    public static readonly TimeOnly AtoStart = new(9, 0);
    public static readonly TimeOnly AtoEnd = new(9, 15);
    public static readonly TimeOnly MorningEnd = new(11, 30);
    public static readonly TimeOnly AfternoonStart = new(13, 0);
    public static readonly TimeOnly AtcStart = new(14, 30);
    public static readonly TimeOnly AtcEnd = new(14, 45);

    /// <summary>Khớp lệnh liên tục: 9:15–11:30 và 13:00–14:30 (lệnh LO khớp ngay khi giá chạm).</summary>
    public static bool IsContinuousTime(DateTime utc)
    {
        var vn = ToVn(utc);
        if (!IsTradingDay(DateOnly.FromDateTime(vn))) return false;
        var t = TimeOnly.FromDateTime(vn);
        return (t >= AtoEnd && t < MorningEnd) || (t >= AfternoonStart && t < AtcStart);
    }

    /// <summary>Giờ giao dịch HOSE: 9:00–11:30 và 13:00–14:45 (giờ VN), các ngày giao dịch.</summary>
    public static bool IsTradingTime(DateTime utc)
    {
        var vn = ToVn(utc);
        if (!IsTradingDay(DateOnly.FromDateTime(vn))) return false;
        var t = TimeOnly.FromDateTime(vn);
        return (t >= new TimeOnly(9, 0) && t < new TimeOnly(11, 30)) || (t >= new TimeOnly(13, 0) && t < new TimeOnly(14, 45));
    }

    /// <summary>Tên phiên hiện tại theo lịch HOSE.</summary>
    public static string SessionName(DateTime utc)
    {
        var vn = ToVn(utc);
        if (!IsTradingDay(DateOnly.FromDateTime(vn))) return "Ngày nghỉ";
        var t = TimeOnly.FromDateTime(vn);
        return t switch
        {
            _ when t < new TimeOnly(9, 0) => "Chưa mở cửa",
            _ when t < new TimeOnly(9, 15) => "ATO (mở cửa)",
            _ when t < new TimeOnly(11, 30) => "Khớp lệnh liên tục sáng",
            _ when t < new TimeOnly(13, 0) => "Nghỉ trưa",
            _ when t < new TimeOnly(14, 30) => "Khớp lệnh liên tục chiều",
            _ when t < new TimeOnly(14, 45) => "ATC (đóng cửa)",
            _ => "Đã đóng cửa",
        };
    }

    private static TimeZoneInfo FindVnZone()
    {
        foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* thử id khác */ }
        }
        return TimeZoneInfo.CreateCustomTimeZone("VN", TimeSpan.FromHours(7), "VN", "VN");
    }
}
