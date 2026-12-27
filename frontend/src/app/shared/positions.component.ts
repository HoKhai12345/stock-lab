import { DatePipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../core/api.service';
import { Position, PositionSummary } from '../core/models';
import { MoneyPipe, PctPipe, VolumePipe, signClass } from './format';

type Filter = 'all' | 'open' | 'closed';

/**
 * Nhật ký vị thế: mỗi mã chia theo vòng "mua → bán hết".
 * Trả lời nhanh: đang giữ mã nào, mua khi nào, bán khi nào, giữ bao lâu, lãi/lỗ bao nhiêu.
 */
@Component({
  selector: 'app-positions',
  standalone: true,
  imports: [DatePipe, RouterLink, MoneyPipe, PctPipe, VolumePipe],
  template: `
    @if (error()) { <div class="card c-down">{{ error() }}</div> }
    @if (data(); as d) {
      <div class="summary">
        <div class="card stat"><div class="label">Đang giữ</div><div class="value">{{ d.openCount }} mã</div>
          <div class="small" [class]="cls(d.unrealizedPnl)">tạm tính {{ d.unrealizedPnl | money }}</div></div>
        <div class="card stat"><div class="label">Đã bán hết</div><div class="value">{{ d.closedCount }} vị thế</div>
          <div class="small"><span class="c-up">{{ d.winCount }} lãi</span> · <span class="c-down">{{ d.lossCount }} lỗ</span>
            @if (d.closedCount > 0) { · thắng {{ (d.winCount / d.closedCount * 100) | pct:false }} }</div></div>
        <div class="card stat"><div class="label">Lãi/lỗ đã chốt</div>
          <div class="value" [class]="cls(d.realizedPnl)">{{ d.realizedPnl | money }}</div>
          <div class="small muted">sau phí và thuế</div></div>
      </div>

      <div class="row space bar">
        <div class="seg">
          <button [class.active]="filter() === 'all'" (click)="filter.set('all')">Tất cả ({{ d.positions.length }})</button>
          <button [class.active]="filter() === 'open'" (click)="filter.set('open')">Đang giữ ({{ d.openCount }})</button>
          <button [class.active]="filter() === 'closed'" (click)="filter.set('closed')">Đã bán ({{ d.closedCount }})</button>
        </div>
        <input class="input search" placeholder="Lọc mã…" [value]="q()" (input)="q.set($any($event.target).value)" />
      </div>

      <div class="card scroll">
        <table class="tbl">
          <thead><tr>
            <th></th><th>Mã</th><th>Trạng thái</th><th>Mua lần đầu</th><th>Bán hết</th><th class="num">Giữ</th>
            <th class="num">KL đang giữ</th><th class="num">Giá mua TB</th><th class="num">Giá bán TB / hiện tại</th>
            <th class="num">Lãi/lỗ</th><th class="num">%</th>
          </tr></thead>
          <tbody>
            @for (p of shown(); track key(p)) {
              <tr class="pos" [class.closed]="!p.open" (click)="toggle(p)">
                <td class="caret">{{ isOpen(p) ? '▾' : '▸' }}</td>
                <td><a [routerLink]="['/stock', p.symbol]" (click)="$event.stopPropagation()"><strong>{{ p.symbol }}</strong></a>
                  <div class="muted tiny">{{ p.name }}</div></td>
                <td>@if (p.open) { <span class="badge up">ĐANG GIỮ</span> } @else { <span class="badge">ĐÃ BÁN</span> }</td>
                <td class="muted">{{ p.openedAt | date:'HH:mm dd/MM/yy' }}</td>
                <td class="muted">{{ p.closedAt ? (p.closedAt | date:'HH:mm dd/MM/yy') : '—' }}</td>
                <td class="num">{{ p.daysHeld }} ngày</td>
                <td class="num">{{ p.open ? (p.quantity | vol) : '—' }}
                  @if (!p.open) { <div class="muted tiny">tối đa {{ p.maxQuantity | vol }}</div> }</td>
                <td class="num">{{ p.avgBuyPrice | money }}</td>
                <td class="num">
                  @if (p.open) { {{ p.marketPrice != null ? (p.marketPrice | money) : '—' }} <div class="muted tiny">giá hiện tại</div> }
                  @else { {{ p.avgSellPrice != null ? (p.avgSellPrice | money) : '—' }} <div class="muted tiny">giá bán TB</div> }
                </td>
                <td class="num" [class]="cls(p.totalPnl)"><strong>{{ p.totalPnl | money }}</strong>
                  @if (p.open && p.realizedPnl !== 0) { <div class="tiny muted">đã chốt {{ p.realizedPnl | money }}</div> }</td>
                <td class="num" [class]="cls(p.totalPnl)">{{ p.totalPnlPercent != null ? (p.totalPnlPercent | pct) : '—' }}</td>
              </tr>
              @if (isOpen(p)) {
                <tr class="detail"><td></td><td colspan="10">
                  <div class="timeline">
                    @for (e of p.events; track e.id) {
                      <div class="ev" [class.buy]="e.side === 'Buy'" [class.sell]="e.side === 'Sell'">
                        <div class="dot"></div>
                        <div class="ev-main">
                          <div>
                            <span class="badge" [class.up]="e.side === 'Buy'" [class.down]="e.side === 'Sell'">{{ e.side === 'Buy' ? 'MUA' : 'BÁN' }}</span>
                            <strong>{{ e.quantity | vol }}</strong> × {{ e.price | money }}
                            <span class="muted"> · {{ e.time | date:'HH:mm:ss dd/MM/yyyy' }} · phí {{ e.fee | money }}</span>
                            @if (e.realizedPnl != null) { · <span [class]="cls(e.realizedPnl)">chốt {{ e.realizedPnl | money }}</span> }
                            <span class="muted"> → còn {{ e.quantityAfter | vol }}</span>
                          </div>
                          @if (e.note) { <div class="note">💬 {{ e.note }}</div> }
                        </div>
                      </div>
                    }
                    @if (p.open) {
                      <div class="ev now"><div class="dot"></div><div class="ev-main muted">Đang giữ {{ p.quantity | vol }} cp ·
                        tạm tính <span [class]="cls(p.unrealizedPnl ?? 0)">{{ (p.unrealizedPnl ?? 0) | money }}</span></div></div>
                    }
                  </div>
                  <div class="muted tiny" style="margin-top:6px">
                    Tổng mua {{ p.boughtQuantity | vol }} cp ({{ p.buyValue | money }}) · tổng bán {{ p.soldQuantity | vol }} cp ({{ p.sellValue | money }}) · phí + thuế {{ p.fees | money }}
                  </div>
                </td></tr>
              }
            } @empty { <tr><td colspan="11" class="empty">Chưa có vị thế nào{{ filter() !== 'all' || q() ? ' khớp bộ lọc' : '' }}.</td></tr> }
          </tbody>
        </table>
      </div>
    } @else if (!error()) { <div class="muted">Đang tải…</div> }
  `,
  styles: [`
    .summary { display: grid; grid-template-columns: repeat(3, 1fr); gap: 12px; margin-bottom: 12px; }
    .small { font-size: 12px; } .tiny { font-size: 11px; }
    .bar { margin-bottom: 10px; gap: 10px; flex-wrap: wrap; }
    .seg { display: flex; gap: 4px; }
    .seg button { background: var(--panel, transparent); border: 1px solid var(--border); color: var(--muted); padding: 6px 12px; border-radius: 6px; cursor: pointer; }
    .seg button.active { color: var(--text); border-color: var(--accent); font-weight: 600; }
    .search { max-width: 160px; }
    tr.pos { cursor: pointer; }
    tr.pos:hover { background: rgba(255,255,255,.03); }
    tr.closed td { opacity: .85; }
    .caret { width: 18px; color: var(--muted); }
    tr.detail td { background: rgba(255,255,255,.02); white-space: normal; }
    .timeline { border-left: 2px solid var(--border); margin-left: 6px; padding-left: 14px; display: flex; flex-direction: column; gap: 10px; }
    .ev { position: relative; }
    .ev .dot { position: absolute; left: -21px; top: 5px; width: 10px; height: 10px; border-radius: 50%; background: var(--muted); }
    .ev.buy .dot { background: var(--up, #22c55e); } .ev.sell .dot { background: var(--down, #ef4444); }
    .ev.now .dot { background: #f59e0b; }
    .note { color: var(--muted); font-size: 13px; margin-top: 3px; }
    @media (max-width: 800px) { .summary { grid-template-columns: 1fr; } }
  `],
})
export class PositionsComponent {
  private api = inject(ApiService);
  kind = input<'human' | 'ai'>('human');
  bot = input('');
  /** Tăng số này để tải lại (vd sau khi đặt lệnh / reset). */
  refresh = input(0);

  data = signal<PositionSummary | null>(null);
  error = signal('');
  filter = signal<Filter>('all');
  q = signal('');
  private expanded = signal(new Set<string>());
  cls = signClass;

  shown = computed(() => {
    const d = this.data();
    if (!d) return [];
    const q = this.q().trim().toUpperCase();
    return d.positions.filter(p =>
      (this.filter() === 'all' || (this.filter() === 'open') === p.open) && (!q || p.symbol.includes(q)));
  });

  constructor() {
    effect(() => {
      const kind = this.kind(), bot = this.bot();
      this.refresh();
      untracked(() => this.load(kind, bot));
    });
  }

  private load(kind: 'human' | 'ai', bot: string) {
    if (kind === 'ai' && !bot) return;
    this.api.positions(kind, bot).subscribe({
      next: d => {
        if (kind !== this.kind() || bot !== this.bot()) return;
        this.data.set(d);
        this.error.set('');
      },
      error: e => this.error.set(errorMessage(e)),
    });
  }

  key(p: Position) { return p.symbol + '|' + p.openedAt; }
  isOpen(p: Position) { return this.expanded().has(this.key(p)); }
  toggle(p: Position) {
    const s = new Set(this.expanded());
    const k = this.key(p);
    s.has(k) ? s.delete(k) : s.add(k);
    this.expanded.set(s);
  }
}
