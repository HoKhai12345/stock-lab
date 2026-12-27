using Microsoft.EntityFrameworkCore;
using StockAI.Api.Services;

namespace StockAI.Api.Data;

public static class Seed
{
    /// <summary>Rổ VN30 + một số mã phổ biến. Giá khởi tạo chỉ dùng cho chế độ mô phỏng.</summary>
    public static readonly (string Symbol, string Name, string Industry, decimal Price)[] Stocks =
    [
        ("ACB", "Ngân hàng TMCP Á Châu", "Ngân hàng", 24_800),
        ("BCM", "TCT Đầu tư và Phát triển Công nghiệp", "Bất động sản", 65_000),
        ("BID", "Ngân hàng TMCP Đầu tư và Phát triển VN", "Ngân hàng", 38_000),
        ("BVH", "Tập đoàn Bảo Việt", "Bảo hiểm", 50_000),
        ("CTG", "Ngân hàng TMCP Công Thương VN", "Ngân hàng", 37_000),
        ("DGC", "CTCP Tập đoàn Hóa chất Đức Giang", "Hóa chất", 102_500),
        ("FPT", "CTCP FPT", "Công nghệ", 118_000),
        ("GAS", "Tổng Công ty Khí Việt Nam", "Năng lượng", 68_900),
        ("GVR", "Tập đoàn Công nghiệp Cao su VN", "Cao su", 29_850),
        ("HDB", "Ngân hàng TMCP Phát triển TP.HCM", "Ngân hàng", 25_000),
        ("HPG", "CTCP Tập đoàn Hòa Phát", "Thép", 26_500),
        ("LPB", "Ngân hàng TMCP Lộc Phát Việt Nam", "Ngân hàng", 30_000),
        ("MBB", "Ngân hàng TMCP Quân đội", "Ngân hàng", 23_100),
        ("MSN", "CTCP Tập đoàn Masan", "Tiêu dùng", 74_800),
        ("MWG", "CTCP Thế Giới Di Động", "Bán lẻ", 61_300),
        ("PLX", "Tập đoàn Xăng dầu Việt Nam", "Năng lượng", 40_000),
        ("PNJ", "CTCP Vàng bạc Đá quý Phú Nhuận", "Bán lẻ", 93_400),
        ("POW", "Tổng CT Điện lực Dầu khí VN", "Năng lượng", 12_400),
        ("REE", "CTCP Cơ Điện Lạnh", "Tiện ích", 67_200),
        ("SAB", "Tổng CTCP Bia - Rượu - NGK Sài Gòn", "Đồ uống", 55_000),
        ("SHB", "Ngân hàng TMCP Sài Gòn - Hà Nội", "Ngân hàng", 11_000),
        ("SSB", "Ngân hàng TMCP Đông Nam Á", "Ngân hàng", 18_000),
        ("SSI", "CTCP Chứng khoán SSI", "Chứng khoán", 25_600),
        ("STB", "Ngân hàng TMCP Sài Gòn Thương Tín", "Ngân hàng", 35_000),
        ("TCB", "Ngân hàng TMCP Kỹ thương", "Ngân hàng", 24_300),
        ("TPB", "Ngân hàng TMCP Tiên Phong", "Ngân hàng", 15_000),
        ("VCB", "Ngân hàng TMCP Ngoại thương", "Ngân hàng", 89_000),
        ("VHM", "CTCP Vinhomes", "Bất động sản", 41_200),
        ("VIB", "Ngân hàng TMCP Quốc tế VN", "Ngân hàng", 20_000),
        ("VIC", "Tập đoàn Vingroup", "Bất động sản", 45_500),
        ("VJC", "CTCP Hàng không Vietjet", "Hàng không", 98_700),
        ("VND", "CTCP Chứng khoán VNDirect", "Chứng khoán", 15_350),
        ("VNM", "CTCP Sữa Việt Nam", "Thực phẩm", 62_000),
        ("VPB", "Ngân hàng TMCP Việt Nam Thịnh Vượng", "Ngân hàng", 19_000),
        ("VRE", "CTCP Vincom Retail", "Bất động sản", 25_000),
    ];

    /// <summary>Tạo schema và thêm các mã còn thiếu. Lịch sử giá giả chỉ sinh khi chạy mô phỏng.</summary>
    /// <summary>Giữ giống hệt AuthSchema.UsersUpgradeSql bên StockAI.Auth.</summary>
    private const string UsersUpgradeSql = """
        SELECT pg_advisory_xact_lock(727001);
        CREATE SCHEMA IF NOT EXISTS auth;
        DO $$ BEGIN
          IF to_regclass('public."Users"') IS NOT NULL AND to_regclass('auth."Users"') IS NULL THEN
            ALTER TABLE public."Users" SET SCHEMA auth;
          END IF;
        END $$;
        ALTER TABLE auth."Users" ADD COLUMN IF NOT EXISTS "Role" text NOT NULL DEFAULT 'User';
        ALTER TABLE auth."Users" ADD COLUMN IF NOT EXISTS "IsLocked" boolean NOT NULL DEFAULT false;
        ALTER TABLE auth."Users" ADD COLUMN IF NOT EXISTS "TokenVersion" integer NOT NULL DEFAULT 0;
        ALTER TABLE auth."Users" ADD COLUMN IF NOT EXISTS "LastLoginAt" timestamp with time zone NULL;
        """;

    public static async Task RunAsync(AppDbContext db, bool simulated, bool sharedDb = false)
    {
        if (sharedDb)
        {
            // Máy local dùng chung DB với VPS: KHÔNG tự nâng cấp schema của server (bản cũ trên VPS sẽ hỏng).
            var ready = await db.Database.SqlQueryRaw<bool>(
                """SELECT (to_regclass('auth."Users"') IS NOT NULL) AS "Value" """).SingleAsync();
            if (!ready)
                throw new InvalidOperationException(
                    "DB server chưa có bản có microservice auth. Deploy VPS trước (deploy.ps1), rồi mới chạy local với DB server.");
            return;
        }

        await db.Database.EnsureCreatedAsync();

        // Bảng Users thuộc service auth: chuyển sang schema auth + cột phân quyền (StockAI.Auth chạy cùng câu lệnh)
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlRawAsync(UsersUpgradeSql);
            await tx.CommitAsync();
        }

        // Nâng cấp schema cho DB tạo từ phiên bản trước (EnsureCreated không tự thêm cột mới)
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE "News" ADD COLUMN IF NOT EXISTS "Url" text NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_News_Url" ON "News" ("Url");

            -- Nhiều AI: mỗi AI một danh mục riêng
            ALTER TABLE "Portfolios" ADD COLUMN IF NOT EXISTS "AiBot" text NOT NULL DEFAULT '';
            UPDATE "Portfolios" SET "AiBot" = 'heuristic' WHERE "Kind" = 1 AND "AiBot" = '';
            DROP INDEX IF EXISTS "IX_Portfolios_UserId_Kind";
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_Portfolios_UserId_Kind_AiBot" ON "Portfolios" ("UserId", "Kind", "AiBot");
            ALTER TABLE "AiRuns" ADD COLUMN IF NOT EXISTS "TargetsJson" text NOT NULL DEFAULT '[]';

            -- T+2: lệnh cũ coi như đã thanh toán; cấu hình chơi của AI
            ALTER TABLE "Trades" ADD COLUMN IF NOT EXISTS "SettleAt" timestamp with time zone NOT NULL DEFAULT now();
            CREATE INDEX IF NOT EXISTS "IX_Trades_PortfolioId_SettleAt" ON "Trades" ("PortfolioId", "SettleAt");
            ALTER TABLE "Portfolios" ADD COLUMN IF NOT EXISTS "AiConfigJson" text NOT NULL DEFAULT '{{}}';

            -- Giai đoạn 1: kế hoạch vị thế, vai trò theo phiên, nhật ký AI
            ALTER TABLE "Holdings" ADD COLUMN IF NOT EXISTS "OpenedAt" timestamp with time zone NULL;
            ALTER TABLE "Holdings" ADD COLUMN IF NOT EXISTS "Thesis" text NULL;
            ALTER TABLE "Holdings" ADD COLUMN IF NOT EXISTS "StopPrice" numeric(18,2) NULL;
            ALTER TABLE "Holdings" ADD COLUMN IF NOT EXISTS "TargetPrice" numeric(18,2) NULL;
            ALTER TABLE "Holdings" ADD COLUMN IF NOT EXISTS "HorizonDays" integer NULL;
            ALTER TABLE "Holdings" ADD COLUMN IF NOT EXISTS "PlanUpdatedAt" timestamp with time zone NULL;
            ALTER TABLE "AiRuns" ADD COLUMN IF NOT EXISTS "Phase" text NOT NULL DEFAULT '';
            CREATE TABLE IF NOT EXISTS "AiJournal" (
                "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "PortfolioId" integer NOT NULL,
                "AiRunId" bigint NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "Kind" text NOT NULL,
                "Symbol" text NULL,
                "Text" text NOT NULL);
            CREATE INDEX IF NOT EXISTS "IX_AiJournal_PortfolioId_CreatedAt" ON "AiJournal" ("PortfolioId", "CreatedAt");

            -- Sổ phiên giao dịch theo ngày
            CREATE TABLE IF NOT EXISTS "TradingDays" (
                "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "PortfolioId" integer NOT NULL,
                "Date" date NOT NULL,
                "StartEquity" numeric(18,2) NOT NULL,
                "EndEquity" numeric(18,2) NOT NULL,
                "DayPnl" numeric(18,2) NOT NULL,
                "DayChangePercent" numeric(18,2) NOT NULL,
                "ReturnPercent" numeric(18,2) NOT NULL,
                "IndexChangePercent" numeric(18,2) NULL,
                "Cash" numeric(18,2) NOT NULL,
                "BuyingPower" numeric(18,2) NOT NULL,
                "PendingCash" numeric(18,2) NOT NULL,
                "HoldingsValue" numeric(18,2) NOT NULL,
                "Buys" integer NOT NULL,
                "Sells" integer NOT NULL,
                "BuyValue" numeric(18,2) NOT NULL,
                "SellValue" numeric(18,2) NOT NULL,
                "Fees" numeric(18,2) NOT NULL,
                "RealizedPnl" numeric(18,2) NOT NULL,
                "AiRuns" integer NOT NULL,
                "AiErrors" integer NOT NULL,
                "HoldingsJson" text NOT NULL,
                "DayPlan" text NULL,
                "Review" text NULL,
                "Final" boolean NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_TradingDays_PortfolioId_Date" ON "TradingDays" ("PortfolioId", "Date");

            -- Cầu dao an toàn của AI
            ALTER TABLE "Portfolios" ADD COLUMN IF NOT EXISTS "PausedUntil" timestamp with time zone NULL;
            ALTER TABLE "Portfolios" ADD COLUMN IF NOT EXISTS "PauseReason" text NULL;

            -- Lệnh chờ khớp: LO / ATO / ATC
            CREATE TABLE IF NOT EXISTS "Orders" (
                "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "PortfolioId" integer NOT NULL,
                "Symbol" text NOT NULL,
                "Side" integer NOT NULL,
                "Type" integer NOT NULL,
                "Quantity" bigint NOT NULL,
                "LimitPrice" numeric(18,2) NULL,
                "TradeDate" date NOT NULL,
                "Status" integer NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL,
                "TradeId" bigint NULL,
                "FilledPrice" numeric(18,2) NULL,
                "Message" text NULL,
                "Note" text NULL);
            CREATE INDEX IF NOT EXISTS "IX_Orders_Status_TradeDate" ON "Orders" ("Status", "TradeDate");
            CREATE INDEX IF NOT EXISTS "IX_Orders_PortfolioId_CreatedAt" ON "Orders" ("PortfolioId", "CreatedAt");

            -- Cảnh báo giá + thông báo
            CREATE TABLE IF NOT EXISTS "PriceAlerts" (
                "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" integer NOT NULL,
                "Symbol" text NOT NULL,
                "Kind" text NOT NULL,
                "Value" numeric(18,2) NOT NULL,
                "Note" text NULL,
                "Active" boolean NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "TriggeredAt" timestamp with time zone NULL,
                "TriggeredPrice" numeric(18,2) NULL);
            CREATE INDEX IF NOT EXISTS "IX_PriceAlerts_Active" ON "PriceAlerts" ("Active");
            CREATE INDEX IF NOT EXISTS "IX_PriceAlerts_UserId" ON "PriceAlerts" ("UserId");
            CREATE TABLE IF NOT EXISTS "Notifications" (
                "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" integer NOT NULL,
                "Kind" text NOT NULL,
                "Title" text NOT NULL,
                "Body" text NULL,
                "Link" text NULL,
                "Read" boolean NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL);
            CREATE INDEX IF NOT EXISTS "IX_Notifications_UserId_CreatedAt" ON "Notifications" ("UserId", "CreatedAt");
            CREATE TABLE IF NOT EXISTS "AiChat" (
                "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" integer NOT NULL,
                "BotId" text NOT NULL,
                "Role" text NOT NULL,
                "Content" text NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL);
            CREATE INDEX IF NOT EXISTS "IX_AiChat_UserId_BotId_CreatedAt" ON "AiChat" ("UserId", "BotId", "CreatedAt");

            -- Danh mục thật nhập tay
            CREATE TABLE IF NOT EXISTS "RealTrades" (
                "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" integer NOT NULL,
                "Symbol" text NOT NULL,
                "Side" integer NOT NULL,
                "Quantity" bigint NOT NULL,
                "Price" numeric(18,2) NOT NULL,
                "Fee" numeric(18,2) NOT NULL,
                "Tax" numeric(18,2) NOT NULL,
                "TradeDate" date NOT NULL,
                "Note" text NULL,
                "CreatedAt" timestamp with time zone NOT NULL);
            CREATE INDEX IF NOT EXISTS "IX_RealTrades_UserId_TradeDate" ON "RealTrades" ("UserId", "TradeDate");
            CREATE TABLE IF NOT EXISTS "RealCashFlows" (
                "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                "UserId" integer NOT NULL,
                "Date" date NOT NULL,
                "Amount" numeric(18,2) NOT NULL,
                "Kind" text NOT NULL,
                "Note" text NULL,
                "CreatedAt" timestamp with time zone NOT NULL);
            CREATE INDEX IF NOT EXISTS "IX_RealCashFlows_UserId_Date" ON "RealCashFlows" ("UserId", "Date");
            CREATE TABLE IF NOT EXISTS "RealAccounts" (
                "UserId" integer PRIMARY KEY,
                "TotalAssets" numeric(18,2) NULL,
                "TotalAssetsDate" date NULL,
                "HoldingsValueAtSet" numeric(18,2) NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL);
            CREATE TABLE IF NOT EXISTS "RealPlans" (
                "UserId" integer NOT NULL,
                "Symbol" text NOT NULL,
                "StopPrice" numeric(18,2) NULL,
                "TargetPrice" numeric(18,2) NULL,
                "Thesis" text NULL,
                "UpdatedAt" timestamp with time zone NOT NULL,
                PRIMARY KEY ("UserId", "Symbol"));
            """);

        var existing = (await db.Stocks.Select(s => s.Symbol).ToListAsync()).ToHashSet();

        var rnd = new Random(42);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        foreach (var (symbol, name, industry, price) in Stocks.Where(s => !existing.Contains(s.Symbol)))
        {
            if (simulated) db.Candles.AddRange(FakeHistory(symbol, price, today, rnd));

            var refPrice = PriceRules.RoundTick(price);
            db.Stocks.Add(new Stock
            {
                Symbol = symbol, Name = name, Industry = industry, Exchange = "HOSE",
                RefPrice = refPrice, Price = refPrice, Open = refPrice, High = refPrice, Low = refPrice,
                Volume = 0, UpdatedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync();
    }

    private static List<PriceCandle> FakeHistory(string symbol, decimal price, DateOnly today, Random rnd)
    {
        // 180 phiên random walk ngược từ giá hiện tại
        var candles = new List<PriceCandle>();
        var close = price;
        var date = today.AddDays(-1);
        while (candles.Count < 180)
        {
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) { date = date.AddDays(-1); continue; }
            var change = (decimal)(rnd.NextDouble() * 0.05 - 0.0245);
            var open = PriceRules.RoundTick(close / (1 + change));
            var high = PriceRules.RoundTick(Math.Max(open, close) * (1 + (decimal)rnd.NextDouble() * 0.015m));
            var low = PriceRules.RoundTick(Math.Min(open, close) * (1 - (decimal)rnd.NextDouble() * 0.015m));
            candles.Add(new PriceCandle
            {
                Symbol = symbol, Date = date, Open = open, High = high, Low = low,
                Close = PriceRules.RoundTick(close), Volume = rnd.NextInt64(500_000, 15_000_000)
            });
            close = open;
            date = date.AddDays(-1);
        }
        return candles;
    }
}
