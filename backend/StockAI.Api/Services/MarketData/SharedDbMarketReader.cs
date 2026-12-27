using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;

namespace StockAI.Api.Services.MarketData;

/// <summary>
/// Dùng khi Workers:Enabled=false (local nối vào DB trên VPS): VPS đã nạp giá thật vào bảng Stocks,
/// ở đây chỉ đọc lại bảng đó vào bộ nhớ theo chu kỳ — không gọi nguồn dữ liệu, không ghi DB.
/// </summary>
public class SharedDbMarketReader(IServiceScopeFactory scopes, MarketState state, ILogger<SharedDbMarketReader> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                foreach (var s in await db.Stocks.AsNoTracking().ToListAsync(ct)) state.Set(s);
                Heartbeat.Beat("market");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Đọc bảng giá từ DB lỗi: {Message}", ex.Message);
            }
            await Task.Delay(PriceRules.IsTradingTime(DateTime.UtcNow) ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(30), ct);
        }
    }
}
