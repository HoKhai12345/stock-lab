export type Role = 'SuperAdmin' | 'Admin' | 'User';
export interface User { id: number; username: string; email: string; fullName: string; role: Role; }
export interface AuthResponse { token: string; expiresAt: string; user: User; }

export interface Stock {
  symbol: string; name: string; exchange: string; industry: string;
  refPrice: number; ceiling: number; floor: number; price: number;
  open: number; high: number; low: number; change: number; changePercent: number;
  volume: number; updatedAt: string;
}

export interface Candle { date: string; open: number; high: number; low: number; close: number; volume: number; }
export interface MarketIndex { name: string; value: number; change: number; changePercent: number; advancers: number; decliners: number; unchanged: number; }
export interface News { id: number; symbol: string | null; title: string; summary: string; source: string; url: string | null; sentiment: number; publishedAt: string; }

export interface PendingLot { quantity: number; settleAt: string; }
/** quantity = tổng; available = đã về (bán được); pending = chờ về T+2 */
export interface Holding {
  symbol: string; quantity: number; available: number; pending: number; pendingLots: PendingLot[];
  avgPrice: number; marketPrice: number; marketValue: number; unrealizedPnl: number; unrealizedPnlPercent: number;
  openedAt: string | null; thesis: string | null; stopPrice: number | null; targetPrice: number | null; horizonDays: number | null;
}
/** cash = tổng tiền (kể cả tiền bán chờ về); buyingPower = sức mua; pendingCash = tiền bán chờ về T+2 */
export interface Portfolio {
  id: number; kind: 'Human' | 'Ai'; initialCash: number; cash: number; buyingPower: number; pendingCash: number;
  equity: number; pnl: number; returnPercent: number; holdings: Holding[];
  autoTrade: boolean; riskLevel: RiskLevel; lastAiRunAt: string | null; config: AiPlayConfig | null;
  pausedUntil: string | null; pauseReason: string | null; reservedCash: number; openOrders: number;
}
export type RiskLevel = 'conservative' | 'balanced' | 'aggressive' | 'custom';
export type AiStyle = 'short' | 'swing' | 'position' | 'value';
export type AiUniverse = 'all' | 'watchlist' | 'custom';
export interface AiPlayConfig {
  riskLevel: RiskLevel; maxWeightPercent: number; maxPositions: number; minCashPercent: number;
  stopLossPercent: number | null; takeProfitPercent: number | null;
  universe: AiUniverse; symbols: string[]; style: AiStyle; instructions: string; schedule: string[];
  maxDailyLossPercent: number | null; maxDrawdownPercent: number | null; maxTradesPerDay: number; maxErrorsInRow: number; maxVolumePercent: number;
}
export interface MarketSession {
  timeVn: string; session: string; isTradingTime: boolean; enforceSessionHours: boolean;
  settlementDays: number; settlementTime: string; nextTradingDay: string;
}

export interface Trade { id: number; symbol: string; side: 'Buy' | 'Sell'; quantity: number; price: number; fee: number; realizedPnl: number | null; note: string | null; aiRunId: number | null; createdAt: string; settleAt: string; }

export interface AiDecision { symbol: string; action: string; quantity: number; reason: string; confidence: number; executed: boolean; error: string | null; }
export interface AiTarget {
  symbol: string; weight: number; reason: string; confidence: number;
  thesis: string | null; stopLoss: number | null; takeProfit: number | null; horizonDays: number | null;
}
export interface AiJournal { id: number; createdAt: string; kind: 'plan' | 'review' | 'lesson'; symbol: string | null; text: string; aiRunId: number | null; }
export interface AiRun { id: number; createdAt: string; engine: string; model: string; phase: string; newsDigest: string; marketView: string; targets: AiTarget[]; decisions: AiDecision[]; error: string | null; }
export interface AiBot { id: string; name: string; provider: string; model: string; color: string; active: boolean; disabledReason: string | null; }

export interface EquityPoint { time: string; equity: number; }
export interface Performance { id: string; name: string; color: string; equity: number; returnPercent: number; tradeCount: number; closedTrades: number; winRate: number; realizedPnl: number; maxDrawdownPercent: number; curve: EquityPoint[]; }
export interface Compare { participants: Performance[]; leaderId: string; verdict: string; }
export interface EquitySeries { name: string; color: string; points: EquityPoint[]; }

export interface TradingDay {
  date: string; final: boolean; live: boolean; startEquity: number; endEquity: number; dayPnl: number;
  dayChangePercent: number; returnPercent: number; indexChangePercent: number | null; cash: number; buyingPower: number;
  pendingCash: number; holdingsValue: number; buys: number; sells: number; buyValue: number; sellValue: number; fees: number;
  realizedPnl: number; aiRuns: number; aiErrors: number; dayPlan: string | null; review: string | null;
}
export interface DayHolding { symbol: string; quantity: number; avgPrice: number; closePrice: number; value: number; pnlPercent: number; stopPrice: number | null; targetPrice: number | null; thesis: string | null; }
export interface TradingDayDetail { day: TradingDay; holdings: DayHolding[]; trades: Trade[]; runs: AiRun[]; journal: AiJournal[]; }

export type TradeSource = 'ai' | 'stop' | 'manual';
export interface TradeRow { trade: Trade; source: TradeSource; phase: string | null; }
export interface TradeSummary { buys: number; sells: number; buyValue: number; sellValue: number; fees: number; realizedPnl: number; closedTrades: number; wins: number; winRate: number; }
export interface TradePage { total: number; page: number; pageSize: number; items: TradeRow[]; summary: TradeSummary; symbols: string[]; }
export interface TradeQuery { symbol?: string; side?: string; source?: string; from?: string; to?: string; page?: number; pageSize?: number; }

export type ActivityType = 'analysis' | 'trade' | 'stop' | 'plan' | 'review' | 'lesson' | 'error';
export interface Activity {
  time: string; type: ActivityType; level: 'info' | 'success' | 'warn' | 'error'; title: string; detail: string | null;
  symbol: string | null; runId: number | null; phase: string | null; decisions: AiDecision[] | null;
}
export interface ActivityPage { total: number; page: number; pageSize: number; items: Activity[]; counts: Record<string, number>; }
export interface ActivityQuery { types?: string; from?: string; to?: string; symbol?: string; page?: number; pageSize?: number; }

export type ChartRange = '1D' | '5D' | '1M' | '1Y' | '5Y';
export interface ChartPoint { time: string; open: number; high: number; low: number; close: number; volume: number; }
export interface ChartData {
  symbol: string; range: ChartRange; resolution: string; intraday: boolean; basePrice: number; lastPrice: number;
  change: number; changePercent: number; high: number; low: number; volume: number; source: string; points: ChartPoint[];
}

// Lệnh chờ khớp
export type OrderType = 'LO' | 'ATO' | 'ATC';
export type OrderStatus = 'Pending' | 'Filled' | 'Cancelled' | 'Expired' | 'Rejected';
export interface PendingOrder {
  id: number; symbol: string; side: 'Buy' | 'Sell'; type: OrderType; quantity: number; limitPrice: number | null; tradeDate: string;
  status: OrderStatus; createdAt: string; updatedAt: string; filledPrice: number | null; tradeId: number | null; message: string | null; reserved: number;
}

// Cảnh báo & thông báo
export type AlertKind = 'above' | 'below' | 'changeUp' | 'changeDown' | 'volume';
export interface PriceAlert {
  id: number; symbol: string; kind: AlertKind; value: number; note: string | null; active: boolean;
  createdAt: string; triggeredAt: string | null; triggeredPrice: number | null;
}
export interface AppNotification { id: number; kind: string; title: string; body: string | null; link: string | null; read: boolean; createdAt: string; }
export interface NotificationList { unread: number; items: AppNotification[]; }

// Điểm mua/bán trên biểu đồ
export interface ChartTrade { id: number; time: string; side: 'Buy' | 'Sell'; quantity: number; price: number; realizedPnl: number | null; who: string; whoName: string; color: string; }

// Backtest
export interface BacktestRequest { days: number; initialCash: number; config: AiPlayConfig; rebalanceEvery: number; }
export interface BacktestPoint { date: string; equity: number; benchmark: number; cash: number; positions: number; }
export interface BacktestTrade { date: string; symbol: string; side: 'Buy' | 'Sell'; quantity: number; price: number; fee: number; realizedPnl: number | null; realizedPnlPercent: number | null; reason: string; }
export interface BacktestResult {
  from: string; to: string; tradingDays: number; initialCash: number; finalEquity: number; returnPercent: number; benchmarkReturnPercent: number;
  maxDrawdownPercent: number; sharpe: number | null; trades: number; closedTrades: number; winRatePercent: number; totalFees: number;
  bestTradePercent: number; worstTradePercent: number; stopLossHits: number; takeProfitHits: number; strategy: string; notes: string[];
  curve: BacktestPoint[]; tradeLog: BacktestTrade[]; finalHoldings: { symbol: string; quantity: number; avgPrice: number; price: number; pnlPercent: number }[];
}

// Tình trạng hệ thống
export interface StatusCheck { key: string; name: string; level: 'ok' | 'warn' | 'error'; detail: string; lastAt: string | null; }
export interface BotStatus {
  id: string; name: string; provider: string; model: string; active: boolean; disabledReason: string | null; autoTrade: boolean;
  lastRunAt: string | null; lastError: string | null; nextRunAt: string | null; pausedUntil: string | null; pauseReason: string | null;
  runsToday: number; errorsToday: number;
}
export interface SystemStatus {
  serverTime: string; timeVn: string; session: string; enforceSessionHours: boolean; startedAt: string;
  overall: 'ok' | 'warn' | 'error'; checks: StatusCheck[]; bots: BotStatus[];
}

export interface PositionEvent { id: number; time: string; side: 'Buy' | 'Sell'; quantity: number; price: number; fee: number; realizedPnl: number | null; note: string | null; quantityAfter: number; }
export interface Position {
  symbol: string; name: string; open: boolean; openedAt: string; closedAt: string | null; daysHeld: number;
  quantity: number; maxQuantity: number; boughtQuantity: number; soldQuantity: number;
  avgBuyPrice: number; avgSellPrice: number | null; marketPrice: number | null; buyValue: number; sellValue: number; fees: number;
  realizedPnl: number; unrealizedPnl: number | null; totalPnl: number; totalPnlPercent: number | null; events: PositionEvent[];
}
export interface PositionSummary { openCount: number; closedCount: number; winCount: number; lossCount: number; realizedPnl: number; unrealizedPnl: number; positions: Position[]; }
export interface ChatMessage { id: number; role: 'user' | 'assistant'; content: string; createdAt: string; }
export interface ChatReply { question: ChatMessage; answer: ChatMessage; }

// Tổng quan thị trường
export type OverviewPeriod = '1D' | '1W' | '1M' | '3M' | '6M';
export interface HeatStock { symbol: string; name: string; price: number; changePercent: number; value: number; status: '' | 'ceiling' | 'floor'; }
export interface Sector { industry: string; changePercent: number; value: number; up: number; down: number; flat: number; stocks: HeatStock[]; }
export interface Bucket { label: string; from: number | null; to: number | null; count: number; symbols: string[]; }
export interface Breadth { up: number; down: number; flat: number; ceiling: number; floor: number; avgChangePercent: number; totalValue: number; }
export interface Overview {
  period: OverviewPeriod; time: string; breadth: Breadth; sectors: Sector[]; distribution: Bucket[];
  topGainers: HeatStock[]; topLosers: HeatStock[]; topValue: HeatStock[];
}
export type ActionKey = 'buy' | 'accumulate' | 'hold' | 'reduce' | 'sell';
export interface Recommendation {
  symbol: string; name: string; industry: string; price: number; changePercent: number; score: number; action: string; actionKey: ActionKey;
  reasons: string[]; rsi14: number | null; ma20: number | null; ma50: number | null; macdHist: number | null; volRatio20: number | null;
  trend: string; return5d: number; return20d: number; return60d: number; newsSentiment: number; newsCount: number;
  support: number | null; resistance: number | null; stopLoss: number; takeProfit: number;
}

// Danh mục thật nhập tay
export interface RealTrade { id: number; symbol: string; side: 'Buy' | 'Sell'; quantity: number; price: number; fee: number; tax: number; value: number; tradeDate: string; note: string | null; realizedPnl: number | null; }
export interface RealTradeInput { symbol: string; side: 'Buy' | 'Sell'; quantity: number; price: number; fee: number | null; tax: number | null; tradeDate: string; note: string | null; }
export type CashKind = 'deposit' | 'withdraw' | 'dividend' | 'other';
export interface RealCash { id: number; date: string; amount: number; kind: CashKind; note: string | null; }
export interface RealSignal { action: string; actionKey: ActionKey; score: number; stopLoss: number; takeProfit: number; rsi14: number | null; trend: string; reasons: string[]; }
export interface RealPosition {
  symbol: string; name: string; industry: string; quantity: number; avgCost: number; price: number; refPrice: number; marketValue: number; costValue: number;
  unrealizedPnl: number; unrealizedPnlPercent: number; dayPnl: number; dayChangePercent: number; weight: number; realizedPnl: number;
  firstBuy: string | null; holdingDays: number; signal: RealSignal | null; alerts: string[];
  planStop: number | null; planTarget: number | null; thesis: string | null; lastNote: string | null;
}
export interface RealSlice { name: string; value: number; weight: number; }
export interface RealCurvePoint { date: string; marketValue: number; costBasis: number; pnl: number; }
export interface RealSummary {
  cash: number; netDeposits: number; hasCashFlows: boolean; holdingsValue: number; costValue: number; equity: number;
  unrealizedPnl: number; realizedPnl: number; dividends: number; totalFees: number; totalPnl: number; totalPnlPercent: number;
  dayPnl: number; dayPnlPercent: number; tradeCount: number; positions: RealPosition[];
  closed: { symbol: string; realizedPnl: number; trades: number }[]; industries: RealSlice[]; warnings: string[]; curve: RealCurvePoint[];
  manualTotal: number | null; manualTotalDate: string | null; hasDeposits: boolean;
}
