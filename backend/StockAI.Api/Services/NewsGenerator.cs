using StockAI.Api.Data;

namespace StockAI.Api.Services;

/// <summary>
/// Sinh tin tức MÔ PHỎNG để thị trường demo có "sự kiện". Có thể thay bằng nguồn tin thật
/// (RSS CafeF/Vietstock, API tin tức...) bằng cách cài đặt INewsSource khác.
/// </summary>
public class NewsGenerator
{
    private readonly Random _rnd = new();

    private static readonly string[] Positive =
    [
        "{0} công bố lợi nhuận quý vượt kỳ vọng {1}%",
        "{0} ký hợp đồng lớn, mở rộng thị trường xuất khẩu",
        "Khối ngoại mua ròng mạnh cổ phiếu {0}",
        "{0} dự kiến chia cổ tức tiền mặt tỷ lệ {1}%",
        "CTCK nâng khuyến nghị {0} lên MUA, giá mục tiêu tăng {1}%",
        "{0} được thêm vào rổ chỉ số ETF ngoại",
    ];

    private static readonly string[] Negative =
    [
        "{0} báo lãi quý giảm {1}% so với cùng kỳ",
        "Khối ngoại bán ròng mạnh {0} phiên thứ {1} liên tiếp",
        "Lãnh đạo {0} đăng ký bán cổ phiếu",
        "{0} bị điều chỉnh giảm kế hoạch kinh doanh",
        "CTCK hạ khuyến nghị {0} xuống TRUNG LẬP",
        "Chi phí đầu vào tăng mạnh gây áp lực biên lợi nhuận {0}",
    ];

    private static readonly (string Title, double Sentiment)[] Macro =
    [
        ("NHNN giữ nguyên lãi suất điều hành, thanh khoản hệ thống dồi dào", 0.3),
        ("Tỷ giá USD/VND tăng mạnh, áp lực lên thị trường", -0.4),
        ("GDP quý tăng trưởng vượt dự báo", 0.5),
        ("FTSE xem xét nâng hạng thị trường chứng khoán Việt Nam", 0.6),
        ("Lạm phát tháng tăng cao hơn kỳ vọng", -0.35),
        ("Chứng khoán Mỹ giảm sâu qua đêm", -0.3),
        ("Dòng vốn ngoại quay lại thị trường mới nổi", 0.35),
    ];

    private static readonly string[] Sources = ["CafeF (mô phỏng)", "Vietstock (mô phỏng)", "VnExpress (mô phỏng)", "NDH (mô phỏng)"];

    public NewsArticle Generate(IReadOnlyList<Stock> stocks)
    {
        var source = Sources[_rnd.Next(Sources.Length)];

        if (_rnd.NextDouble() < 0.2)
        {
            var (title, sentiment) = Macro[_rnd.Next(Macro.Length)];
            return new NewsArticle
            {
                Title = title, Sentiment = sentiment, Source = source,
                Summary = $"Tin vĩ mô: {title}. Tác động dự kiến lên toàn thị trường.",
            };
        }

        var stock = stocks[_rnd.Next(stocks.Count)];
        var positive = _rnd.NextDouble() < 0.52;
        var templates = positive ? Positive : Negative;
        var pct = _rnd.Next(5, 40);
        var headline = string.Format(templates[_rnd.Next(templates.Length)], stock.Symbol, pct);
        var strength = 0.2 + _rnd.NextDouble() * 0.7;

        return new NewsArticle
        {
            Symbol = stock.Symbol,
            Title = headline,
            Sentiment = Math.Round(positive ? strength : -strength, 2),
            Source = source,
            Summary = $"{stock.Name} ({stock.Symbol}, ngành {stock.Industry}): {headline}.",
        };
    }
}
