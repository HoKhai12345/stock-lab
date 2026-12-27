import { DatePipe } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { switchMap, timer } from 'rxjs';
import { ApiService, errorMessage } from '../../core/api.service';
import { AppNotification, PendingOrder, PriceAlert } from '../../core/models';
import { MoneyPipe, VolumePipe } from '../../shared/format';

/** Sổ lệnh chờ (LO/ATO/ATC), cảnh báo giá và lịch sử thông báo của người chơi. */
@Component({
  selector: 'app-orders',
  standalone: true,
  imports: [DatePipe, RouterLink, MoneyPipe, VolumePipe],
  template: `
    <div class="row space wrap">
      <h1>🧾 Sổ lệnh &amp; cảnh báo</h1>
      <span class="muted">Đặt lệnh LO/ATO/ATC và cảnh báo giá ở trang từng mã (bấm vào mã trên Bảng giá).</span>
    </div>
    @if (msg(); as m) { <div class="alert" [class.ok]="m.ok" [class.error]="!m.ok">{{ m.text }}</div> }

    <div class="card">
      <div class="row space wrap">
        <h2>Lệnh chờ khớp ({{ openCount() }} đang chờ · giữ {{ reserved() | money }})</h2>
        <div class="tabs">
          <button [class.active]="filter() === 'open'" (click)="filter.set('open')">Đang chờ</button>
          <button [class.active]="filter() === 'all'" (click)="filter.set('all')">Tất cả</button>
        </div>
      </div>
      <div class="scroll">
        <table class="tbl">
          <thead><tr>
            <th>#</th><th>Đặt lúc</th><th>Phiên</th><th>Mã</th><th>Lệnh</th><th>Loại</th><th class="num">KL</th>
            <th class="num">Giá đặt</th><th class="num">Giữ tiền</th><th>Trạng thái</th><th class="num">Giá khớp</th><th>Ghi chú</th><th></th>
          </tr></thead>
          <tbody>
            @for (o of shown(); track o.id) {
              <tr>
                <td class="muted">{{ o.id }}</td>
                <td>{{ o.createdAt | date:'HH:mm:ss dd/MM' }}</td>
                <td>{{ o.tradeDate.split('-').reverse().slice(0, 2).join('/') }}</td>
                <td><a [routerLink]="['/stock', o.symbol]"><strong>{{ o.symbol }}</strong></a></td>
                <td [class]="o.side === 'Buy' ? 'c-up' : 'c-down'">{{ o.side === 'Buy' ? 'MUA' : 'BÁN' }}</td>
                <td>{{ o.type }}</td>
                <td class="num">{{ o.quantity | vol }}</td>
                <td class="num">{{ o.limitPrice ? (o.limitPrice | money) : '—' }}</td>
                <td class="num">{{ o.reserved ? (o.reserved | money) : '' }}</td>
                <td><span class="st" [class]="'st ' + o.status">{{ statusText(o.status) }}</span></td>
                <td class="num">{{ o.filledPrice ? (o.filledPrice | money) : '' }}</td>
                <td class="muted note">{{ o.message }}</td>
                <td>@if (o.status === 'Pending') { <button class="btn btn-sm" (click)="cancel(o)">Huỷ</button> }</td>
              </tr>
            } @empty {
              <tr><td colspan="13" class="empty">{{ filter() === 'open' ? 'Không có lệnh đang chờ.' : 'Chưa có lệnh chờ nào.' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <div class="hint muted">
        LO mua khớp khi giá ≤ giá đặt, bán khi giá ≥ giá đặt (khớp ở giá thị trường lúc đó). ATO khớp 9:15, ATC khớp 14:45.
        Hết phiên chưa khớp → hết hiệu lực. Lệnh mua giữ tiền (LO theo giá đặt, ATO/ATC theo giá trần) nên sức mua giảm tương ứng.
      </div>
    </div>

    <div class="grid-2 two">
      <div class="card">
        <h2>🔔 Cảnh báo giá ({{ activeAlerts() }} đang bật)</h2>
        @for (a of alerts(); track a.id) {
          <div class="line">
            <a [routerLink]="['/stock', a.symbol]"><strong>{{ a.symbol }}</strong></a>
            <span>{{ alertText(a) }}</span>
            @if (a.note) { <span class="muted">“{{ a.note }}”</span> }
            <span class="right" [class.muted]="a.active">{{ a.active ? 'đang chờ' : '✅ ' + (a.triggeredAt | date:'HH:mm dd/MM') + ' @ ' + (a.triggeredPrice | money) }}</span>
            <button class="btn btn-sm" (click)="removeAlert(a)">✕</button>
          </div>
        } @empty { <div class="empty">Chưa có cảnh báo. Vào trang một mã → thẻ "Cảnh báo giá" để thêm.</div> }
      </div>

      <div class="card">
        <div class="row space">
          <h2>Lịch sử thông báo</h2>
          <button class="btn btn-sm" (click)="readAll()">Đánh dấu đã đọc hết</button>
        </div>
        @for (n of notes(); track n.id) {
          <div class="line col" [class.unread]="!n.read">
            <div><strong>{{ n.title }}</strong></div>
            @if (n.body) { <div class="muted small">{{ n.body }}</div> }
            <div class="muted small">{{ n.createdAt | date:'HH:mm:ss dd/MM/yyyy' }}
              @if (n.link) { · <a [routerLink]="n.link">mở</a> }</div>
          </div>
        } @empty { <div class="empty">Chưa có thông báo.</div> }
      </div>
    </div>
  `,
  styles: [`
    .card { margin-bottom: 16px; }
    .tabs { display: flex; gap: 4px; background: var(--panel-2); border-radius: 8px; padding: 3px; }
    .tabs button { background: none; border: none; color: var(--muted); padding: 5px 12px; border-radius: 6px; cursor: pointer; font-weight: 600; }
    .tabs button.active { background: var(--panel); color: var(--text); box-shadow: 0 0 0 1px var(--border); }
    .st { font-size: 12px; padding: 2px 8px; border-radius: 10px; background: var(--panel-2); white-space: nowrap; }
    .st.Pending { color: #f59e0b; } .st.Filled { color: #22c55e; } .st.Rejected { color: #ef4444; } .st.Expired, .st.Cancelled { color: var(--muted); }
    .note { max-width: 320px; font-size: 12px; }
    .hint { font-size: 12px; margin-top: 10px; }
    .two { gap: 16px; }
    .line { display: flex; gap: 10px; align-items: center; padding: 8px 0; border-bottom: 1px dashed var(--border); font-size: 13px; }
    .line.col { flex-direction: column; align-items: flex-start; gap: 2px; }
    .line.unread { border-left: 3px solid var(--accent-2); padding-left: 8px; }
    .right { margin-left: auto; font-size: 12px; }
    .small { font-size: 12px; }
  `],
})
export class OrdersComponent {
  private api = inject(ApiService);
  orders = signal<PendingOrder[]>([]);
  alerts = signal<PriceAlert[]>([]);
  notes = signal<AppNotification[]>([]);
  filter = signal<'open' | 'all'>('open');
  msg = signal<{ ok: boolean; text: string } | null>(null);

  shown = computed(() => this.filter() === 'open' ? this.orders().filter(o => o.status === 'Pending') : this.orders());
  openCount = computed(() => this.orders().filter(o => o.status === 'Pending').length);
  reserved = computed(() => this.orders().reduce((s, o) => s + (o.status === 'Pending' ? o.reserved : 0), 0));
  activeAlerts = computed(() => this.alerts().filter(a => a.active).length);

  constructor() {
    timer(0, 10000).pipe(switchMap(() => this.api.pendingOrders('all')), takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(l => this.orders.set(l));
    this.loadSide();
  }

  private loadSide() {
    this.api.alerts().subscribe(l => this.alerts.set(l));
    this.api.notifications(100).subscribe(r => this.notes.set(r.items));
  }

  statusText(s: string) {
    return ({ Pending: 'Chờ khớp', Filled: 'Đã khớp', Cancelled: 'Đã huỷ', Expired: 'Hết hạn', Rejected: 'Bị từ chối' } as Record<string, string>)[s] ?? s;
  }

  alertText(a: PriceAlert) {
    const v = a.value.toLocaleString('vi-VN');
    return ({ above: 'Giá ≥ ' + v, below: 'Giá ≤ ' + v, changeUp: 'Tăng ≥ ' + v + '%', changeDown: 'Giảm ≥ ' + v + '%', volume: 'KL ≥ ' + v + '× TB20' } as Record<string, string>)[a.kind];
  }

  cancel(o: PendingOrder) {
    this.api.cancelPending(o.id).subscribe({
      next: r => { this.orders.update(l => l.map(x => x.id === r.id ? r : x)); this.msg.set({ ok: true, text: `Đã huỷ lệnh #${o.id}.` }); },
      error: e => this.msg.set({ ok: false, text: errorMessage(e) }),
    });
  }

  removeAlert(a: PriceAlert) { this.api.deleteAlert(a.id).subscribe(() => this.alerts.update(l => l.filter(x => x.id !== a.id))); }
  readAll() { this.api.readAllNotifications().subscribe(() => this.notes.update(l => l.map(n => ({ ...n, read: true })))); }
}
