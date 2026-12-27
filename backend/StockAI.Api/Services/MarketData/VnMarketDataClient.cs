using System.Text.Json;
using System.Text.Json.Serialization;

namespace StockAI.Api.Services.MarketData;

public record LiveQuote(string Symbol, decimal RefPrice, decimal Ceiling, decimal Floor, decimal Price,
    decimal Open, decimal High, decimal Low, long Volume);

public record ChartBar(DateTime Time, decimal Open, decimal High, decimal Low, decimal Close, long Volume);
public record DailyBar(DateOnly Date, decimal Open, decimal High, decimal Low, decimal Close, long Volume);

/// <summary>
/// Lấy dữ liệu thị trường thật từ các API công khai (không chính thức):
///  - VPS  (bgapidatafeed.vps.com.vn): bảng giá realtime
///  - DNSE (services.entrade.com.vn):  nến ngày lịch sử
/// Giá nguồn trả về theo đơn vị nghìn đồng → nhân 1000. Khối lượng VPS ("lot") theo đơn vị 10 cp.
/// Các API này có thể thay đổi/chặn bất kỳ lúc nào; nếu dùng thật nên chuyển sang nguồn có hợp đồng dữ liệu.
/// </summary>
public class VnMarketDataClient(HttpClient http, IConfiguration config, ILogger<VnMarketDataClient> log)
{
    private string QuotesUrl => config["MarketData:QuotesUrl"] ?? "https://bgapidatafeed.vps.com.vn/getliststockdata/";
    private string BarsUrl => config["MarketData:BarsUrl"] ?? "https://services.entrade.com.vn/chart-api/v2/ohlcs/stock";

    public async Task<List<LiveQuote>> GetQuotesAsync(IEnumerable<string> symbols, CancellationToken ct)
    {
        var url = QuotesUrl + string.Join(',', symbols);
        var rows = await http.GetFromJsonAsync<List<VpsRow>>(url, ct) ?? [];
        return rows.Where(r => !string.IsNullOrEmpty(r.Sym) && (r.R ?? 0) > 0).Select(r =>
        {
            var refPrice = K(r.R ?? 0);
            var price = (r.LastPrice ?? 0) > 0 ? K(r.LastPrice!.Value) : refPrice; // chưa khớp lệnh nào → lấy giá tham chiếu
            var open = ParseK(r.OpenPrice) is > 0 and var o ? o : price;
            var high = ParseK(r.HighPrice) is > 0 and var h ? h : price;
            var low = ParseK(r.LowPrice) is > 0 and var l ? l : price;
            return new LiveQuote(r.Sym!, refPrice, K(r.C ?? 0), K(r.F ?? 0), price, open, high, low, (r.Lot ?? 0) * 10);
        }).ToList();
    }

    public async Task<List<DailyBar>> GetDailyBarsAsync(string symbol, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var url = $"{BarsUrl}?symbol={Uri.EscapeDataString(symbol)}&resolution=1D" +
                  $"&from={new DateTimeOffset(fromUtc).ToUnixTimeSeconds()}&to={new DateTimeOffset(toUtc).ToUnixTimeSeconds()}";
        var res = await http.GetFromJsonAsync<DnseBars>(url, ct);
        if (res?.T is null) return [];

        var bars = new List<DailyBar>(res.T.Length);
        for (var i = 0; i < res.T.Length; i++)
        {
            var date = PriceRules.VnDate(DateTimeOffset.FromUnixTimeSeconds(res.T[i]).UtcDateTime);
            bars.Add(new DailyBar(date, K(res.O[i]), K(res.H[i]), K(res.L[i]), K(res.C[i]), res.V[i]));
        }
        // Mỗi ngày giữ 1 nến (phòng trường hợp nguồn trả trùng)
        return bars.GroupBy(b => b.Date).Select(g => g.Last()).OrderBy(b => b.Date).ToList();
    }

    /// <summary>
    /// Nến theo khung bất kỳ của DNSE: "1", "5", "15", "30" (phút), "1H", "1D", "1W".
    /// Trả về thời điểm UTC của từng nến, giá đã đổi sang đồng.
    /// </summary>
    public async Task<List<ChartBar>> GetBarsAsync(string symbol, string resolution, DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var url = $"{BarsUrl}?symbol={Uri.EscapeDataString(symbol)}&resolution={Uri.EscapeDataString(resolution)}" +
                  $"&from={new DateTimeOffset(fromUtc).ToUnixTimeSeconds()}&to={new DateTimeOffset(toUtc).ToUnixTimeSeconds()}";
        var res = await http.GetFromJsonAsync<DnseBars>(url, ct);
        if (res?.T is null) return [];
        var bars = new List<ChartBar>(res.T.Length);
        for (var i = 0; i < res.T.Length; i++)
            bars.Add(new ChartBar(DateTimeOffset.FromUnixTimeSeconds(res.T[i]).UtcDateTime,
                K(res.O[i]), K(res.H[i]), K(res.L[i]), K(res.C[i]), res.V[i]));
        return bars.DistinctBy(b => b.Time).OrderBy(b => b.Time).ToList();
    }

    private static decimal K(decimal v) => Math.Round(v * 1000, 0);

    private decimal ParseK(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        if (decimal.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
            return K(v);
        log.LogDebug("Cannot parse price '{Value}'", s);
        return 0;
    }

    private class VpsRow
    {
        [JsonPropertyName("sym")] public string? Sym { get; set; }
        [JsonPropertyName("r")] public decimal? R { get; set; }
        [JsonPropertyName("c")] public decimal? C { get; set; }
        [JsonPropertyName("f")] public decimal? F { get; set; }
        [JsonPropertyName("lastPrice")] public decimal? LastPrice { get; set; }
        [JsonPropertyName("lot")] public long? Lot { get; set; }
        [JsonPropertyName("openPrice")] public string? OpenPrice { get; set; }
        [JsonPropertyName("highPrice")] public string? HighPrice { get; set; }
        [JsonPropertyName("lowPrice")] public string? LowPrice { get; set; }
    }

    private class DnseBars
    {
        [JsonPropertyName("t")] public long[]? T { get; set; }
        [JsonPropertyName("o")] public decimal[] O { get; set; } = [];
        [JsonPropertyName("h")] public decimal[] H { get; set; } = [];
        [JsonPropertyName("l")] public decimal[] L { get; set; } = [];
        [JsonPropertyName("c")] public decimal[] C { get; set; } = [];
        [JsonPropertyName("v")] public long[] V { get; set; } = [];
    }
}
