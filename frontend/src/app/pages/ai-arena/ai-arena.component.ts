import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { switchMap, timer } from 'rxjs';
import { ApiService, errorMessage } from '../../core/api.service';
import { AiBot, AiJournal, AiRun, Compare, EquitySeries, MarketSession, Performance, Portfolio, Trade } from '../../core/models';
import { AiConfigComponent } from './ai-config.component';
import { EquityChartComponent } from '../../shared/charts';
import { MoneyPipe, PctPipe, signClass } from '../../shared/format';
import { HoldingsTableComponent, TradesTableComponent } from '../portfolio/portfolio.component';

interface Metric { label: string; fmt: (p: Performance) => string; get: (p: Performance) => number; higherBetter: boolean | null; }

@Component({
  selector: 'app-ai-arena',
  standalone: true,
  imports: [FormsModule, DatePipe, DecimalPipe, MoneyPipe, PctPipe, EquityChartComponent, HoldingsTableComponent, TradesTableComponent, AiConfigComponent],
  template: `
    <div class="row space wrap" style="margin-bottom:16px">
      <div>
        <h1>🤖 AI Arena — Bạn vs các AI</h1>
        <div class="muted">Mỗi AI đọc & tổng hợp tin tức, tự đặt danh mục mục tiêu và giao dịch bằng tiền ảo. So sánh với chính bạn.</div>
      </div>
      <div class="row wrap">
        @for (b of bots(); track b.id) {
          <span class="badge" [style.border-color]="b.color" [class.off]="!b.active" [title]="b.disabledReason ?? (b.provider + ' · ' + b.model)">
            <span class="dot" [style.background]="b.color"></span>{{ b.name }} {{ b.active ? '●' : '○' }}
          </span>
        }
      </div>
    </div>

    @if (cmp(); as c) {
      <div class="card">
        <div class="podium">
          @for (p of c.participants; track p.id; let i = $index) {
            <div class="slot" [class.lead]="p.id === c.leaderId" [style.border-color]="p.color">
              <div class="who"><span class="rank">#{{ i + 1 }}</span> {{ icon(p.id) }} {{ p.name }}</div>
              <div class="ret" [class]="cls(p.returnPercent)">{{ p.returnPercent | pct }}</div>
              <div class="muted small">{{ p.equity | money }} đ · {{ p.tradeCount }} lệnh</div>
            </div>
          }
        </div>
        <div class="text">{{ c.verdict }}</div>
      </div>

      <div class="grid grid-2" style="margin:16px 0">
        <div class="card">
          <h2>Đường lợi nhuận (%)</h2>
          <app-equity-chart [series]="series()" />
          <div class="legend">
            @for (p of c.participants; track p.id) { <span class="dot" [style.background]="p.color"></span>{{ p.name }} }
          </div>
        </div>
        <div class="card scroll">
          <h2>Chỉ số so sánh</h2>
          <table class="tbl">
            <thead><tr><th>Chỉ số</th>
              @for (p of c.participants; track p.id) { <th class="num">{{ icon(p.id) }} {{ p.name }}</th> }
            </tr></thead>
            <tbody>
              @for (m of metrics; track m.label) {
                <tr>
                  <td>{{ m.label }}</td>
                  @for (p of c.participants; track p.id) {
                    <td class="num" [class.best]="isBest(m, p, c.participants)">{{ m.fmt(p) }}</td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    <div class="tabs">
      @for (b of bots(); track b.id) {
        <button class="tab" [class.active]="b.id === sel()" [style.border-bottom-color]="b.id === sel() ? b.color : 'transparent'" (click)="select(b.id)">
          <span class="dot" [style.background]="b.color"></span>{{ b.name }}
          @if (!b.active) { <span class="muted small">(chưa bật)</span> }
        </button>
      }
    </div>

    @if (bot(); as b) {
      @if (!b.active) {
        <div class="alert error" style="margin-bottom:16px">
          <strong>{{ b.name }} chưa hoạt động:</strong> {{ b.disabledReason }}<br />
          <span class="small">Thêm key ở máy chủ (không lưu trong code):
            <code>dotnet user-secrets set "Ai:Keys:{{ b.id }}" "&lt;key&gt;" --project backend/StockAI.Api</code> rồi khởi động lại backend.</span>
        </div>
      }

      <div class="grid grid-2">
        <div class="card">
          <h2>Điều khiển {{ b.name }}</h2>
          <div class="muted small" style="margin-bottom:8px">{{ b.provider }} · {{ b.model || '—' }}
            @if (session(); as ss) { · {{ ss.isTradingTime ? '🟢' : '⚪' }} {{ ss.session }} }</div>
          @if (aiP(); as p) {
            <div class="stats">
              <div><div class="muted small">Tài sản</div><strong>{{ p.equity | money }}</strong></div>
              <div><div class="muted small">Sức mua</div><strong>{{ p.buyingPower | money }}</strong></div>
              <div><div class="muted small">Tiền bán chờ về</div><strong>{{ p.pendingCash | money }}</strong></div>
              <div><div class="muted small">Lượt gần nhất</div><strong>{{ p.lastAiRunAt ? (p.lastAiRunAt | date:'HH:mm dd/MM') : '—' }}</strong></div>
            </div>
            @if (p.config; as c) {
              <div class="muted small">{{ p.autoTrade ? '⏱ Tự chạy lúc ' + (c.schedule.join(', ') || '— (chưa đặt lịch)') : '⏸ Tự động đang tắt' }}</div>
            }
          }
          @if (error()) { <div class="alert error" style="margin-top:12px">{{ error() }}</div> }
          <button class="btn btn-ai run" [disabled]="running() || !b.active" (click)="run()">
            {{ running() ? '🧠 ' + b.name + ' đang đọc tin & phân tích…' : '▶ Cho ' + b.name + ' chơi ngay 1 lượt' }}
          </button>
          @if (session() && !session()!.isTradingTime) {
            <div class="muted small" style="margin-top:6px">Ngoài giờ giao dịch: AI chỉ phân tích, không đặt lệnh.</div>
          }
        </div>

        <div class="card">
          <h2>📰 {{ b.name }} tổng hợp tin tức</h2>
          @if (latestAi(); as r) {
            <div class="muted small">
              @if (r.phase) { <span class="badge phase">{{ phaseName(r.phase) }}</span> }
              {{ r.createdAt | date:'HH:mm:ss dd/MM' }} · {{ r.engine }} · {{ r.model }}</div>
            @if (r.error) { <div class="alert" [class.error]="!isNote(r.error)" [class.info]="isNote(r.error)">{{ r.error }}</div> }
            <p>{{ r.newsDigest }}</p>
            <p class="view"><strong>Nhận định:</strong> {{ r.marketView }}</p>
            @if (todayPlan(); as tp) { <p class="view"><strong>📋 Kế hoạch hôm nay:</strong> {{ tp.text }}</p> }
            @if (r.targets.length) {
              <table class="tbl">
                <thead><tr><th>Mã</th><th class="num">Tỉ trọng</th><th class="num">Cắt lỗ</th><th class="num">Mục tiêu</th><th>Lý do / luận điểm</th></tr></thead>
                <tbody>
                  @for (t of r.targets; track t.symbol) {
                    <tr>
                      <td><strong>{{ t.symbol }}</strong><div class="muted small">tin cậy {{ t.confidence * 100 | number:'1.0-0' }}%</div></td>
                      <td class="num">{{ t.weight * 100 | number:'1.0-1' }}%</td>
                      <td class="num c-down">{{ t.stopLoss ? (t.stopLoss | money) : '—' }}</td>
                      <td class="num c-up">{{ t.takeProfit ? (t.takeProfit | money) : '—' }}</td>
                      <td class="small wrap">
                        <div>{{ t.reason }}</div>
                        @if (t.thesis) { <div class="muted">💡 {{ t.thesis }}{{ t.horizonDays ? ' (' + t.horizonDays + ' phiên)' : '' }}</div> }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            } @else if (!r.error) { <div class="muted small">Danh mục mục tiêu: giữ 100% tiền mặt.</div> }
          } @else { <div class="empty">{{ b.name }} chưa chạy lượt nào.</div> }
        </div>
      </div>

      @if (aiP(); as p) {
        <details class="card cfg-card" style="margin-top:16px" [open]="cfgOpen()" (toggle)="cfgOpen.set($any($event.target).open)">
          <summary><h2 style="display:inline">⚙️ Cấu hình cách {{ b.name }} chơi</h2>
            <span class="muted small"> — lịch chạy, rủi ro, cắt lỗ/chốt lời, phạm vi mã, phong cách, chỉ dẫn</span></summary>
          <app-ai-config [bot]="b" [portfolio]="p" (saved)="aiP.set($event)" />
        </details>
      }

      <div class="card" style="margin-top:16px">
        <h2>📓 Nhật ký & bài học của {{ b.name }}</h2>
        @for (j of journal(); track j.id) {
          <div class="journal" [class]="j.kind">
            <span class="badge">{{ j.kind === 'plan' ? '📋 Kế hoạch' : j.kind === 'review' ? '📊 Tổng kết' : '🎓 Bài học' }}</span>
            @if (j.symbol) { <strong>{{ j.symbol }}</strong> }
            <span class="muted small">{{ j.createdAt | date:'HH:mm dd/MM' }}</span>
            <div class="jtext">{{ j.text }}</div>
          </div>
        } @empty { <div class="empty">Chưa có nhật ký. AI viết kế hoạch ở lượt trước phiên, tổng kết sau phiên và bài học khi đóng vị thế.</div> }
      </div>

      <div class="card" style="margin-top:16px">
        <h2>Quyết định của {{ b.name }} qua các lượt</h2>
        @for (r of runs(); track r.id) {
          <div class="run-item">
            <div class="row space">
              <strong>{{ r.engine === 'rules' ? '🛡 Cắt lỗ / chốt lời tự động' : 'Lượt #' + r.id }}
                @if (r.phase) { <span class="badge phase">{{ phaseName(r.phase) }}</span> }</strong>
              <span class="muted small">{{ r.createdAt | date:'HH:mm:ss dd/MM' }} · {{ r.model }}</span>
            </div>
            @if (r.marketView && r.engine !== 'rules') { <div class="muted small view-line">{{ r.marketView }}</div> }
            @if (r.error && !isNote(r.error)) { <div class="c-down small">⚠ {{ r.error }}</div> }
            @for (d of r.decisions; track $index) {
              <div class="decision">
                <span class="badge" [class.up]="d.action === 'BUY'" [class.down]="d.action === 'SELL'">{{ d.action === 'BUY' ? 'MUA' : d.action === 'SELL' ? 'BÁN' : d.action }}</span>
                <strong>{{ d.symbol }}</strong> <span>{{ d.quantity | number }} cp</span>
                <span class="muted">· tin cậy {{ d.confidence * 100 | number:'1.0-0' }}%</span>
                @if (d.executed) { <span class="c-up">✓ đã khớp</span> } @else { <span class="c-down">✗ {{ d.error }}</span> }
                <div class="reason">{{ d.reason }}</div>
              </div>
            } @empty { <div class="muted small">Không giao dịch — danh mục đã sát mục tiêu.</div> }
          </div>
        } @empty { <div class="empty">Chưa có lượt nào.</div> }
      </div>

      @if (aiP(); as p) {
        <div class="card scroll" style="margin-top:16px">
          <div class="row space"><h2>Danh mục của {{ b.name }}</h2><span class="muted">Tiền mặt: {{ p.cash | money }} đ</span></div>
          <app-holdings-table [holdings]="p.holdings" [showPlan]="true" />
        </div>
      }

      <div class="card scroll" style="margin-top:16px">
        <h2>Lệnh của {{ b.name }}</h2>
        <app-trades-table [trades]="aiTrades()" [showNote]="true" />
      </div>
    }
  `,
  styles: [`
    .podium { display: flex; flex-wrap: wrap; gap: 12px; justify-content: center; }
    .slot { flex: 1 1 180px; max-width: 260px; text-align: center; border: 1px solid var(--border); border-radius: 10px; padding: 12px; border-top-width: 4px; }
    .slot.lead { box-shadow: 0 0 0 1px currentColor inset; }
    .who { font-size: 15px; }
    .rank { color: var(--muted); font-weight: 700; }
    .ret { font-size: 28px; font-weight: 700; font-variant-numeric: tabular-nums; }
    .text { margin-top: 12px; font-size: 15px; text-align: center; }
    .legend { display: flex; flex-wrap: wrap; gap: 4px 8px; align-items: center; color: var(--muted); font-size: 12px; margin-top: 8px; }
    .dot { width: 10px; height: 10px; border-radius: 50%; display: inline-block; margin: 0 4px 0 6px; }
    .badge.off { opacity: .55; }
    .best { font-weight: 700; color: #fff; }
    .tabs { display: flex; gap: 4px; border-bottom: 1px solid var(--border); margin: 8px 0 16px; flex-wrap: wrap; }
    .tab { background: none; border: none; border-bottom: 3px solid transparent; color: var(--text, #e6edf3); padding: 10px 14px; cursor: pointer; font-size: 14px; }
    .tab.active { font-weight: 700; }
    .run { width: 100%; padding: 12px; margin-top: 16px; font-size: 15px; }
    .small { font-size: 12px; }
    .view { color: var(--muted); }
    .alert.info { background: color-mix(in srgb, #4f8cff 12%, transparent); border: 1px solid color-mix(in srgb, #4f8cff 40%, transparent); padding: 8px 12px; border-radius: 8px; margin: 8px 0; font-size: 13px; }
    code { background: #0d1117; padding: 2px 6px; border-radius: 4px; user-select: all; }
    .run-item { padding: 12px 0; border-bottom: 1px solid var(--border); }
    .decision { margin: 8px 0 0 12px; }
    .decision > * { margin-right: 6px; }
    .reason { color: var(--muted); font-size: 13px; margin: 4px 0 0; }
    .view-line { margin-top: 4px; font-style: italic; }
    .badge.phase { margin-left: 6px; font-weight: 500; }
    .wrap { white-space: normal; min-width: 240px; }
    .journal { padding: 8px 0; border-bottom: 1px solid var(--border); }
    .journal > * { margin-right: 6px; }
    .journal.lesson .badge { border-color: #f59e0b; }
    .jtext { margin-top: 4px; font-size: 13px; }
    .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(120px, 1fr)); gap: 10px; margin-bottom: 10px; font-variant-numeric: tabular-nums; }
    .cfg-card summary { cursor: pointer; list-style: none; }
    .cfg-card[open] summary { margin-bottom: 12px; }
  `],
})
export class AiArenaComponent {
  private api = inject(ApiService);
  private destroy = inject(DestroyRef);

  bots = signal<AiBot[]>([]);
  sel = signal('');
  bot = computed(() => this.bots().find(b => b.id === this.sel()) ?? null);
  cmp = signal<Compare | null>(null);
  series = computed<EquitySeries[]>(() =>
    (this.cmp()?.participants ?? []).map(p => ({ name: p.name, color: p.color, points: p.curve })));
  aiP = signal<Portfolio | null>(null);
  runs = signal<AiRun[]>([]);
  latestAi = computed(() => this.runs().find(r => r.engine !== 'rules') ?? null);
  aiTrades = signal<Trade[]>([]);
  journal = signal<AiJournal[]>([]);
  /** Kế hoạch ngày gần nhất được viết trong hôm nay */
  todayPlan = computed(() => this.journal().find(j => j.kind === 'plan' && new Date(j.createdAt).toDateString() === new Date().toDateString()) ?? null);
  session = signal<MarketSession | null>(null);
  cfgOpen = signal(false);
  running = signal(false);
  error = signal('');
  cls = signClass;

  metrics: Metric[] = [
    { label: 'Lợi nhuận', fmt: p => fmtPct(p.returnPercent), higherBetter: true, get: p => p.returnPercent },
    { label: 'Lãi/lỗ đã chốt', fmt: p => p.realizedPnl.toLocaleString('vi-VN') + ' đ', higherBetter: true, get: p => p.realizedPnl },
    { label: 'Tỉ lệ thắng (lệnh bán)', fmt: p => p.closedTrades ? p.winRate.toFixed(1) + '%' : '—', higherBetter: true, get: p => p.winRate },
    { label: 'Sụt giảm tối đa', fmt: p => p.maxDrawdownPercent.toFixed(2) + '%', higherBetter: false, get: p => p.maxDrawdownPercent },
    { label: 'Số lệnh', fmt: p => String(p.tradeCount), higherBetter: null, get: p => p.tradeCount },
  ];

  constructor() {
    this.api.aiBots().subscribe(list => {
      this.bots.set(list);
      const first = list.find(b => b.active) ?? list[0];
      if (first) this.select(first.id);
    });
    timer(0, 10000).pipe(switchMap(() => this.api.compare()), takeUntilDestroyed(this.destroy))
      .subscribe(c => this.cmp.set(c));
    timer(0, 30000).pipe(switchMap(() => this.api.session()), takeUntilDestroyed(this.destroy))
      .subscribe(s => this.session.set(s));
    timer(10000, 10000).pipe(takeUntilDestroyed(this.destroy)).subscribe(() => {
      if (this.sel() && !this.running()) this.loadBot();
    });
  }

  icon(id: string) { return id === 'human' ? '👤' : '🤖'; }

  phaseName(id: string) {
    return ({ premarket: 'Trước phiên', opening: 'ATO & đầu phiên', morning: 'Giữa phiên sáng', lunch: 'Nghỉ trưa',
      afternoon: 'Phiên chiều', closing: 'Trước ATC', postmarket: 'Sau phiên', holiday: 'Ngày nghỉ' } as Record<string, string>)[id] ?? id;
  }

  /** Ghi chú (dùng lại phân tích, ngoài giờ giao dịch...) không phải lỗi */
  isNote(msg: string) { return msg.startsWith('ℹ') || msg.startsWith('Dùng lại phân tích'); }

  isBest(m: Metric, p: Performance, all: Performance[]) {
    if (m.higherBetter === null || all.length < 2) return false;
    const vals = all.map(m.get);
    const best = m.higherBetter ? Math.max(...vals) : Math.min(...vals);
    return m.get(p) === best && vals.filter(v => v === best).length < all.length;
  }

  select(id: string) {
    if (id === this.sel()) return;
    this.sel.set(id);
    this.error.set('');
    this.aiP.set(null);
    this.runs.set([]);
    this.aiTrades.set([]);
    this.journal.set([]);
    this.loadBot();
  }

  run() {
    const id = this.sel();
    this.running.set(true);
    this.error.set('');
    this.api.aiRun(id).subscribe({
      next: () => {
        this.running.set(false);
        if (id === this.sel()) this.loadBot();
        this.api.compare().subscribe(c => this.cmp.set(c));
      },
      error: e => { this.error.set(errorMessage(e)); this.running.set(false); },
    });
  }

  private loadBot() {
    const id = this.sel();
    const keep = <T>(set: (v: T) => void) => (v: T) => { if (id === this.sel()) set(v); };
    this.api.aiPortfolio(id).subscribe(keep<Portfolio>(p => this.aiP.set(p)));
    this.api.aiRuns(id).subscribe(keep<AiRun[]>(r => this.runs.set(r)));
    this.api.orders('ai', id).subscribe(keep<Trade[]>(t => this.aiTrades.set(t)));
    this.api.aiJournal(id).subscribe(keep<AiJournal[]>(j => this.journal.set(j)));
  }
}

function fmtPct(v: number) { return (v > 0 ? '+' : '') + v.toFixed(2) + '%'; }
