namespace StockAI.Api.Services.Ai;

/// <summary>Chỉ báo kỹ thuật tính từ giá đóng cửa theo ngày (cũ → mới, phần tử cuối = giá hiện tại).</summary>
public record TechSnapshot(double? Ma20, double? Ma50, double? Rsi14, double? MacdHist,
    double? VolRatio20, double? PctFromHigh60, double? PctFromLow60, string Trend);

public static class Indicators
{
    /// <param name="closes">Giá đóng cửa cũ → mới, phần tử cuối là giá hiện tại.</param>
    /// <param name="volumes">Khối lượng các phiên đã đóng (cũ → mới), không gồm phiên hiện tại.</param>
    /// <param name="todayVolume">Khối lượng phiên hiện tại (0 nếu chưa giao dịch).</param>
    public static TechSnapshot Compute(IReadOnlyList<double> closes, IReadOnlyList<long> volumes, long todayVolume)
    {
        if (closes.Count == 0) return new TechSnapshot(null, null, null, null, null, null, null, "không đủ dữ liệu");
        var price = closes[^1];
        double? Ma(int n) => closes.Count >= n ? closes.Skip(closes.Count - n).Average() : null;
        var ma20 = Ma(20);
        var ma50 = Ma(50);

        var window = closes.Skip(Math.Max(0, closes.Count - 60)).ToList();
        double? fromHigh = window.Count >= 20 ? (price - window.Max()) / window.Max() * 100 : null;
        double? fromLow = window.Count >= 20 ? (price - window.Min()) / window.Min() * 100 : null;

        double? volRatio = null;
        if (volumes.Count >= 20 && todayVolume > 0)
        {
            var avg = volumes.Skip(volumes.Count - 20).Average();
            if (avg > 0) volRatio = todayVolume / avg;
        }

        var trend = (ma20, ma50) switch
        {
            ({ } a, { } b) when price > a && a > b => "tăng (giá > MA20 > MA50)",
            ({ } a, { } b) when price < a && a < b => "giảm (giá < MA20 < MA50)",
            ({ } a, _) when price > a => "hồi phục (giá trên MA20)",
            ({ } a, _) when price < a => "suy yếu (giá dưới MA20)",
            _ => "đi ngang / chưa rõ",
        };

        return new TechSnapshot(R(ma20, 0), R(ma50, 0), R(Rsi(closes, 14), 1), R(MacdHist(closes), 2),
            R(volRatio, 2), R(fromHigh, 1), R(fromLow, 1), trend);
    }

    /// <summary>RSI theo phương pháp Wilder.</summary>
    public static double? Rsi(IReadOnlyList<double> c, int n)
    {
        if (c.Count <= n) return null;
        double gain = 0, loss = 0;
        for (var i = 1; i <= n; i++)
        {
            var d = c[i] - c[i - 1];
            if (d >= 0) gain += d; else loss -= d;
        }
        gain /= n; loss /= n;
        for (var i = n + 1; i < c.Count; i++)
        {
            var d = c[i] - c[i - 1];
            gain = (gain * (n - 1) + Math.Max(d, 0)) / n;
            loss = (loss * (n - 1) + Math.Max(-d, 0)) / n;
        }
        if (loss == 0) return 100;
        return 100 - 100 / (1 + gain / loss);
    }

    /// <summary>MACD(12,26,9) histogram, quy về % giá để so sánh được giữa các mã.</summary>
    public static double? MacdHist(IReadOnlyList<double> c)
    {
        if (c.Count < 35) return null;
        var e12 = Ema(c, 12);
        var e26 = Ema(c, 26);
        var macd = e12.Zip(e26, (a, b) => a - b).Skip(25).ToList();
        var signal = Ema(macd, 9);
        return (macd[^1] - signal[^1]) / c[^1] * 100;
    }

    private static List<double> Ema(IReadOnlyList<double> c, int n)
    {
        var k = 2.0 / (n + 1);
        var r = new List<double>(c.Count) { c[0] };
        for (var i = 1; i < c.Count; i++) r.Add(c[i] * k + r[i - 1] * (1 - k));
        return r;
    }

    private static double? R(double? v, int digits) => v is { } x ? Math.Round(x, digits) : null;
}
