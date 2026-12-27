import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { switchMap, timer } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { Stock } from '../../core/models';
import { PctPipe, PricePipe, VolumePipe, priceClass } from '../../shared/format';

@Component({
  selector: 'app-market',
  standalone: true,
  imports: [FormsModule, DecimalPipe, PricePipe, PctPipe, VolumePipe],
  template: `
    <div class="row space wrap" style="margin-bottom:16px">
      <h1>Bảng giá</h1>
      <div class="row wrap">
        <div class="tabs">
          <button class="btn btn-sm" [class.on]="tab() === 'all'" (click)="tab.set('all')">Tất cả</button>
          <button class="btn btn-sm" [class.on]="tab() === 'watch'" (click)="tab.set('watch')">★ Theo dõi ({{ watch().size }})</button>
        </div>
        <select class="input" style="width:170px" [ngModel]="industry()" (ngModelChange)="industry.set($event)">
          <option value="">Tất cả ngành</option>
          @for (i of industries(); track i) { <option [value]="i">{{ i }}</option> }
        </select>
        <input class="input" style="width:180px" placeholder="Tìm mã / tên…" [ngModel]="q()" (ngModelChange)="q.set($event)" />
      </div>
    </div>

    <div class="card scroll" style="padding:0">
      <table class="tbl">
        <thead>
          <tr>
            <th></th><th>Mã</th><th>Ngành</th>
            <th class="num">Trần</th><th class="num">Sàn</th><th class="num">TC</th>
            <th class="num">Giá khớp</th><th class="num">+/-</th><th class="num">%</th>
            <th class="num">Mở</th><th class="num">Cao</th><th class="num">Thấp</th><th class="num">Tổng KL</th>
          </tr>
        </thead>
        <tbody>
          @for (s of rows(); track s.symbol) {
            <tr class="clickable" (click)="open(s.symbol)">
              <td (click)="toggleWatch(s.symbol, $event)" class="star" [class.on]="watch().has(s.symbol)">★</td>
              <td><strong [class]="cls(s, s.price)">{{ s.symbol }}</strong></td>
              <td class="muted">{{ s.industry }}</td>
              <td class="num c-ceil">{{ s.ceiling | price }}</td>
              <td class="num c-floor">{{ s.floor | price }}</td>
              <td class="num c-ref">{{ s.refPrice | price }}</td>
              <td class="num price" [class]="cls(s, s.price)" [class.flash-up]="flash()[s.symbol] === 1" [class.flash-down]="flash()[s.symbol] === -1">
                <strong>{{ s.price | price }}</strong>
              </td>
              <td class="num" [class]="cls(s, s.price)">{{ s.change / 1000 | number:'1.2-2' }}</td>
              <td class="num" [class]="cls(s, s.price)">{{ s.changePercent | pct }}</td>
              <td class="num" [class]="cls(s, s.open)">{{ s.open | price }}</td>
              <td class="num" [class]="cls(s, s.high)">{{ s.high | price }}</td>
              <td class="num" [class]="cls(s, s.low)">{{ s.low | price }}</td>
              <td class="num">{{ s.volume | vol }}</td>
            </tr>
          } @empty {
            <tr><td colspan="13" class="empty">Không có mã phù hợp.</td></tr>
          }
        </tbody>
      </table>
    </div>
    <p class="muted" style="font-size:12px">Đơn vị giá: nghìn đồng. Giá thật từ VPS, cập nhật mỗi 5 giây trong giờ giao dịch. Click vào mã để xem biểu đồ và đặt lệnh.</p>
  `,
  styles: [`
    .tabs { display: flex; gap: 4px; }
    .tabs .on { border-color: var(--accent); background: color-mix(in srgb, var(--accent) 20%, transparent); }
    .star { color: var(--border); cursor: pointer; font-size: 16px; }
    .star.on { color: var(--ref); }
    .price { transition: background .6s; }
    .flash-up { background: color-mix(in srgb, var(--up) 25%, transparent); }
    .flash-down { background: color-mix(in srgb, var(--down) 25%, transparent); }
  `],
})
export class MarketComponent {
  private api = inject(ApiService);
  private router = inject(Router);

  stocks = signal<Stock[]>([]);
  watch = signal(new Set<string>());
  flash = signal<Record<string, number>>({});
  tab = signal<'all' | 'watch'>('all');
  q = signal('');
  industry = signal('');

  industries = computed(() => [...new Set(this.stocks().map(s => s.industry))].sort());
  rows = computed(() => {
    const q = this.q().trim().toUpperCase();
    return this.stocks().filter(s =>
      (this.tab() === 'all' || this.watch().has(s.symbol)) &&
      (!this.industry() || s.industry === this.industry()) &&
      (!q || s.symbol.includes(q) || s.name.toUpperCase().includes(q)));
  });

  constructor() {
    const destroy = inject(DestroyRef);
    timer(0, 3000).pipe(switchMap(() => this.api.stocks()), takeUntilDestroyed(destroy))
      .subscribe(list => this.update(list));
    this.api.watchlist().subscribe(w => this.watch.set(new Set(w)));
  }

  cls = (s: Stock, p: number) => priceClass(p, s.refPrice, s.ceiling, s.floor);

  open(symbol: string) { this.router.navigate(['/stock', symbol]); }

  toggleWatch(symbol: string, ev: Event) {
    ev.stopPropagation();
    const set = new Set(this.watch());
    const req = set.has(symbol) ? this.api.unwatch(symbol) : this.api.watch(symbol);
    set.has(symbol) ? set.delete(symbol) : set.add(symbol);
    this.watch.set(set);
    req.subscribe();
  }

  private update(list: Stock[]) {
    const prev = new Map(this.stocks().map(s => [s.symbol, s.price]));
    const flash: Record<string, number> = {};
    for (const s of list) {
      const p = prev.get(s.symbol);
      if (p != null && p !== s.price) flash[s.symbol] = s.price > p ? 1 : -1;
    }
    this.stocks.set(list);
    this.flash.set(flash);
    setTimeout(() => this.flash.set({}), 700);
  }
}
