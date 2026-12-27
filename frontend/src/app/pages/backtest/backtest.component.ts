import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../../core/api.service';
import { AiBot, AiPlayConfig, BacktestResult, EquitySeries } from '../../core/models';
import { EquityChartComponent } from '../../shared/charts';
import { MoneyPipe, PctPipe, VolumePipe, signClass } from '../../shared/format';

/** Chạy thử chiến lược "Quy tắc" trên dữ liệu lịch sử với cấu hình tuỳ chỉnh, so với rổ chia đều. */
@Component({
  selector: 'app-backtest',
  standalone: true,
  imports: [FormsModule, RouterLink, DatePipe, EquityChartComponent, MoneyPipe, PctPipe, VolumePipe],
  template: `
    <h1>🧪 Backtest chiến lược</h1>
    <p class="muted intro">
      Chạy thử bộ quy tắc của bot <strong>Quy tắc</strong> (MA20/MA50, RSI, MACD, động lượng) trên dữ liệu giá ngày đã lưu,
      với đúng luật HOSE: T+2, lô 100, phí 0,15%, thuế bán 0,1%, giới hạn thanh khoản. Dùng để thử cấu hình rủi ro
      (số mã, tỷ trọng, cắt lỗ/chốt lời) trước khi áp cho AI. Gemini/ChatGPT không backtest được vì tốn phí và không có tin tức quá khứ.
    </p>

    <div class="card form">
      <div class="fields">
        <label class="field"><span>Số phiên</span>
          <select class="input" [(ngModel)]="days">
            <option [ngValue]="60">60 phiên (~3 tháng)</option>
            <option [ngValue]="120">120 phiên (~6 tháng)</option>
            <option [ngValue]="250">250 phiên (~1 năm)</option>
            <option [ngValue]="1000">Tối đa dữ liệu có</option>
          </select></label>
        <label class="field"><span>Vốn ban đầu (đ)</span><input class="input" type="number" step="10000000" [(ngModel)]="cash" /></label>
        <label class="field"><span>Cân lại danh mục mỗi</span>
          <select class="input" [(ngModel)]="every">
            <option [ngValue]="1">1 phiên (mỗi ngày)</option>
            <option [ngValue]="3">3 phiên</option>
            <option [ngValue]="5">5 phiên (mỗi tuần)</option>
            <option [ngValue]="10">10 phiên</option>
            <option [ngValue]="20">20 phiên (mỗi tháng)</option>
          </select></label>
        <label class="field"><span>Lấy cấu hình từ</span>
          <select class="input" [ngModel]="''" (ngModelChange)="loadFrom($event)">
            <option value="">— mặc định —</option>
            @for (b of bots(); track b.id) { <option [value]="b.id">{{ b.name }}</option> }
          </select></label>
      </div>
      <div class="fields">
        <label class="field"><span>Số mã tối đa</span><input class="input" type="number" min="1" max="15" [(ngModel)]="cfg.maxPositions" /></label>
        <label class="field"><span>Tỷ trọng tối đa / mã (%)</span><input class="input" type="number" min="5" max="100" [(ngModel)]="cfg.maxWeightPercent" /></label>
        <label class="field"><span>Tiền mặt tối thiểu (%)</span><input class="input" type="number" min="0" max="90" [(ngModel)]="cfg.minCashPercent" /></label>
        <label class="field"><span>Cắt lỗ (% , trống = tắt)</span><input class="input" type="number" [(ngModel)]="cfg.stopLossPercent" /></label>
        <label class="field"><span>Chốt lời (% , trống = tắt)</span><input class="input" type="number" [(ngModel)]="cfg.takeProfitPercent" /></label>
        <label class="field"><span>Thanh khoản tối đa (% KL TB20)</span><input class="input" type="number" min="0.5" max="100" [(ngModel)]="cfg.maxVolumePercent" /></label>
      </div>
      <div class="row">
        <button class="btn btn-primary" [disabled]="busy()" (click)="run()">{{ busy() ? 'Đang chạy…' : '▶ Chạy backtest' }}</button>
        @if (err()) { <span class="c-down">{{ err() }}</span> }
      </div>
    </div>

    @if (r(); as r) {
      <div class="grid kpis">
        <div class="stat"><div class="label">Lợi nhuận chiến lược</div><div class="value" [class]="cls(r.returnPercent)">{{ r.returnPercent | pct }}</div>
          <div class="muted small">{{ r.initialCash | money }} → {{ r.finalEquity | money }}</div></div>
        <div class="stat"><div class="label">Rổ chia đều (mua giữ)</div><div class="value" [class]="cls(r.benchmarkReturnPercent)">{{ r.benchmarkReturnPercent | pct }}</div>
          <div class="small" [class]="cls(r.returnPercent - r.benchmarkReturnPercent)">{{ r.returnPercent >= r.benchmarkReturnPercent ? 'Thắng rổ' : 'Thua rổ' }} {{ (r.returnPercent - r.benchmarkReturnPercent) | pct }}</div></div>
        <div class="stat"><div class="label">Sụt giảm tối đa</div><div class="value c-down">{{ -r.maxDrawdownPercent | pct }}</div>
          <div class="muted small">Sharpe {{ r.sharpe != null ? r.sharpe.toLocaleString('vi-VN') : '—' }}</div></div>
        <div class="stat"><div class="label">Số lệnh</div><div class="value">{{ r.trades }}</div>
          <div class="muted small">phí + thuế {{ r.totalFees | money }}</div></div>
        <div class="stat"><div class="label">Tỷ lệ thắng</div><div class="value">{{ r.winRatePercent | pct:false }}</div>
          <div class="muted small">{{ r.closedTrades }} lần bán · tốt nhất {{ r.bestTradePercent | pct }} · tệ nhất {{ r.worstTradePercent | pct }}</div></div>
        <div class="stat"><div class="label">Cắt lỗ / chốt lời</div><div class="value">{{ r.stopLossHits }} / {{ r.takeProfitHits }}</div>
          <div class="muted small">{{ r.from | date:'dd/MM/yyyy' }} → {{ r.to | date:'dd/MM/yyyy' }} ({{ r.tradingDays }} phiên)</div></div>
      </div>

      <div class="card">
        <h2>Lợi nhuận theo thời gian (%)</h2>
        <div class="muted small">{{ r.strategy }}</div>
        <app-equity-chart [series]="series()" [initial]="r.initialCash" />
        <ul class="notes muted">@for (n of r.notes; track n) { <li>{{ n }}</li> }</ul>
      </div>

      <div class="grid-2 two">
        <div class="card">
          <h2>Nhật ký lệnh ({{ r.tradeLog.length }})</h2>
          <div class="scroll tall">
            <table class="tbl">
              <thead><tr><th>Ngày</th><th>Mã</th><th>Lệnh</th><th class="num">KL</th><th class="num">Giá</th><th class="num">Lãi/lỗ</th><th>Lý do</th></tr></thead>
              <tbody>
                @for (t of r.tradeLog.slice(0, logLimit()); track $index) {
                  <tr>
                    <td>{{ t.date | date:'dd/MM/yy' }}</td>
                    <td><a [routerLink]="['/stock', t.symbol]">{{ t.symbol }}</a></td>
                    <td [class]="t.side === 'Buy' ? 'c-up' : 'c-down'">{{ t.side === 'Buy' ? 'MUA' : 'BÁN' }}</td>
                    <td class="num">{{ t.quantity | vol }}</td>
                    <td class="num">{{ t.price | money }}</td>
                    <td class="num" [class]="t.realizedPnl != null ? cls(t.realizedPnl) : ''">{{ t.realizedPnlPercent != null ? (t.realizedPnlPercent | pct) : '' }}</td>
                    <td class="muted reason" [title]="t.reason">{{ t.reason }}</td>
                  </tr>
                }
              </tbody>
            </table>
            @if (r.tradeLog.length > logLimit()) { <button class="btn btn-sm more" (click)="logLimit.set(logLimit() + 200)">Xem thêm</button> }
          </div>
        </div>
        <div class="card">
          <h2>Danh mục cuối kỳ</h2>
          @for (h of r.finalHoldings; track h.symbol) {
            <div class="kv"><span><strong>{{ h.symbol }}</strong> {{ h.quantity | vol }} cp · vốn {{ h.avgPrice | money }}</span>
              <span [class]="cls(h.pnlPercent)">{{ h.price | money }} ({{ h.pnlPercent | pct }})</span></div>
          } @empty { <div class="empty">Cuối kỳ cầm toàn tiền mặt.</div> }
          <h3 class="sub">Lãi/lỗ theo mã</h3>
          @for (s of bySymbol(); track s.symbol) {
            <div class="kv"><span>{{ s.symbol }} <span class="muted">({{ s.sells }} lần bán)</span></span><span [class]="cls(s.pnl)">{{ s.pnl | money }}</span></div>
          }
        </div>
      </div>
    }
  `,
  styles: [`
    .intro { max-width: 900px; }
    .form { margin-bottom: 16px; }
    .fields { display: grid; grid-template-columns: repeat(auto-fill, minmax(170px, 1fr)); gap: 12px; margin-bottom: 12px; }
    .kpis { grid-template-columns: repeat(auto-fill, minmax(200px, 1fr)); margin-bottom: 16px; }
    .small { font-size: 12px; }
    .card { margin-bottom: 16px; }
    .two { gap: 16px; }
    .tall { max-height: 520px; overflow: auto; }
    .reason { max-width: 320px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-size: 12px; }
    .kv { display: flex; justify-content: space-between; padding: 6px 0; border-bottom: 1px dashed var(--border); font-size: 13px; }
    .sub { font-size: 14px; margin: 16px 0 6px; }
    .notes { font-size: 12px; margin: 8px 0 0; }
    .more { margin-top: 8px; }
  `],
})
export class BacktestComponent {
  private api = inject(ApiService);
  bots = signal<AiBot[]>([]);
  r = signal<BacktestResult | null>(null);
  busy = signal(false);
  err = signal('');
  logLimit = signal(200);

  days = 250;
  cash = 100_000_000;
  every = 5;
  cfg: AiPlayConfig = {
    riskLevel: 'balanced', maxWeightPercent: 25, maxPositions: 5, minCashPercent: 5, stopLossPercent: 7, takeProfitPercent: 20,
    universe: 'all', symbols: [], style: 'swing', instructions: '', schedule: [],
    maxDailyLossPercent: 5, maxDrawdownPercent: 20, maxTradesPerDay: 20, maxErrorsInRow: 5, maxVolumePercent: 5,
  };

  series = computed<EquitySeries[]>(() => {
    const r = this.r();
    if (!r) return [];
    return [
      { name: 'Chiến lược', color: '#3b82f6', points: r.curve.map(p => ({ time: p.date, equity: p.equity })) },
      { name: 'Rổ chia đều', color: '#8b949e', points: r.curve.map(p => ({ time: p.date, equity: p.benchmark })) },
    ];
  });

  bySymbol = computed(() => {
    const m = new Map<string, { symbol: string; pnl: number; sells: number }>();
    for (const t of this.r()?.tradeLog ?? []) {
      if (t.realizedPnl == null) continue;
      const e = m.get(t.symbol) ?? { symbol: t.symbol, pnl: 0, sells: 0 };
      e.pnl += t.realizedPnl; e.sells++;
      m.set(t.symbol, e);
    }
    return [...m.values()].sort((a, b) => b.pnl - a.pnl);
  });

  cls = signClass;

  constructor() {
    this.api.aiBots().subscribe(b => this.bots.set(b));
  }

  loadFrom(bot: string) {
    if (!bot) return;
    this.api.aiPortfolio(bot).subscribe(p => { if (p.config) this.cfg = { ...this.cfg, ...p.config }; });
  }

  run() {
    this.busy.set(true);
    this.err.set('');
    const cfg = { ...this.cfg, stopLossPercent: this.cfg.stopLossPercent || null, takeProfitPercent: this.cfg.takeProfitPercent || null };
    this.api.backtest({ days: this.days, initialCash: this.cash, rebalanceEvery: this.every, config: cfg }).subscribe({
      next: r => { this.r.set(r); this.logLimit.set(200); this.busy.set(false); },
      error: e => { this.err.set(errorMessage(e)); this.busy.set(false); },
    });
  }
}
