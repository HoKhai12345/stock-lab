using System.Collections.Concurrent;
using StockAI.Api.Data;

namespace StockAI.Api.Services;

/// <summary>Bộ nhớ đệm giá hiện tại + "xu hướng" do tin tức tạo ra (dùng cho bộ mô phỏng).</summary>
public class MarketState
{
    private readonly ConcurrentDictionary<string, Stock> _stocks = new();
    private readonly ConcurrentDictionary<string, double> _bias = new();

    public void Set(Stock s) => _stocks[s.Symbol] = Clone(s);
    public Stock? Get(string symbol) => _stocks.TryGetValue(symbol.ToUpperInvariant(), out var s) ? s : null;
    public IReadOnlyList<Stock> All() => _stocks.Values.OrderBy(s => s.Symbol).ToList();
    public decimal PriceOf(string symbol) => Get(symbol)?.Price ?? 0;

    /// <summary>Thêm xu hướng giá cho một mã (null = toàn thị trường).</summary>
    public void AddBias(string? symbol, double value)
    {
        if (symbol is null)
        {
            foreach (var key in _stocks.Keys) _bias.AddOrUpdate(key, value, (_, v) => v + value);
        }
        else
        {
            _bias.AddOrUpdate(symbol, value, (_, v) => v + value);
        }
    }

    /// <summary>Lấy xu hướng hiện tại và cho nó suy giảm dần.</summary>
    public double TakeBias(string symbol)
    {
        var v = _bias.GetValueOrDefault(symbol);
        _bias[symbol] = v * 0.97;
        return v;
    }

    private static Stock Clone(Stock s) => new()
    {
        Symbol = s.Symbol, Name = s.Name, Exchange = s.Exchange, Industry = s.Industry,
        RefPrice = s.RefPrice, Price = s.Price, Open = s.Open, High = s.High, Low = s.Low,
        Volume = s.Volume, UpdatedAt = s.UpdatedAt
    };
}
