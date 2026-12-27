import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../environments/environment';
import { AccountService } from './account.service';
import {
  AiBot, AiJournal, AiPlayConfig, AiRun, Candle, Compare, MarketIndex, MarketSession, News, Portfolio, Stock, Trade,
  ChartData, ChartRange, TradingDay, TradingDayDetail, TradePage, TradeQuery, ActivityPage, ActivityQuery,
  PendingOrder, OrderType, PriceAlert, AlertKind, NotificationList, ChartTrade, BacktestRequest, BacktestResult, SystemStatus,
  PositionSummary, ChatMessage, ChatReply,
  Overview, OverviewPeriod, Recommendation, RealSummary, RealTrade, RealTradeInput, RealCash, CashKind,
} from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private http = inject(HttpClient);
  private base = environment.apiUrl;
  private account = inject(AccountService);
  /** Tham số account=demo khi đang ở tài khoản demo (đọc signal → effect gọi API sẽ tự chạy lại khi đổi tài khoản). */
  private get acc(): Record<string, string> { return this.account.demo() ? { account: 'demo' } : {}; }
  private get me(): 'human' | 'demo' { return this.account.demo() ? 'demo' : 'human'; }

  // Thị trường
  stocks() { return this.http.get<Stock[]>(`${this.base}/market/stocks`); }
  stock(symbol: string) { return this.http.get<Stock>(`${this.base}/market/stocks/${symbol}`); }
  candles(symbol: string, days = 180) { return this.http.get<Candle[]>(`${this.base}/market/stocks/${symbol}/candles`, { params: { days } }); }
  chart(symbol: string, range: ChartRange) { return this.http.get<ChartData>(`${this.base}/market/stocks/${symbol}/chart`, { params: { range } }); }
  index() { return this.http.get<MarketIndex>(`${this.base}/market/index`); }
  session() { return this.http.get<MarketSession>(`${this.base}/market/session`); }
  news(symbol?: string, take = 30) {
    const params: Record<string, string | number> = { take };
    if (symbol) params['symbol'] = symbol;
    return this.http.get<News[]>(`${this.base}/market/news`, { params });
  }
  watchlist() { return this.http.get<string[]>(`${this.base}/market/watchlist`); }
  watch(symbol: string) { return this.http.post<void>(`${this.base}/market/watchlist/${symbol}`, {}); }
  unwatch(symbol: string) { return this.http.delete<void>(`${this.base}/market/watchlist/${symbol}`); }

  // Giao dịch của người chơi
  portfolio() { return this.http.get<Portfolio>(`${this.base}/trading/portfolio`, { params: this.acc }); }
  placeOrder(symbol: string, side: 'Buy' | 'Sell', quantity: number) {
    return this.http.post<Trade>(`${this.base}/trading/orders`, { symbol, side, quantity }, { params: this.acc });
  }
  orders(kind: 'human' | 'ai' = 'human', bot = '', take = 100) {
    return this.http.get<Trade[]>(`${this.base}/trading/orders`, { params: { kind: kind === 'human' ? this.me : kind, bot, take } });
  }
  reset() { return this.http.post<void>(`${this.base}/trading/reset`, {}, { params: this.acc }); }

  // AI
  aiBots() { return this.http.get<AiBot[]>(`${this.base}/ai/bots`); }
  aiPortfolio(bot: string) { return this.http.get<Portfolio>(`${this.base}/ai/${bot}/portfolio`); }
  aiSettings(bot: string, autoTrade: boolean, config: AiPlayConfig) { return this.http.put<Portfolio>(`${this.base}/ai/${bot}/settings`, { autoTrade, config }); }
  aiRun(bot: string) { return this.http.post<AiRun>(`${this.base}/ai/${bot}/run`, {}); }
  aiRuns(bot: string, take = 20) { return this.http.get<AiRun[]>(`${this.base}/ai/${bot}/runs`, { params: { take } }); }
  aiJournal(bot: string, take = 40) { return this.http.get<AiJournal[]>(`${this.base}/ai/${bot}/journal`, { params: { take } }); }
  historyDays(who: string, take = 60) { return this.http.get<TradingDay[]>(`${this.base}/history/${who}/days`, { params: { take } }); }
  historyDay(who: string, date: string) { return this.http.get<TradingDayDetail>(`${this.base}/history/${who}/days/${date}`); }
  historyTrades(who: string, q: TradeQuery) { return this.http.get<TradePage>(`${this.base}/history/${who}/trades`, { params: clean(q) }); }
  historyActivity(who: string, q: ActivityQuery) { return this.http.get<ActivityPage>(`${this.base}/history/${who}/activity`, { params: clean(q) }); }
  compare() { return this.http.get<Compare>(`${this.base}/ai/compare`); }
  aiResume(bot: string) { return this.http.post<Portfolio>(`${this.base}/ai/${bot}/resume`, {}); }

  // Nhật ký vị thế (mỗi vòng mua → bán hết)
  positions(kind: 'human' | 'ai' = 'human', bot = '') {
    return this.http.get<PositionSummary>(`${this.base}/trading/positions`, { params: kind === 'ai' ? { kind, bot } : { kind: this.me } });
  }

  // Trò chuyện với AI
  chatHistory(bot: string) { return this.http.get<ChatMessage[]>(`${this.base}/ai/${bot}/chat`); }
  chat(bot: string, message: string) { return this.http.post<ChatReply>(`${this.base}/ai/${bot}/chat`, { message }); }
  clearChat(bot: string) { return this.http.delete<void>(`${this.base}/ai/${bot}/chat`); }
  addInstruction(bot: string, text: string) { return this.http.post<Portfolio>(`${this.base}/ai/${bot}/instructions`, { text }); }

  // Lệnh chờ khớp LO/ATO/ATC
  placePending(symbol: string, side: 'Buy' | 'Sell', type: OrderType, quantity: number, price: number | null) {
    return this.http.post<PendingOrder>(`${this.base}/trading/pending-orders`, { symbol, side, type, quantity, price }, { params: this.acc });
  }
  pendingOrders(status: 'open' | 'all' = 'open', symbol = '') { return this.http.get<PendingOrder[]>(`${this.base}/trading/pending-orders`, { params: { ...clean({ status, symbol }), ...this.acc } }); }
  cancelPending(id: number) { return this.http.delete<PendingOrder>(`${this.base}/trading/pending-orders/${id}`, { params: this.acc }); }

  // Cảnh báo giá & thông báo
  alerts(symbol = '') { return this.http.get<PriceAlert[]>(`${this.base}/alerts`, { params: clean({ symbol }) }); }
  addAlert(symbol: string, kind: AlertKind, value: number, note: string) { return this.http.post<PriceAlert>(`${this.base}/alerts`, { symbol, kind, value, note }); }
  deleteAlert(id: number) { return this.http.delete<void>(`${this.base}/alerts/${id}`); }
  notifications(take = 30) { return this.http.get<NotificationList>(`${this.base}/notifications`, { params: { take } }); }
  readNotification(id: number) { return this.http.post<void>(`${this.base}/notifications/${id}/read`, {}); }
  readAllNotifications() { return this.http.post<void>(`${this.base}/notifications/read-all`, {}); }

  myTrades(symbol: string) { return this.http.get<ChartTrade[]>(`${this.base}/market/stocks/${symbol}/my-trades`); }
  backtest(req: BacktestRequest) { return this.http.post<BacktestResult>(`${this.base}/backtest`, req); }
  systemStatus() { return this.http.get<SystemStatus>(`${this.base}/system/status`); }

  // Tổng quan thị trường + khuyến nghị
  overview(period: OverviewPeriod) { return this.http.get<Overview>(`${this.base}/market/overview`, { params: { period } }); }
  recommendations() { return this.http.get<Recommendation[]>(`${this.base}/market/recommendations`); }

  // Danh mục thật (nhập tay)
  realSummary() { return this.http.get<RealSummary>(`${this.base}/real/summary`); }
  realTrades(symbol = "") { return this.http.get<RealTrade[]>(`${this.base}/real/trades`, { params: clean({ symbol }) }); }
  addRealTrade(t: RealTradeInput) { return this.http.post<{ id: number }>(`${this.base}/real/trades`, t); }
  updateRealTrade(id: number, t: RealTradeInput) { return this.http.put<void>(`${this.base}/real/trades/${id}`, t); }
  deleteRealTrade(id: number) { return this.http.delete<void>(`${this.base}/real/trades/${id}`); }
  importRealTrades(text: string) { return this.http.post<{ imported: number }>(`${this.base}/real/trades/import`, { text }); }
  realCash() { return this.http.get<RealCash[]>(`${this.base}/real/cash`); }
  addRealCash(date: string, amount: number, kind: CashKind, note: string | null) { return this.http.post<{ id: number }>(`${this.base}/real/cash`, { date, amount, kind, note }); }
  setRealTotal(totalAssets: number | null) { return this.http.put<void>(`${this.base}/real/total`, { totalAssets }); }
  setRealPlan(symbol: string, stopPrice: number | null, targetPrice: number | null, thesis: string | null) {
    return this.http.put<void>(`${this.base}/real/plans/${symbol}`, { stopPrice, targetPrice, thesis });
  }
  deleteRealCash(id: number) { return this.http.delete<void>(`${this.base}/real/cash/${id}`); }
}

export function errorMessage(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    if (err.status === 0) return 'Không kết nối được máy chủ.';
    const body = err.error;
    if (body?.message) return body.message;
    if (body?.errors) return Object.values(body.errors).flat().join(' ');
    if (body?.title) return body.title;
  }
  return 'Đã có lỗi xảy ra.';
}

/** Bỏ tham số rỗng trước khi gửi query string. */
function clean(q: object): Record<string, string | number> {
  return Object.fromEntries(Object.entries(q).filter(([, v]) => v !== undefined && v !== null && v !== '')) as Record<string, string | number>;
}
