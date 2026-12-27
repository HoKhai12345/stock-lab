using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;

namespace StockAI.Api.Services;

/// <summary>Ghi lại tổng tài sản (equity) của mọi danh mục để vẽ đường lợi nhuận.</summary>
public static class PortfolioSnapshotter
{
    public static async Task RunAsync(IServiceScopeFactory scopes, MarketState state, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var portfolios = await db.Portfolios.Include(p => p.Holdings).AsNoTracking().Where(p => p.Kind != PortfolioKind.Demo).ToListAsync(ct);
        var now = DateTime.UtcNow;

        foreach (var p in portfolios)
        {
            var equity = p.Cash + p.Holdings.Sum(h => h.Quantity * state.PriceOf(h.Symbol));
            db.Snapshots.Add(new PortfolioSnapshot { PortfolioId = p.Id, Time = now, Equity = equity });
        }
        await db.SaveChangesAsync(ct);
    }
}
