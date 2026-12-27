using Microsoft.EntityFrameworkCore;
using StockAI.Api.Data;
using StockAI.Api.Dtos;
using StockAI.Api.Services.Ai;

namespace StockAI.Api.Services;

public class TradingException(string message) : Exception(message);

/// <summary>
/// Phần chưa thanh toán (T+2) và phần đang bị giữ cho lệnh chờ khớp của một danh mục.
/// ReservedCash: tiền phong toả cho lệnh mua chờ; ReservedShares: cổ phiếu giữ cho lệnh bán chờ.
/// </summary>
public record Balances(decimal PendingCash, Dictionary<string, List<PendingLotDto>> PendingBuys,
    decimal ReservedCash = 0, Dictionary<string, long>? ReservedShares = null, int OpenOrders = 0)
{
    public static readonly Balances Empty = new(0, []);
    public long PendingQty(string symbol) => PendingBuys.TryGetValue(symbol, out var l) ? l.Sum(x => x.Quantity) : 0;
    public long ReservedQty(string symbol) => ReservedShares?.GetValueOrDefault(symbol) ?? 0;
}

/// <summary>
/// Khớp lệnh (demo) cho danh mục người dùng và AI, theo nghiệp vụ HOSE:
/// - Lệnh khớp ngay theo giá thị trường hiện tại, chỉ trong giờ giao dịch; lô 100, tối đa 500.000 cp/lệnh.
/// - Thanh toán T+2: cổ phiếu mua về tài khoản 13:00 ngày T+2 mới bán được (không mua-bán trong ngày);
///   tiền bán về 13:00 T+2 mới dùng để mua được (không ứng trước).
/// - Phí môi giới 0.15% hai chiều, thuế bán 0.1%.
/// </summary>
public class TradingService(AppDbContext db, MarketState market)
{
    public const decimal DefaultInitialCash = 100_000_000; // 100 triệu VND tiền ảo

    /// <summary>Lệnh thị trường: khớp ngay theo giá hiện tại, chỉ trong giờ giao dịch.</summary>
    public async Task<Trade> PlaceMarketOrderAsync(int portfolioId, string symbol, OrderSide side, long quantity,
        string? note = null, long? aiRunId = null, CancellationToken ct = default, bool anytime = false)
    {
        var now = DateTime.UtcNow;
        if (!anytime && PriceRules.EnforceSessionHours && !PriceRules.IsTradingTime(now))
            throw new TradingException($"Ngoài giờ giao dịch ({PriceRules.SessionName(now)}). Lệnh chỉ khớp 9:00–11:30 và 13:00–14:45, thứ 2–6. " +
                "Bạn có thể đặt lệnh LO/ATO/ATC để chờ khớp ở phiên tới.");
        var stock = market.Get(symbol.Trim().ToUpperInvariant()) ?? throw new TradingException($"Không tìm thấy mã {symbol}.");
        return await ExecuteAsync(portfolioId, stock.Symbol, side, quantity, stock.Price, note, aiRunId, null, ct);
    }

    /// <summary>
    /// Khớp một lệnh ở giá cho trước (lệnh thị trường hoặc lệnh chờ đến lúc khớp).
    /// fillingOrderId: lệnh chờ đang được khớp — phần tiền/cổ phiếu nó đang giữ được trả lại để dùng cho chính nó.
    /// </summary>
    public async Task<Trade> ExecuteAsync(int portfolioId, string symbol, OrderSide side, long quantity, decimal price,
        string? note, long? aiRunId, long? fillingOrderId, CancellationToken ct)
    {
        symbol = symbol.Trim().ToUpperInvariant();
        var now = DateTime.UtcNow;
        ValidateQuantity(quantity);
        if (price <= 0) throw new TradingException($"Mã {symbol} chưa có giá.");
        var portfolio = await db.Portfolios.Include(p => p.Holdings).FirstOrDefaultAsync(p => p.Id == portfolioId, ct)
                        ?? throw new TradingException("Không tìm thấy danh mục.");
        var bal = await GetBalancesAsync(portfolioId, ct, fillingOrderId);

        var value = price * quantity;
        var holding = portfolio.Holdings.FirstOrDefault(h => h.Symbol == symbol);
        var trade = new Trade
        {
            PortfolioId = portfolioId, Symbol = symbol, Side = side, Quantity = quantity,
            Price = price, Note = note, AiRunId = aiRunId, CreatedAt = now,
            SettleAt = portfolio.Kind == PortfolioKind.Demo ? now : PriceRules.SettleAt(now), // demo: T+0, mua xong bán được ngay
        };

        if (side == OrderSide.Buy)
        {
            trade.Fee = Math.Round(value * PriceRules.FeeRate);
            var total = value + trade.Fee;
            var buyingPower = portfolio.Cash - bal.PendingCash - bal.ReservedCash;
            if (buyingPower < total)
                throw new TradingException($"Không đủ sức mua. Cần {total:N0}, sức mua {buyingPower:N0}" +
                    (bal.PendingCash > 0 ? $" (tiền bán chờ về T+2: {bal.PendingCash:N0})" : "") +
                    (bal.ReservedCash > 0 ? $" (đang giữ cho lệnh chờ: {bal.ReservedCash:N0})" : "") + ".");

            portfolio.Cash -= total;
            if (holding is null)
            {
                holding = new Holding { PortfolioId = portfolioId, Symbol = symbol, Quantity = 0, AvgPrice = 0, OpenedAt = now };
                portfolio.Holdings.Add(holding);
            }
            // Giá vốn bình quân bao gồm phí mua
            holding.AvgPrice = Math.Round((holding.AvgPrice * holding.Quantity + total) / (holding.Quantity + quantity), 2);
            holding.Quantity += quantity;
        }
        else
        {
            var available = (holding?.Quantity ?? 0) - bal.PendingQty(symbol) - bal.ReservedQty(symbol);
            if (available < quantity)
            {
                var pending = bal.PendingQty(symbol);
                var reserved = bal.ReservedQty(symbol);
                throw new TradingException($"Không đủ {symbol} khả dụng để bán: khả dụng {Math.Max(available, 0):N0}" +
                    (pending > 0 ? $", {pending:N0} cp đang chờ về (T+2, về lúc {PriceRules.ToVn(bal.PendingBuys[symbol].Min(l => l.SettleAt)):HH:mm dd/MM})" : "") +
                    (reserved > 0 ? $", {reserved:N0} cp đang giữ cho lệnh bán chờ" : "") + ".");
            }

            trade.Fee = Math.Round(value * (PriceRules.FeeRate + PriceRules.SellTaxRate));
            trade.RealizedPnl = Math.Round((price - holding!.AvgPrice) * quantity - trade.Fee, 2);
            portfolio.Cash += value - trade.Fee; // tiền về T+2: chưa tính vào sức mua cho tới khi SettleAt
            holding.Quantity -= quantity;
            if (holding.Quantity == 0) db.Holdings.Remove(holding);
        }

        db.Trades.Add(trade);
        await db.SaveChangesAsync(ct);
        return trade;
    }

    /// <summary>
    /// Cổ phiếu mua và tiền bán chưa về tài khoản (SettleAt &gt; hiện tại), cộng phần giữ cho lệnh chờ khớp.
    /// excludeOrderId: bỏ qua phần giữ của lệnh này (khi chính nó đang được khớp).
    /// </summary>
    public async Task<Balances> GetBalancesAsync(int portfolioId, CancellationToken ct = default, long? excludeOrderId = null)
    {
        var now = DateTime.UtcNow;
        var pending = await db.Trades.AsNoTracking()
            .Where(t => t.PortfolioId == portfolioId && t.SettleAt > now)
            .Select(t => new { t.Symbol, t.Side, t.Quantity, t.Price, t.Fee, t.SettleAt })
            .ToListAsync(ct);
        var cash = pending.Where(t => t.Side == OrderSide.Sell).Sum(t => t.Price * t.Quantity - t.Fee);
        var buys = pending.Where(t => t.Side == OrderSide.Buy)
            .GroupBy(t => t.Symbol)
            .ToDictionary(g => g.Key, g => g.OrderBy(t => t.SettleAt).Select(t => new PendingLotDto(t.Quantity, t.SettleAt)).ToList());

        var open = await db.Orders.AsNoTracking()
            .Where(o => o.PortfolioId == portfolioId && o.Status == OrderStatus.Pending && o.Id != (excludeOrderId ?? 0))
            .ToListAsync(ct);
        var reservedCash = open.Where(o => o.Side == OrderSide.Buy).Sum(ReservedFor);
        var reservedShares = open.Where(o => o.Side == OrderSide.Sell)
            .GroupBy(o => o.Symbol).ToDictionary(g => g.Key, g => g.Sum(o => o.Quantity));
        return new Balances(cash, buys, reservedCash, reservedShares, open.Count);
    }

    /// <summary>
    /// Tiền phong toả cho một lệnh mua chờ: LO theo giá đặt; ATO/ATC theo giá trần (như công ty chứng khoán thật), cộng phí.
    /// </summary>
    public decimal ReservedFor(Order o)
    {
        if (o.Side != OrderSide.Buy) return 0;
        var price = o.LimitPrice ?? (market.Get(o.Symbol) is { } s && s.RefPrice > 0 ? PriceRules.Ceiling(s.RefPrice) : market.PriceOf(o.Symbol));
        return Math.Round(price * o.Quantity * (1 + PriceRules.FeeRate));
    }

    private static void ValidateQuantity(long quantity)
    {
        if (quantity <= 0 || quantity % PriceRules.LotSize != 0)
            throw new TradingException($"Khối lượng phải là bội số của {PriceRules.LotSize}.");
        if (quantity > PriceRules.MaxOrderQuantity)
            throw new TradingException($"Tối đa {PriceRules.MaxOrderQuantity:N0} cp mỗi lệnh.");
    }

    // ---------------- Lệnh chờ khớp (LO / ATO / ATC) ----------------

    /// <summary>Phiên áp dụng cho lệnh đặt lúc này: hôm nay nếu còn trước 14:45 ngày giao dịch, ngược lại phiên kế tiếp.</summary>
    public static DateOnly OrderTradeDate(DateTime utc)
    {
        var vn = PriceRules.ToVn(utc);
        var d = DateOnly.FromDateTime(vn);
        if (!PriceRules.EnforceSessionHours) return d; // chế độ thử: khớp ngay hôm nay
        if (PriceRules.IsTradingDay(d) && TimeOnly.FromDateTime(vn) < PriceRules.AtcEnd) return d;
        return PriceRules.AddTradingDays(d, 1);
    }

    public async Task<Order> PlacePendingOrderAsync(int portfolioId, string symbol, OrderSide side, OrderType type,
        long quantity, decimal? limitPrice, string? note = null, CancellationToken ct = default)
    {
        symbol = symbol.Trim().ToUpperInvariant();
        ValidateQuantity(quantity);
        var stock = market.Get(symbol) ?? throw new TradingException($"Không tìm thấy mã {symbol}.");
        var now = DateTime.UtcNow;
        var tradeDate = OrderTradeDate(now);
        var vnTime = TimeOnly.FromDateTime(PriceRules.ToVn(now));
        var isToday = tradeDate == PriceRules.VnToday();

        if (type == OrderType.ATO && isToday && vnTime >= PriceRules.AtoEnd && PriceRules.EnforceSessionHours)
            throw new TradingException("Đã qua phiên ATO (9:00–9:15) hôm nay. Dùng lệnh LO hoặc lệnh thị trường.");

        if (type == OrderType.LO)
        {
            if (limitPrice is not { } lp || lp <= 0) throw new TradingException("Lệnh LO cần giá đặt.");
            if (lp % PriceRules.TickSize(lp) != 0)
                throw new TradingException($"Giá {lp:N0} sai bước giá. Bước giá HOSE: dưới 10.000đ là 10đ, 10.000–49.950đ là 50đ, từ 50.000đ là 100đ.");
            // Biên độ ±7% quanh giá tham chiếu của phiên áp dụng (phiên sau: tham chiếu ≈ giá hiện tại)
            var reference = isToday && stock.RefPrice > 0 ? stock.RefPrice : stock.Price;
            if (reference > 0)
            {
                var (floor, ceiling) = (PriceRules.Floor(reference), PriceRules.Ceiling(reference));
                if (lp < floor || lp > ceiling)
                    throw new TradingException($"Giá {lp:N0} ngoài biên độ ±7%: sàn {floor:N0} – trần {ceiling:N0}.");
            }
        }
        else limitPrice = null;

        var order = new Order
        {
            PortfolioId = portfolioId, Symbol = symbol, Side = side, Type = type, Quantity = quantity,
            LimitPrice = limitPrice, TradeDate = tradeDate, Status = OrderStatus.Pending, CreatedAt = now, UpdatedAt = now, Note = note,
        };

        // Kiểm tra đủ tiền / cổ phiếu (tính cả phần đã giữ cho các lệnh chờ khác)
        var portfolio = await db.Portfolios.Include(p => p.Holdings).FirstOrDefaultAsync(p => p.Id == portfolioId, ct)
                        ?? throw new TradingException("Không tìm thấy danh mục.");
        var bal = await GetBalancesAsync(portfolioId, ct);
        if (side == OrderSide.Buy)
        {
            var need = ReservedFor(order);
            var power = portfolio.Cash - bal.PendingCash - bal.ReservedCash;
            if (power < need)
                throw new TradingException($"Không đủ sức mua để giữ cho lệnh: cần {need:N0}" +
                    (type == OrderType.LO ? "" : " (lệnh ATO/ATC giữ tiền theo giá trần)") + $", sức mua {power:N0}.");
        }
        else
        {
            // Cổ phiếu sẽ về trước phiên áp dụng vẫn được bán (vd đặt tối T+1 cho phiên T+2 chiều)
            var holding = portfolio.Holdings.FirstOrDefault(h => h.Symbol == symbol);
            var available = (holding?.Quantity ?? 0) - bal.PendingQty(symbol) - bal.ReservedQty(symbol);
            if (available < quantity)
                throw new TradingException($"Không đủ {symbol} khả dụng để đặt bán: khả dụng {Math.Max(available, 0):N0}" +
                    (bal.ReservedQty(symbol) > 0 ? $" ({bal.ReservedQty(symbol):N0} cp đang giữ cho lệnh bán khác)" : "") + ".");
        }

        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        return order;
    }

    public async Task<Order> CancelOrderAsync(int portfolioId, long orderId, CancellationToken ct = default)
    {
        var o = await db.Orders.FirstOrDefaultAsync(x => x.Id == orderId && x.PortfolioId == portfolioId, ct)
                ?? throw new TradingException("Không tìm thấy lệnh.");
        if (o.Status != OrderStatus.Pending) throw new TradingException("Lệnh không còn chờ khớp, không huỷ được.");
        o.Status = OrderStatus.Cancelled;
        o.Message = "Bạn đã huỷ lệnh.";
        o.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return o;
    }

    public OrderDto ToDto(Order o) => new(o.Id, o.Symbol, o.Side.ToString(), o.Type.ToString(), o.Quantity, o.LimitPrice,
        o.TradeDate, o.Status.ToString(), o.CreatedAt, o.UpdatedAt, o.FilledPrice, o.TradeId, o.Message,
        o.Status == OrderStatus.Pending ? ReservedFor(o) : 0);

    public async Task<PortfolioDto> ToDtoAsync(Portfolio p, CancellationToken ct = default) =>
        ToDto(p, await GetBalancesAsync(p.Id, ct));

    public PortfolioDto ToDto(Portfolio p, Balances? bal = null)
    {
        bal ??= Balances.Empty;
        var holdings = p.Holdings.Where(h => h.Quantity > 0).Select(h =>
        {
            var price = market.PriceOf(h.Symbol);
            var mv = price * h.Quantity;
            var cost = h.AvgPrice * h.Quantity;
            var pendingLots = bal.PendingBuys.GetValueOrDefault(h.Symbol) ?? [];
            var pending = Math.Min(pendingLots.Sum(l => l.Quantity), h.Quantity);
            var available = Math.Max(0, h.Quantity - pending - bal.ReservedQty(h.Symbol));
            return new HoldingDto(h.Symbol, h.Quantity, available, pending, pendingLots,
                h.AvgPrice, price, mv, mv - cost, cost == 0 ? 0 : Math.Round((mv - cost) / cost * 100, 2),
                h.OpenedAt, h.Thesis, h.StopPrice, h.TargetPrice, h.HorizonDays);
        }).OrderByDescending(h => h.MarketValue).ToList();

        var equity = p.Cash + holdings.Sum(h => h.MarketValue);
        var config = p.Kind == PortfolioKind.Ai ? AiPlayConfig.Parse(p.AiConfigJson) : null;
        return new PortfolioDto(p.Id, p.Kind.ToString(), p.InitialCash, p.Cash, p.Cash - bal.PendingCash - bal.ReservedCash, bal.PendingCash,
            equity, equity - p.InitialCash, Math.Round((equity - p.InitialCash) / p.InitialCash * 100, 2),
            holdings, p.AutoTrade, config?.RiskLevel ?? p.RiskLevel, p.LastAiRunAt, config,
            p.PausedUntil, p.PauseReason, bal.ReservedCash, bal.OpenOrders);
    }

    /// <summary>Lấy (hoặc tạo) danh mục. Danh mục AI phân biệt theo bot (gemini, chatgpt...).</summary>
    public async Task<Portfolio> GetPortfolioAsync(int userId, PortfolioKind kind, CancellationToken ct = default, string bot = "")
    {
        if (kind != PortfolioKind.Ai) bot = "";
        var p = await db.Portfolios.Include(x => x.Holdings)
            .FirstOrDefaultAsync(x => x.UserId == userId && x.Kind == kind && x.AiBot == bot, ct);
        if (p is not null) return p;

        p = new Portfolio { UserId = userId, Kind = kind, AiBot = bot, InitialCash = DefaultInitialCash, Cash = DefaultInitialCash };
        if (kind == PortfolioKind.Ai) p.AiConfigJson = new AiPlayConfig().ToJson();
        db.Portfolios.Add(p);
        try
        {
            await db.SaveChangesAsync(ct);
            return p;
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            // Request khác vừa tạo cùng danh mục (gọi song song) → dùng bản đã có
            db.Entry(p).State = EntityState.Detached;
            return await db.Portfolios.Include(x => x.Holdings)
                .FirstAsync(x => x.UserId == userId && x.Kind == kind && x.AiBot == bot, ct);
        }
    }
}
