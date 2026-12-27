using System.Text.RegularExpressions;

namespace StockAI.Api.Services.News;

/// <summary>
/// Gắn mã cổ phiếu và ước tính sentiment cho tin tiếng Việt bằng từ khoá.
/// Đơn giản, nhanh, không cần AI — độ chính xác ở mức tham khảo.
/// </summary>
public partial class NewsTagger
{
    // Tên thường gặp trong tin → mã (so khớp không phân biệt hoa thường)
    private static readonly (string Alias, string Symbol)[] Aliases =
    [
        ("Hòa Phát", "HPG"), ("Vinamilk", "VNM"), ("Vingroup", "VIC"), ("Vinhomes", "VHM"), ("Vincom Retail", "VRE"),
        ("Vietcombank", "VCB"), ("Techcombank", "TCB"), ("BIDV", "BID"), ("VietinBank", "CTG"), ("Sacombank", "STB"),
        ("VPBank", "VPB"), ("TPBank", "TPB"), ("HDBank", "HDB"), ("LPBank", "LPB"), ("SeABank", "SSB"),
        ("Ngân hàng Quân đội", "MBB"), ("MBBank", "MBB"), ("Masan", "MSN"), ("Thế Giới Di Động", "MWG"),
        ("Vietjet", "VJC"), ("Petrolimex", "PLX"), ("Sabeco", "SAB"), ("PV Gas", "GAS"), ("Bảo Việt", "BVH"),
        ("VNDirect", "VND"), ("Chứng khoán SSI", "SSI"), ("Hóa chất Đức Giang", "DGC"), ("Becamex", "BCM"),
        ("Cao su Việt Nam", "GVR"), ("PV Power", "POW"), ("Cơ Điện Lạnh", "REE"), ("Phú Nhuận", "PNJ"),
    ];

    // Mã dễ trùng với từ thông thường → chỉ nhận qua tên/alias hoặc "cổ phiếu XXX"/"mã XXX"
    private static readonly HashSet<string> Ambiguous = ["VND", "GAS", "POW"];

    private static readonly string[] Positive =
    [
        "tăng mạnh", "tăng trần", "bứt phá", "khởi sắc", "hồi phục", "phục hồi", "kỷ lục", "lãi lớn", "lãi kỷ lục",
        "vượt kế hoạch", "vượt kỳ vọng", "mua ròng", "cổ tức", "nâng hạng", "tích cực", "tăng trưởng", "lạc quan",
        "bùng nổ", "đột phá", "lợi nhuận tăng", "lãi tăng", "khuyến nghị mua", "tăng điểm", "giữ vững", "ngừng rơi",
        "trúng thầu", "ký hợp đồng", "mở rộng", "dòng tiền quay lại", "hút tiền", "tăng",
    ];

    private static readonly string[] Negative =
    [
        "giảm mạnh", "giảm sâu", "lao dốc", "bán tháo", "bán ròng", "thua lỗ", "lỗ ròng", "sụt giảm", "lợi nhuận giảm",
        "lãi giảm", "giảm sàn", "rơi", "áp lực", "cảnh báo", "lo ngại", "rủi ro", "nợ xấu", "xử phạt", "vi phạm",
        "bị phạt", "đình chỉ", "hủy niêm yết", "khó khăn", "tiêu cực", "bi quan", "điều chỉnh", "giảm điểm",
        "mất điểm", "thoái vốn", "đáy", "giảm",
    ];

    private readonly HashSet<string> _symbols;

    public NewsTagger(IEnumerable<string> symbols) => _symbols = symbols.ToHashSet();

    /// <summary>Trả về mã được nhắc tới đầu tiên trong tiêu đề (ưu tiên) hoặc mô tả; null = tin chung thị trường.</summary>
    public string? DetectSymbol(string title, string summary)
    {
        foreach (var text in new[] { title, summary })
        {
            var hits = new List<(int Index, string Symbol)>();

            foreach (Match m in TickerRegex().Matches(text))
            {
                var sym = m.Value;
                if (!_symbols.Contains(sym)) continue;
                if (Ambiguous.Contains(sym) && !QualifiedRegex(sym).IsMatch(text)) continue;
                hits.Add((m.Index, sym));
            }

            foreach (var (alias, sym) in Aliases)
            {
                if (!_symbols.Contains(sym)) continue;
                var i = text.IndexOf(alias, StringComparison.OrdinalIgnoreCase);
                if (i >= 0) hits.Add((i, sym));
            }

            if (hits.Count > 0) return hits.MinBy(h => h.Index).Symbol;
        }
        return null;
    }

    /// <summary>Điểm -1..1 theo số từ khoá tích cực/tiêu cực (tiêu đề tính gấp đôi).</summary>
    public static double Sentiment(string title, string summary)
    {
        double Score(string text, string[] words)
        {
            var t = text.ToLowerInvariant();
            return words.Sum(w => CountOf(t, w));
        }

        var pos = Score(title, Positive) * 2 + Score(summary, Positive);
        var neg = Score(title, Negative) * 2 + Score(summary, Negative);
        if (pos + neg == 0) return 0;
        return Math.Round(Math.Clamp((pos - neg) / (pos + neg + 1), -1, 1), 2);
    }

    private static int CountOf(string text, string word)
    {
        var count = 0;
        for (var i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + word.Length, StringComparison.Ordinal))
        {
            // Chỉ khớp nguyên từ (tránh "tăng" trong "tăng cường" vẫn được; tránh khớp giữa chữ)
            var before = i == 0 || !char.IsLetter(text[i - 1]);
            var afterIdx = i + word.Length;
            var after = afterIdx >= text.Length || !char.IsLetter(text[afterIdx]);
            if (before && after) count++;
        }
        return count;
    }

    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z]{3}(?![A-Za-z0-9])")]
    private static partial Regex TickerRegex();

    private static Regex QualifiedRegex(string sym) =>
        new($@"(cổ phiếu|mã|CP)\s+{sym}\b|\(HOSE:\s*{sym}\)|\({sym}\)", RegexOptions.IgnoreCase);
}
