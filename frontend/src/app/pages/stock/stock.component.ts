import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Subscription, switchMap, timer } from 'rxjs';
import { ApiService, errorMessage } from '../../core/api.service';
import { AccountService } from '../../core/account.service';
import { AlertKind, Candle, ChartData, ChartRange, ChartTrade, MarketSession, News, OrderType, PendingOrder, Portfolio, PriceAlert, Stock } from '../../core/models';
import { CandleChartComponent, PriceLineChartComponent } from '../../shared/charts';
import { MoneyPipe, PctPipe, PricePipe, VolumePipe, priceClass } from '../../shared/format';

@Component({
  selector: 'app-stock',
  standalone: true,
  imports: [FormsModule, RouterLink, DatePipe, DecimalPipe, CandleChartComponent, PriceLineChartComponent, PricePipe, PctPipe, MoneyPipe, VolumePipe],
  template: `
    <a routerLink="/market" class="muted">← Bảng giá</a>
    @if (stock(); as s) {
      <div class="row space wrap head">
        <div>
          <h1>{{ s.symbol }} <span class="muted name">{{ s.name }}</span></h1>
          <div class="muted">{{ s.exchange }} · {{ s.industry }}</div>
        </div>
        <div class="row big" [class]="cls(s)">
          <span class="price">{{ s.price | price }}</span>
          <span>{{ s.change / 1000 | number:'1.2-2' }} ({{ s.changePercent | pct }})</span>
        </div>
      </div>

      <div class="grid stats">
        <div class="stat"><div class="label">Tham chiếu</div><div class="value c-ref">{{ s.refPrice | price }}</div></div>
        <div class="stat"><div class="label">Trần</div><div class="value c-ceil">{{ s.ceiling | price }}</div></div>
        <div class="stat"><div class="label">Sàn</div><div class="value c-floor">{{ s.floor | price }}</div></div>
        <div class="stat"><div class="label">Cao / Thấp</div><div class="value">{{ s.high | price }} / {{ s.low | price }}</div></div>
        <div class="stat"><div class="label">Khối lượng</div><div class="value">{{ s.volume | vol }}</div></div>
      </div>

      <div class="layout">
        <div class="card chart-card">
          <div class="chart-head">
            <div class="ranges">
              @for (r of ranges; track r.id) {
                <button [class.active]="range() === r.id" (click)="setRange(r.id)">{{ r.label }}</button>
              }
            </div>
            @if (mode() === 'line') {
              <div class="modes">
                <button [class.active]="ma().includes(20)" (click)="toggleMa(20)" title="Trung bình 20 nến">MA20</button>
                <button [class.active]="ma().includes(50)" (click)="toggleMa(50)" title="Trung bình 50 nến">MA50</button>
                <button [class.active]="showTrades()" (click)="showTrades.set(!showTrades())" title="Điểm mua/bán của bạn và các AI">⇅ Lệnh</button>
              </div>
            }
            <div class="modes">
              <button [class.active]="mode() === 'line'" (click)="mode.set('line')" title="Biểu đồ đường">📈 Đường</button>
              <button [class.active]="mode() === 'candle'" (click)="mode.set('candle')" title="Biểu đồ nến ngày">🕯 Nến</button>
            </div>
          </div>
          @if (mode() === 'line') {
            @if (chart(); as c) {
              <div class="chart-sum">
                <span [class]="c.change >= 0 ? 'c-up' : 'c-down'">
                  {{ c.change >= 0 ? '+' : '' }}{{ c.change | money }} ({{ c.changePercent | pct }})</span>
                <span class="muted">{{ rangeLabel() }}</span>
                <span class="muted">Cao {{ c.high | price }} · Thấp {{ c.low | price }} · KL {{ c.volume | vol }}</span>
                @if (c.source === 'db') { <span class="muted">· dữ liệu ngày đã lưu</span> }
                @if (showTrades() && trades().length) { <span class="muted">· ▲ mua ▼ bán ({{ trades().length }} lệnh của bạn/AI)</span> }
              </div>
            }
            <div class="chart-wrap">
              <app-price-line-chart [data]="chart()" [ma]="ma()" [trades]="showTrades() ? trades() : []" />
              @if (chartLoading()) { <div class="chart-overlay">Đang tải…</div> }
              @else if (chart() && !chart()!.points.length) { <div class="chart-overlay">Chưa có dữ liệu cho khoảng này.</div> }
            </div>
          } @else {
            <app-candle-chart [candles]="candles()" />
          }
        </div>

        <div class="card order">
          <h2>Đặt lệnh</h2>
          <div class="acct">
            <button [class.on]="!account.demo()" (click)="account.set(false)" title="Danh mục chính: theo giờ sàn, T+2, so tài với AI">🏆 Thi đấu</button>
            <button class="demo" [class.on]="account.demo()" (click)="account.set(true)" title="Tài khoản tập chơi riêng: khớp mọi lúc, T+0, không tính thi đấu">🎮 Demo</button>
          </div>
          @if (account.demo()) {
            <div class="session open">🎮 Demo: khớp ngay mọi lúc theo giá gần nhất, mua xong bán được ngay</div>
          } @else {
            @if (session(); as ss) {
              <div class="session" [class.open]="ss.isTradingTime">
                {{ ss.isTradingTime ? '🟢' : '⚪' }} {{ ss.session }}
                @if (!ss.isTradingTime && ss.enforceSessionHours) { · lệnh chỉ khớp 9:00–11:30, 13:00–14:45 · muốn chơi ngay thì bấm 🎮 Demo }
              </div>
            }
          }
          <div class="sides">
            <button class="btn" [class.btn-buy]="side() === 'Buy'" (click)="side.set('Buy')">MUA</button>
            <button class="btn" [class.btn-sell]="side() === 'Sell'" (click)="side.set('Sell')">BÁN</button>
          </div>
          @if (!account.demo()) {
          <div class="types">
            @for (t of orderTypes; track t.id) {
              <button [class.active]="otype() === t.id" (click)="setType(t.id, s)" [title]="t.hint">{{ t.label }}</button>
            }
          </div>
          <div class="hint type-hint">{{ typeHint() }}</div>
          }
          @if (otype() === "LO" && !account.demo()) {
            <label class="field"><span>Giá đặt (bước {{ tick(limit()) }}đ, sàn {{ s.floor | money }} – trần {{ s.ceiling | money }})</span>
              <div class="price-row">
                <button class="btn btn-sm" (click)="stepPrice(-1)">−</button>
                <input class="input" type="number" [step]="tick(limit())" [ngModel]="limit()" (ngModelChange)="limit.set(+$event)" />
                <button class="btn btn-sm" (click)="stepPrice(1)">+</button>
              </div>
            </label>
          }
          <label class="field"><span>Khối lượng (bội số 100)</span>
            <input class="input" type="number" min="100" step="100" [ngModel]="qty()" (ngModelChange)="qty.set(+$event)" />
          </label>
          <div class="quick">
            @for (p of [25, 50, 100]; track p) { <button class="btn btn-sm" (click)="setPercent(p)">{{ p }}%</button> }
          </div>
          <div class="kv"><span class="muted">{{ otype() === 'LO' ? 'Giá đặt' : otype() === 'MP' ? 'Giá khớp (thị trường)' : 'Giá hiện tại' }}</span><span>{{ (otype() === 'LO' ? limit() : s.price) | money }}</span></div>
          <div class="kv"><span class="muted">Giá trị ước tính</span><span>{{ (otype() === 'LO' ? limit() : s.price) * qty() | money }}</span></div>
          <div class="kv"><span class="muted">Sức mua</span><span>{{ portfolio()?.buyingPower | money }}</span></div>
          @if ((portfolio()?.reservedCash ?? 0) > 0) {
            <div class="kv"><span class="muted">Đang giữ cho lệnh chờ</span><span>{{ portfolio()?.reservedCash | money }}</span></div>
          }
          @if ((portfolio()?.pendingCash ?? 0) > 0) {
            <div class="kv"><span class="muted">Tiền bán chờ về (T+2)</span><span>{{ portfolio()?.pendingCash | money }}</span></div>
          }
          <div class="kv"><span class="muted">Khả dụng để bán</span><span>{{ available() | vol }} cp</span></div>
          @if (pending() > 0) {
            <div class="kv"><span class="muted">Chờ về (T+2)</span><span>{{ pending() | vol }} cp</span></div>
          }
          @if (account.demo()) {
            <div class="hint">Demo T+0: mua xong bán được ngay, tiền bán dùng mua tiếp ngay.</div>
          } @else {
            <div class="hint">Mua hôm nay → cổ phiếu về {{ settleHint() }} mới bán được. Tiền bán cũng về T+{{ session()?.settlementDays ?? 2 }}.</div>
          }
          @if (msg(); as m) { <div class="alert" [class.ok]="m.ok" [class.error]="!m.ok">{{ m.text }}</div> }
          <button class="btn" style="width:100%" [class.btn-buy]="side() === 'Buy'" [class.btn-sell]="side() === 'Sell'"
                  [disabled]="busy() || qty() < 100" (click)="submit(s.symbol)">
            {{ side() === "Buy" ? "Mua" : "Bán" }} {{ otype() === "MP" || account.demo() ? "" : otype() + " " }}{{ qty() | vol }} {{ s.symbol }}
          </button>

          @if (!account.demo()) {
          <h3 class="sub">Lệnh chờ khớp {{ s.symbol }}</h3>
          @for (o of openOrders(); track o.id) {
            <div class="po">
              <span [class]="o.side === 'Buy' ? 'c-up' : 'c-down'">{{ o.side === 'Buy' ? 'MUA' : 'BÁN' }}</span>
              <span>{{ o.type }} {{ o.quantity | vol }}{{ o.limitPrice ? ' @ ' + (o.limitPrice | money) : '' }}</span>
              <span class="muted small2">phiên {{ o.tradeDate | date:'dd/MM' }}</span>
              <button class="btn btn-sm" (click)="cancel(o)" title="Huỷ lệnh">✕</button>
            </div>
          } @empty { <div class="muted small2">Không có lệnh chờ. Xem tất cả ở <a routerLink="/orders">Sổ lệnh</a>.</div> }
          }
        </div>
      </div>

      <div class="card" style="margin-top:16px">
        <h2>🔔 Cảnh báo giá {{ s.symbol }}</h2>
        <div class="alert-form">
          <select class="input" [ngModel]="akind()" (ngModelChange)="setAlertKind($event, s)">
            @for (k of alertKinds; track k.id) { <option [value]="k.id">{{ k.label }}</option> }
          </select>
          <input class="input" type="number" [ngModel]="avalue()" (ngModelChange)="avalue.set(+$event)" [title]="alertUnit()" />
          <span class="muted">{{ alertUnit() }}</span>
          <input class="input note" placeholder="Ghi chú (tuỳ chọn)" [ngModel]="anote()" (ngModelChange)="anote.set($event)" />
          <button class="btn btn-primary" (click)="addAlert(s.symbol)">Thêm cảnh báo</button>
        </div>
        @if (amsg(); as m) { <div class="alert" [class.ok]="m.ok" [class.error]="!m.ok" style="margin-top:8px">{{ m.text }}</div> }
        @for (a of alerts(); track a.id) {
          <div class="po">
            <span>{{ alertText(a) }}</span>
            @if (a.note) { <span class="muted small2">“{{ a.note }}”</span> }
            <span class="small2" [class.muted]="a.active">{{ a.active ? 'đang chờ' : '✅ đã báo ' + (a.triggeredAt | date:'HH:mm dd/MM') + ' @ ' + (a.triggeredPrice | money) }}</span>
            <button class="btn btn-sm" (click)="removeAlert(a)" title="Xoá">✕</button>
          </div>
        } @empty { <div class="muted small2">Chưa có cảnh báo. Khi giá chạm mức đặt, chuông 🔔 góc trên sẽ báo.</div> }
      </div>

      <div class="card" style="margin-top:16px">
        <h2>Tin tức liên quan</h2>
        @for (n of news(); track n.id) {
          <div class="news">
            <span class="badge" [class.up]="n.sentiment > 0.1" [class.down]="n.sentiment < -0.1">{{ n.symbol ?? 'Thị trường' }}</span>
            @if (n.url) {
              <a [href]="n.url" target="_blank" rel="noopener noreferrer" class="ntitle">{{ n.title }}</a>
            } @else { <span>{{ n.title }}</span> }
            <span class="muted small">{{ n.source }} · {{ n.publishedAt | date:'HH:mm dd/MM' }}</span>
          </div>
        } @empty { <div class="empty">Chưa có tin.</div> }
      </div>
    } @else {
      <div class="empty">Đang tải…</div>
    }
  `,
  styles: [`
    .head { margin: 12px 0 16px; }
    .name { font-size: 15px; font-weight: 400; }
    .big { font-size: 20px; font-weight: 600; }
    .big .price { font-size: 32px; }
    .stats { grid-template-columns: repeat(5, 1fr); margin-bottom: 16px; }
    .layout { display: grid; grid-template-columns: minmax(0, 1fr) 320px; gap: 16px; }
    @media (max-width: 1100px) { .layout, .stats { grid-template-columns: 1fr; } }
    .sides { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; margin-bottom: 12px; }
    .quick { display: flex; gap: 6px; margin-bottom: 12px; }
    .kv { display: flex; justify-content: space-between; padding: 6px 0; border-bottom: 1px dashed var(--border); font-variant-numeric: tabular-nums; }
    .order .alert { margin-top: 12px; }
    .acct { display: flex; border: 1px solid var(--border); border-radius: 8px; overflow: hidden; margin: -4px 0 10px; }
    .acct button { flex: 1; background: transparent; border: 0; color: var(--muted); padding: 6px; font-size: 13px; cursor: pointer; }
    .acct button.on { background: color-mix(in srgb, var(--accent) 25%, transparent); color: #fff; font-weight: 600; }
    .acct button.demo.on { background: color-mix(in srgb, #f59e0b 30%, transparent); }
    .session { font-size: 12px; color: var(--muted); margin: -4px 0 10px; }
    .session.open { color: #22c55e; }
    .hint { font-size: 12px; color: var(--muted); margin-top: 8px; }
    .order > .btn:last-child { margin-top: 12px; padding: 11px; }
    .news { display: flex; gap: 10px; align-items: center; padding: 8px 0; border-bottom: 1px solid var(--border); flex-wrap: wrap; }
    .small { font-size: 12px; margin-left: auto; }
    .ntitle { color: var(--text); }
    .ntitle:hover { color: var(--accent); }
    .chart-head { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; margin-bottom: 8px; }
    .ranges, .modes { display: flex; gap: 4px; background: var(--panel-2); border-radius: 8px; padding: 3px; }
    .ranges button, .modes button { background: none; border: none; color: var(--muted); padding: 5px 12px; border-radius: 6px; cursor: pointer; font-size: 13px; font-weight: 600; }
    .ranges button.active, .modes button.active { background: var(--panel); color: var(--text); box-shadow: 0 0 0 1px var(--border); }
    .chart-sum { display: flex; gap: 12px; align-items: baseline; flex-wrap: wrap; font-size: 13px; margin-bottom: 4px; }
    .chart-sum > span:first-child { font-size: 16px; font-weight: 600; }
    .chart-wrap { position: relative; }
    .types { display: grid; grid-template-columns: repeat(4, 1fr); gap: 3px; background: var(--panel-2); border-radius: 8px; padding: 3px; margin-bottom: 4px; }
    .types button { background: none; border: none; color: var(--muted); padding: 6px 4px; border-radius: 6px; cursor: pointer; font-size: 12px; font-weight: 600; }
    .types button.active { background: var(--panel); color: var(--text); box-shadow: 0 0 0 1px var(--border); }
    .type-hint { margin: 0 0 10px; }
    .price-row { display: grid; grid-template-columns: 36px 1fr 36px; gap: 6px; }
    .sub { font-size: 14px; margin: 18px 0 6px; }
    .po { display: flex; gap: 10px; align-items: center; padding: 6px 0; border-bottom: 1px dashed var(--border); font-size: 13px; font-variant-numeric: tabular-nums; }
    .po .btn { margin-left: auto; padding: 2px 8px; }
    .small2 { font-size: 12px; }
    .alert-form { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
    .alert-form select { width: 210px; }
    .alert-form input[type=number] { width: 130px; }
    .alert-form .note { flex: 1; min-width: 160px; }
    .chart-overlay { position: absolute; inset: 0; display: flex; align-items: center; justify-content: center; color: var(--muted); background: color-mix(in srgb, var(--panel) 60%, transparent); }
  `],
})
export class StockComponent {
  symbol = input.required<string>();
  private api = inject(ApiService);
  account = inject(AccountService);
  private destroy = inject(DestroyRef);

  stock = signal<Stock | null>(null);
  candles = signal<Candle[]>([]);
  news = signal<News[]>([]);
  portfolio = signal<Portfolio | null>(null);
  side = signal<'Buy' | 'Sell'>('Buy');
  qty = signal(100);
  busy = signal(false);
  msg = signal<{ ok: boolean; text: string } | null>(null);

  session = signal<MarketSession | null>(null);

  // Biểu đồ đường theo khoảng
  readonly ranges: { id: ChartRange; label: string; text: string }[] = [
    { id: '1D', label: '1 ngày', text: 'so với giá tham chiếu' },
    { id: '5D', label: '5 ngày', text: '5 phiên gần nhất' },
    { id: '1M', label: '1 tháng', text: '1 tháng qua' },
    { id: '1Y', label: '1 năm', text: '1 năm qua' },
    { id: '5Y', label: '5 năm', text: '5 năm qua' },
  ];
  mode = signal<'line' | 'candle'>('line');
  range = signal<ChartRange>('1D');
  chart = signal<ChartData | null>(null);
  chartLoading = signal(false);
  rangeLabel = computed(() => this.ranges.find(r => r.id === this.range())?.text ?? '');
  private chartSub?: Subscription;

  private holding = computed(() => this.portfolio()?.holdings.find(h => h.symbol === this.symbol().toUpperCase()));
  available = computed(() => this.holding()?.available ?? 0);
  pending = computed(() => this.holding()?.pending ?? 0);
  settleHint = computed(() => {
    const s = this.session();
    return s ? `${s.settlementTime} ngày T+${s.settlementDays}` : '13:00 ngày T+2';
  });
  private poll?: Subscription;
  private ordersPoll?: Subscription;

  // Loại lệnh: MP = thị trường (khớp ngay), LO/ATO/ATC = lệnh chờ
  readonly orderTypes: { id: OrderType | 'MP'; label: string; hint: string }[] = [
    { id: 'MP', label: 'Thị trường', hint: 'Khớp ngay theo giá hiện tại (trong giờ giao dịch)' },
    { id: 'LO', label: 'LO', hint: 'Lệnh giới hạn: chỉ khớp khi giá thị trường chạm giá đặt' },
    { id: 'ATO', label: 'ATO', hint: 'Khớp ở giá mở cửa (9:15)' },
    { id: 'ATC', label: 'ATC', hint: 'Khớp ở giá đóng cửa (14:45)' },
  ];
  otype = signal<OrderType | 'MP'>('MP');
  limit = signal(0);
  typeHint = computed(() => ({
    MP: 'Khớp ngay theo giá hiện tại. Chỉ được đặt trong giờ giao dịch.',
    LO: 'Mua khớp khi giá ≤ giá đặt, bán khi giá ≥ giá đặt. Hết phiên chưa khớp thì tự huỷ. Đặt ngoài giờ sẽ chờ phiên tới.',
    ATO: 'Khớp ở giá mở cửa lúc 9:15. Lệnh mua giữ tiền theo giá trần cho tới khi khớp.',
    ATC: 'Khớp ở giá đóng cửa lúc 14:45. Lệnh mua giữ tiền theo giá trần cho tới khi khớp.',
  } as Record<string, string>)[this.otype()]);
  openOrders = signal<PendingOrder[]>([]);
  trades = signal<ChartTrade[]>([]);
  ma = signal<number[]>([]);
  showTrades = signal(true);

  // Cảnh báo giá
  readonly alertKinds: { id: AlertKind; label: string }[] = [
    { id: 'above', label: 'Giá vượt lên trên' },
    { id: 'below', label: 'Giá giảm xuống dưới' },
    { id: 'changeUp', label: 'Tăng trong ngày ≥ (%)' },
    { id: 'changeDown', label: 'Giảm trong ngày ≥ (%)' },
    { id: 'volume', label: 'Khối lượng ≥ (lần TB 20 phiên)' },
  ];
  alerts = signal<PriceAlert[]>([]);
  akind = signal<AlertKind>('above');
  avalue = signal(0);
  anote = signal('');
  amsg = signal<{ ok: boolean; text: string } | null>(null);
  alertUnit = computed(() => ({ above: 'đồng', below: 'đồng', changeUp: '%', changeDown: '%', volume: 'lần' } as Record<string, string>)[this.akind()]);

  tick(p: number) { return p < 10000 ? 10 : p < 50000 ? 50 : 100; }
  private roundTick(p: number) { const t = this.tick(p); return Math.round(p / t) * t; }

  setType(t: OrderType | 'MP', s: Stock) {
    this.otype.set(t);
    if (t === 'LO' && !this.limit()) this.limit.set(this.roundTick(s.price));
  }
  stepPrice(dir: number) { const p = this.limit(); this.limit.set(this.roundTick(p + dir * this.tick(p + (dir < 0 ? -1 : 0)))); }
  toggleMa(n: number) { this.ma.update(l => l.includes(n) ? l.filter(x => x !== n) : [...l, n]); }

  cancel(o: PendingOrder) {
    this.api.cancelPending(o.id).subscribe({
      next: () => { this.msg.set({ ok: true, text: 'Đã huỷ lệnh #' + o.id + '.' }); this.refreshOrders(o.symbol); },
      error: e => this.msg.set({ ok: false, text: errorMessage(e) }),
    });
  }

  private refreshOrders(symbol: string) {
    this.api.pendingOrders('open', symbol).subscribe(l => this.openOrders.set(l));
    this.api.portfolio().subscribe(p => this.portfolio.set(p));
    this.api.myTrades(symbol).subscribe(t => this.trades.set(t));
  }

  setAlertKind(k: AlertKind, s: Stock) {
    this.akind.set(k);
    this.avalue.set(k === 'above' ? this.roundTick(s.price * 1.05) : k === 'below' ? this.roundTick(s.price * 0.95) : k === 'volume' ? 2 : 3);
  }

  alertText(a: PriceAlert) {
    const v = a.value.toLocaleString('vi-VN');
    return ({ above: 'Giá ≥ ' + v, below: 'Giá ≤ ' + v, changeUp: 'Tăng ≥ ' + v + '% trong ngày', changeDown: 'Giảm ≥ ' + v + '% trong ngày', volume: 'KL ≥ ' + v + ' lần TB 20 phiên' } as Record<string, string>)[a.kind];
  }

  addAlert(symbol: string) {
    this.amsg.set(null);
    this.api.addAlert(symbol, this.akind(), this.avalue(), this.anote()).subscribe({
      next: a => { this.amsg.set({ ok: true, text: 'Đã thêm: ' + this.alertText(a) }); this.anote.set(''); this.api.alerts(symbol).subscribe(l => this.alerts.set(l)); },
      error: e => this.amsg.set({ ok: false, text: errorMessage(e) }),
    });
  }

  removeAlert(a: PriceAlert) {
    this.api.deleteAlert(a.id).subscribe(() => this.alerts.update(l => l.filter(x => x.id !== a.id)));
  }

  constructor() {
    // Chỉ chạy lại khi đổi mã (không theo dõi các signal đọc bên trong load/loadChart)
    effect(() => { const s = this.symbol().toUpperCase(); untracked(() => this.load(s)); });
    // Đổi Thi đấu ↔ Demo: tải lại sức mua, cổ phiếu đang giữ và lệnh chờ
    let first = true;
    effect(() => {
      this.account.demo();
      if (first) { first = false; return; }
      untracked(() => { this.msg.set(null); this.openOrders.set([]); this.refreshOrders(this.symbol().toUpperCase()); });
    });
    this.destroy.onDestroy(() => { this.poll?.unsubscribe(); this.ordersPoll?.unsubscribe(); this.chartSub?.unsubscribe(); });
  }

  setRange(r: ChartRange) {
    if (r === this.range() && this.chart()) return;
    this.range.set(r);
    this.loadChart(this.symbol().toUpperCase());
  }

  /** Tải biểu đồ; 1D/5D tự làm mới mỗi 30 giây trong giờ giao dịch. */
  private loadChart(symbol: string) {
    this.chartSub?.unsubscribe();
    const range = this.range();
    this.chartLoading.set(true);
    if (this.chart()?.range !== range || this.chart()?.symbol !== symbol) this.chart.set(null);
    const every = range === '1D' || range === '5D' ? 30_000 : 600_000;
    this.chartSub = timer(0, every).pipe(switchMap(() => this.api.chart(symbol, range)))
      .subscribe({
        next: c => { this.chart.set(c); this.chartLoading.set(false); },
        error: () => this.chartLoading.set(false),
      });
  }

  cls(s: Stock) { return priceClass(s.price, s.refPrice, s.ceiling, s.floor); }

  /** Giá dùng để tính tiền: LO theo giá đặt, ATO/ATC theo giá trần (tiền được giữ theo trần), thị trường theo giá hiện tại. */
  private orderPrice(s: Stock) {
    const t = this.account.demo() ? 'MP' : this.otype();
    return t === 'LO' ? (this.limit() || s.price) : t === 'MP' ? s.price : s.ceiling;
  }

  setPercent(p: number) {
    const s = this.stock();
    if (!s) return;
    const lots = this.side() === 'Buy'
      ? Math.floor(((this.portfolio()?.buyingPower ?? 0) * p / 100) / (this.orderPrice(s) * 1.0015) / 100)
      : Math.floor(this.available() * p / 100 / 100);
    this.qty.set(Math.max(lots, 1) * 100);
  }

  submit(symbol: string) {
    this.busy.set(true);
    this.msg.set(null);
    const t = this.account.demo() ? 'MP' : this.otype();
    if (t !== 'MP') {
      this.api.placePending(symbol, this.side(), t, this.qty(), t === 'LO' ? this.limit() : null).subscribe({
        next: o => {
          this.msg.set({ ok: true, text: `Đã đặt lệnh ${o.type} ${o.side === 'Buy' ? 'MUA' : 'BÁN'} ${o.quantity.toLocaleString('vi-VN')} ${o.symbol}` +
            (o.limitPrice ? ` giá ${o.limitPrice.toLocaleString('vi-VN')}` : '') + ` — chờ khớp phiên ${o.tradeDate.split('-').reverse().join('/')}` +
            (o.reserved ? `, giữ ${o.reserved.toLocaleString('vi-VN')}đ` : '') + '. Khớp sẽ báo ở chuông 🔔.' });
          this.busy.set(false);
          this.refreshOrders(symbol);
        },
        error: e => { this.msg.set({ ok: false, text: errorMessage(e) }); this.busy.set(false); },
      });
      return;
    }
    this.api.placeOrder(symbol, this.side(), this.qty()).subscribe({
      next: t => {
        this.msg.set({ ok: true, text: `Đã khớp ${t.side === 'Buy' ? 'MUA' : 'BÁN'} ${t.quantity.toLocaleString('vi-VN')} ${t.symbol} giá ${t.price.toLocaleString('vi-VN')}` });
        this.busy.set(false);
        this.refreshOrders(symbol);
      },
      error: e => { this.msg.set({ ok: false, text: errorMessage(e) }); this.busy.set(false); },
    });
  }

  private load(symbol: string) {
    this.poll?.unsubscribe();
    this.stock.set(null);
    this.api.candles(symbol).subscribe(c => this.candles.set(c));
    this.loadChart(symbol);
    this.api.news(symbol, 15).subscribe(n => this.news.set(n));
    this.api.portfolio().subscribe(p => this.portfolio.set(p));
    this.api.session().subscribe(s => this.session.set(s));
    this.limit.set(0);
    this.api.alerts(symbol).subscribe(l => this.alerts.set(l));
    this.api.myTrades(symbol).subscribe(t => this.trades.set(t));
    // Lệnh chờ của mã: làm mới mỗi 10 giây để thấy khi khớp
    this.ordersPoll?.unsubscribe();
    this.ordersPoll = timer(0, 10000).pipe(switchMap(() => this.api.pendingOrders('open', symbol)), takeUntilDestroyed(this.destroy))
      .subscribe(l => {
        if (l.length < this.openOrders().length) { this.api.portfolio().subscribe(p => this.portfolio.set(p)); this.api.myTrades(symbol).subscribe(t => this.trades.set(t)); }
        this.openOrders.set(l);
        if (this.alerts().some(x => x.active)) this.api.alerts(symbol).subscribe(x => this.alerts.set(x));
      });
    this.poll = timer(0, 3000).pipe(switchMap(() => this.api.stock(symbol)), takeUntilDestroyed(this.destroy))
      .subscribe(s => {
        this.stock.set(s);
        if (!this.avalue()) this.avalue.set(this.roundTick(s.price * 1.05));
        // Cập nhật nến phiên hiện tại theo giá realtime
        const list = this.candles();
        if (list.length) {
          const last = list[list.length - 1];
          this.candles.set([...list.slice(0, -1), { ...last, high: s.high, low: s.low, close: s.price, volume: s.volume }]);
        }
      });
  }
}
