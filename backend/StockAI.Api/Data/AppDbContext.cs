using Microsoft.EntityFrameworkCore;

namespace StockAI.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Stock> Stocks => Set<Stock>();
    public DbSet<PriceCandle> Candles => Set<PriceCandle>();
    public DbSet<Portfolio> Portfolios => Set<Portfolio>();
    public DbSet<Holding> Holdings => Set<Holding>();
    public DbSet<Trade> Trades => Set<Trade>();
    public DbSet<NewsArticle> News => Set<NewsArticle>();
    public DbSet<AiRun> AiRuns => Set<AiRun>();
    public DbSet<PortfolioSnapshot> Snapshots => Set<PortfolioSnapshot>();
    public DbSet<WatchlistItem> Watchlist => Set<WatchlistItem>();
    public DbSet<AiJournalEntry> AiJournal => Set<AiJournalEntry>();
    public DbSet<TradingDay> TradingDays => Set<TradingDay>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<PriceAlert> PriceAlerts => Set<PriceAlert>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AiChatMessage> AiChat => Set<AiChatMessage>();
    public DbSet<RealTrade> RealTrades => Set<RealTrade>();
    public DbSet<RealCashFlow> RealCashFlows => Set<RealCashFlow>();
    public DbSet<RealAccount> RealAccounts => Set<RealAccount>();
    public DbSet<RealPlan> RealPlans => Set<RealPlan>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.ToTable("Users", "auth", t => t.ExcludeFromMigrations()); // bảng của service auth: API chỉ đọc, không tạo
            e.HasIndex(x => x.Username).IsUnique();
            e.HasIndex(x => x.Email).IsUnique();
        });

        b.Entity<Stock>().HasKey(x => x.Symbol);

        b.Entity<PriceCandle>().HasIndex(x => new { x.Symbol, x.Date }).IsUnique();

        b.Entity<Portfolio>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.Kind, x.AiBot }).IsUnique();
            e.HasMany(x => x.Holdings).WithOne().HasForeignKey(h => h.PortfolioId);
        });

        b.Entity<Holding>().HasIndex(x => new { x.PortfolioId, x.Symbol }).IsUnique();
        b.Entity<Trade>().HasIndex(x => new { x.PortfolioId, x.CreatedAt });
        b.Entity<NewsArticle>().HasIndex(x => x.PublishedAt);
        b.Entity<NewsArticle>().HasIndex(x => x.Url).IsUnique();
        b.Entity<AiRun>().HasIndex(x => new { x.PortfolioId, x.CreatedAt });
        b.Entity<PortfolioSnapshot>().HasIndex(x => new { x.PortfolioId, x.Time });
        b.Entity<WatchlistItem>().HasKey(x => new { x.UserId, x.Symbol });
        b.Entity<AiJournalEntry>().ToTable("AiJournal").HasIndex(x => new { x.PortfolioId, x.CreatedAt });
        b.Entity<TradingDay>().ToTable("TradingDays").HasIndex(x => new { x.PortfolioId, x.Date }).IsUnique();
        b.Entity<Order>().ToTable("Orders").HasIndex(x => new { x.Status, x.TradeDate });
        b.Entity<Order>().HasIndex(x => new { x.PortfolioId, x.CreatedAt });
        b.Entity<PriceAlert>().ToTable("PriceAlerts").HasIndex(x => x.Active);
        b.Entity<PriceAlert>().HasIndex(x => x.UserId);
        b.Entity<Notification>().ToTable("Notifications").HasIndex(x => new { x.UserId, x.CreatedAt });
        b.Entity<AiChatMessage>().ToTable("AiChat").HasIndex(x => new { x.UserId, x.BotId, x.CreatedAt });
        b.Entity<RealTrade>().ToTable("RealTrades").HasIndex(x => new { x.UserId, x.TradeDate });
        b.Entity<RealCashFlow>().ToTable("RealCashFlows").HasIndex(x => new { x.UserId, x.Date });
        b.Entity<RealAccount>().ToTable("RealAccounts").HasKey(x => x.UserId);
        b.Entity<RealPlan>().ToTable("RealPlans").HasKey(x => new { x.UserId, x.Symbol });

        foreach (var p in b.Model.GetEntityTypes().SelectMany(t => t.GetProperties())
                     .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?)))
        {
            p.SetPrecision(18);
            p.SetScale(2);
        }
    }
}
