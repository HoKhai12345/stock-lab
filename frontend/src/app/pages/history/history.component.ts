import { DatePipe } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { AiBot, TradingDay, TradingDayDetail } from '../../core/models';
import { MoneyPipe, PctPipe, VolumePipe, signClass } from '../../shared/format';
import { TradesTableComponent } from '../portfolio/portfolio.component';

/** Sổ phiên giao dịch: mỗi ngày của từng AI / của bạn — tài sản, lãi lỗ, lệnh, kế hoạch & tổng kết AI. */
@Component({
  selector: 'app-history',
  standalone: true,
  imports: [DatePipe, MoneyPipe, PctPipe, VolumePipe, TradesTableComponent],
  template: `
    <div class="head">
      <h2>📒 Sổ phiên giao dịch</h2>
      <div class="tabs">
        <button [class.active]="who() === 'human'" (click)="select('human')">👤 Của tôi</button>
        @for (b of bots(); track b.id) {
          <button [class.active]="who() === b.id" (click)="select(b.id)" [style.border-color]="who() === b.id ? b.color : null">🤖 {{ b.name }}</button>
        }
      </div>
    </div>
    <p class="muted hint">Mỗi ngày giao dịch được chốt sổ lúc 15:05. Ngày "tạm tính" là hôm nay chưa chốt; ngày "dựng lại" được tính từ dữ liệu tài sản cũ (không có danh mục cuối ngày).</p>

    @if (days().length) {
      <div class="summary grid grid-4">
        <div class="card stat"><div class="label">Số ngày</div><div class="value">{{ days().length }}</div></div>
        <div class="card stat"><div class="label">Ngày lãi / lỗ</div>
          <div class="value"><span class="c-up">{{ upDays() }}</span> / <span class="c-down">{{ downDays() }}</span></div></div>
        <div class="card stat"><div class="label">Thắng rổ BQ-35</div><div class="value">{{ beatDays() }} ngày</div></div>
        <div class="card stat"><div class="label">Lợi nhuận luỹ kế</div>
          <div class="value" [class]="cls(days()[0].returnPercent)">{{ days()[0].returnPercent | pct }}</div></div>
      </div>
    }

    <div class="card">
      <table class="tbl">
        <thead><tr>
          <th>Ngày</th><th class="num">Tài sản cuối ngày</th><th class="num">Lãi/lỗ ngày</th><th class="num">%</th>
          <th class="num">BQ-35</th><th class="num">Luỹ kế</th><th class="num">Mua / Bán</th><th class="num">Lãi chốt</th>
          <th class="num">Phí+thuế</th><th class="num">Lượt AI</th><th>Trạng thái</th>
        </tr></thead>
        <tbody>
          @for (d of days(); track d.date) {
            <tr class="day-row" [class.sel]="selected()?.day?.date === d.date" (click)="open(d.date)">
              <td><strong>{{ dow(d.date) }} {{ d.date | date:'dd/MM/yyyy' }}</strong></td>
              <td class="num">{{ d.endEquity | money }}</td>
              <td class="num" [class]="cls(d.dayPnl)">{{ d.dayPnl | money }}</td>
              <td class="num" [class]="cls(d.dayChangePercent)">{{ d.dayChangePercent | pct }}</td>
              <td class="num muted">{{ d.indexChangePercent == null ? '—' : (d.indexChangePercent | pct) }}</td>
              <td class="num" [class]="cls(d.returnPercent)">{{ d.returnPercent | pct }}</td>
              <td class="num">{{ d.buys }} / {{ d.sells }}</td>
              <td class="num" [class]="cls(d.realizedPnl)">{{ d.realizedPnl ? (d.realizedPnl | money) : '—' }}</td>
              <td class="num muted">{{ d.fees | money }}</td>
              <td class="num">{{ d.aiRuns || '—' }}@if (d.aiErrors) { <span class="c-down" title="lỗi"> ⚠{{ d.aiErrors }}</span> }</td>
              <td>
                @if (d.live) { <span class="badge live">Tạm tính</span> }
                @else if (d.final) { <span class="badge ok">Đã chốt</span> }
                @else { <span class="badge muted">Dựng lại</span> }
              </td>
            </tr>
          } @empty { <tr><td colspan="11" class="empty">{{ loading() ? 'Đang tải…' : 'Chưa có ngày giao dịch nào.' }}</td></tr> }
        </tbody>
      </table>
    </div>

    @if (selected(); as s) {
      <div class="card detail">
        <h3>Phiên {{ dow(s.day.date) }}, {{ s.day.date | date:'dd/MM/yyyy' }}
          @if (s.day.live) { <span class="badge live">Tạm tính</span> }</h3>
        <div class="grid grid-4 stats">
          <div class="stat"><div class="label">Đầu ngày → cuối ngày</div><div class="value sm">{{ s.day.startEquity | money }} → {{ s.day.endEquity | money }}</div></div>
          <div class="stat"><div class="label">Lãi/lỗ ngày</div><div class="value sm" [class]="cls(s.day.dayPnl)">{{ s.day.dayPnl | money }} ({{ s.day.dayChangePercent | pct }})</div></div>
          <div class="stat"><div class="label">Tiền / Sức mua / Tiền chờ về</div><div class="value sm">{{ s.day.cash | money }} / {{ s.day.buyingPower | money }} / {{ s.day.pendingCash | money }}</div></div>
          <div class="stat"><div class="label">Giá trị mua / bán</div><div class="value sm">{{ s.day.buyValue | money }} / {{ s.day.sellValue | money }}</div></div>
        </div>

        @if (s.day.dayPlan || s.day.review) {
          <div class="grid grid-2">
            @if (s.day.dayPlan) { <div class="box"><div class="label">🗺 Kế hoạch ngày của AI</div><p>{{ s.day.dayPlan }}</p></div> }
            @if (s.day.review) { <div class="box"><div class="label">📝 Tổng kết sau phiên</div><p>{{ s.day.review }}</p></div> }
          </div>
        }

        <h4>Danh mục cuối ngày</h4>
        <table class="tbl">
          <thead><tr><th>Mã</th><th class="num">KL</th><th class="num">Giá vốn</th><th class="num">Giá đóng</th><th class="num">Giá trị</th><th class="num">Lãi/lỗ</th><th>Cắt lỗ / Mục tiêu</th><th>Luận điểm</th></tr></thead>
          <tbody>
            @for (h of s.holdings; track h.symbol) {
              <tr>
                <td><strong>{{ h.symbol }}</strong></td><td class="num">{{ h.quantity | vol }}</td>
                <td class="num">{{ h.avgPrice | money }}</td><td class="num">{{ h.closePrice | money }}</td>
                <td class="num">{{ h.value | money }}</td><td class="num" [class]="cls(h.pnlPercent)">{{ h.pnlPercent | pct }}</td>
                <td class="small">{{ h.stopPrice ? '✂ ' + (h.stopPrice | money) : '' }} {{ h.targetPrice ? '🎯 ' + (h.targetPrice | money) : '' }}</td>
                <td class="note">{{ h.thesis }}</td>
              </tr>
            } @empty { <tr><td colspan="8" class="empty">{{ s.day.final || s.day.live ? 'Không nắm giữ cổ phiếu (100% tiền).' : 'Ngày dựng lại — không có danh mục cuối ngày.' }}</td></tr> }
          </tbody>
        </table>

        <h4>Lệnh trong ngày ({{ s.trades.length }})</h4>
        <app-trades-table [trades]="s.trades" [showNote]="true" />

        @if (s.runs.length) {
          <h4>Các lượt AI phân tích ({{ s.runs.length }})</h4>
          @for (r of s.runs; track r.id) {
            <details class="run">
              <summary>
                <span class="muted">{{ r.createdAt | date:'HH:mm' }}</span>
                <span class="badge">{{ r.engine === 'rules' ? 'Cắt lỗ/chốt lời tự động' : phaseName(r.phase) }}</span>
                {{ r.decisions.length }} quyết định
                @if (r.error && !isNote(r.error)) { <span class="c-down">⚠ lỗi</span> }
              </summary>
              @if (r.marketView) { <p><strong>Nhận định:</strong> {{ r.marketView }}</p> }
              @if (r.newsDigest) { <p class="muted"><strong>Tin tức:</strong> {{ r.newsDigest }}</p> }
              @for (dc of r.decisions; track $index) {
                <div class="dec"><span class="badge">{{ dc.action }}</span> <strong>{{ dc.symbol }}</strong> {{ dc.quantity | vol }} — {{ dc.reason }}
                  @if (dc.error) { <span class="c-down"> ({{ dc.error }})</span> }</div>
              }
              @if (r.error) { <p [class]="isNote(r.error) ? 'muted' : 'c-down'">{{ r.error }}</p> }
            </details>
          }
        }

        @if (s.journal.length) {
          <h4>Nhật ký trong ngày</h4>
          @for (j of s.journal; track j.id) {
            <div class="jr"><span class="muted">{{ j.createdAt | date:'HH:mm' }}</span>
              <span class="badge">{{ j.kind === 'plan' ? 'Kế hoạch' : j.kind === 'review' ? 'Tổng kết' : 'Bài học' }}</span>
              @if (j.symbol) { <strong>{{ j.symbol }}</strong> } {{ j.text }}</div>
          }
        }
      </div>
    }
  `,
  styles: [`
    .head { display: flex; align-items: center; justify-content: space-between; gap: 16px; flex-wrap: wrap; }
    .tabs { display: flex; gap: 8px; flex-wrap: wrap; }
    .tabs button { background: var(--panel, #1e293b); border: 1px solid var(--border, #334155); color: inherit; padding: 6px 12px; border-radius: 8px; cursor: pointer; }
    .tabs button.active { border-color: var(--accent, #3b82f6); font-weight: 600; }
    .hint { font-size: 13px; margin: 4px 0 16px; }
    .summary { margin-bottom: 16px; }
    .day-row { cursor: pointer; } .day-row:hover, .day-row.sel { background: rgba(59,130,246,.08); }
    .badge.live { background: rgba(245,158,11,.15); color: #f59e0b; }
    .badge.ok { background: rgba(34,197,94,.15); color: #22c55e; }
    .detail { margin-top: 16px; } .stats { margin: 12px 0; }
    .value.sm { font-size: 15px; }
    .box { border: 1px solid var(--border, #334155); border-radius: 8px; padding: 10px 12px; margin-bottom: 12px; }
    .box p { margin: 6px 0 0; white-space: pre-wrap; } .label { color: var(--muted); font-size: 12px; }
    h4 { margin: 18px 0 8px; }
    .note { white-space: normal; min-width: 220px; color: var(--muted); font-size: 13px; } .small { font-size: 12px; white-space: nowrap; }
    .run { border-bottom: 1px solid var(--border, #334155); padding: 8px 0; } .run summary { cursor: pointer; display: flex; gap: 8px; align-items: center; }
    .dec, .jr { font-size: 13px; padding: 3px 0; }
  `],
})
export class HistoryComponent implements OnInit {
  private api = inject(ApiService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  cls = signClass;

  bots = signal<AiBot[]>([]);
  who = signal('human');
  days = signal<TradingDay[]>([]);
  selected = signal<TradingDayDetail | null>(null);
  loading = signal(false);

  upDays = () => this.days().filter(d => d.dayPnl > 0).length;
  downDays = () => this.days().filter(d => d.dayPnl < 0).length;
  beatDays = () => this.days().filter(d => d.indexChangePercent != null && d.dayChangePercent > d.indexChangePercent).length;

  ngOnInit() {
    this.api.aiBots().subscribe(b => this.bots.set(b));
    this.select(this.route.snapshot.queryParamMap.get('who') ?? 'human');
  }

  select(who: string) {
    this.who.set(who);
    this.selected.set(null);
    this.days.set([]);
    this.loading.set(true);
    this.router.navigate([], { queryParams: { who }, replaceUrl: true });
    this.api.historyDays(who).subscribe({
      next: d => { this.days.set(d); this.loading.set(false); if (d.length) this.open(d[0].date); },
      error: () => this.loading.set(false),
    });
  }

  open(date: string) {
    this.api.historyDay(this.who(), date).subscribe(d => this.selected.set(d));
  }

  phaseName(id: string) {
    return ({ premarket: 'Trước phiên', opening: 'ATO & đầu phiên', morning: 'Giữa phiên sáng', lunch: 'Nghỉ trưa',
      afternoon: 'Phiên chiều', closing: 'Trước ATC', postmarket: 'Sau phiên', holiday: 'Ngày nghỉ' } as Record<string, string>)[id] ?? id;
  }

  dow(date: string) { return ['CN', 'T2', 'T3', 'T4', 'T5', 'T6', 'T7'][new Date(date + 'T00:00:00').getDay()]; }

  isNote(msg: string) { return msg.startsWith('ℹ') || msg.startsWith('Dùng lại phân tích'); }
}
