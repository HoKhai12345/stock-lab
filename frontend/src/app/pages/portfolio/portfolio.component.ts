import { DatePipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { switchMap, timer } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { AccountService } from '../../core/account.service';
import { PositionsComponent } from '../../shared/positions.component';
import { Holding, Portfolio, Trade } from '../../core/models';
import { MoneyPipe, PctPipe, VolumePipe, signClass } from '../../shared/format';

/** Bảng nắm giữ dùng chung cho danh mục người và AI */
@Component({
  selector: 'app-holdings-table',
  standalone: true,
  imports: [RouterLink, DatePipe, MoneyPipe, PctPipe, VolumePipe],
  template: `
    <table class="tbl">
      <thead><tr>
        <th>Mã</th><th class="num">Tổng KL</th><th class="num" title="Đã về tài khoản, bán được">Khả dụng</th>
        <th class="num" title="Mua chưa về tài khoản (T+2), chưa bán được">Chờ về</th>
        <th class="num">Giá vốn</th><th class="num">Giá TT</th>
        <th class="num">Giá trị</th><th class="num">Lãi/lỗ</th><th class="num">%</th>
        @if (showPlan()) { <th>Kế hoạch AI</th> }
      </tr></thead>
      <tbody>
        @for (h of holdings(); track h.symbol) {
          <tr>
            <td><a [routerLink]="['/stock', h.symbol]"><strong>{{ h.symbol }}</strong></a></td>
            <td class="num">{{ h.quantity | vol }}</td>
            <td class="num">{{ h.available | vol }}</td>
            <td class="num">
              @if (h.pending > 0) {
                <span class="pending">{{ h.pending | vol }}</span>
                @for (l of h.pendingLots; track $index) {
                  <div class="lot">{{ l.quantity | vol }} về {{ l.settleAt | date:'HH:mm dd/MM' }}</div>
                }
              } @else { <span class="muted">—</span> }
            </td>
            <td class="num">{{ h.avgPrice | money }}</td>
            <td class="num">{{ h.marketPrice | money }}</td>
            <td class="num">{{ h.marketValue | money }}</td>
            <td class="num" [class]="cls(h.unrealizedPnl)">{{ h.unrealizedPnl | money }}</td>
            <td class="num" [class]="cls(h.unrealizedPnl)">{{ h.unrealizedPnlPercent | pct }}</td>
            @if (showPlan()) {
              <td class="plan">
                <div>
                  <span class="c-down">✂ {{ h.stopPrice ? (h.stopPrice | money) : '—' }}</span> ·
                  <span class="c-up">🎯 {{ h.targetPrice ? (h.targetPrice | money) : '—' }}</span>
                  @if (h.openedAt) { · <span class="muted">giữ từ {{ h.openedAt | date:'dd/MM' }}{{ h.horizonDays ? ', dự kiến ' + h.horizonDays + ' phiên' : '' }}</span> }
                </div>
                @if (h.thesis) { <div class="thesis">{{ h.thesis }}</div> }
              </td>
            }
          </tr>
        } @empty { <tr><td [attr.colspan]="showPlan() ? 10 : 9" class="empty">Chưa nắm giữ cổ phiếu nào.</td></tr> }
      </tbody>
    </table>
  `,
  styles: [`
    .pending { color: #f59e0b; font-weight: 600; }
    .lot { font-size: 11px; color: var(--muted); white-space: nowrap; }
    .plan { font-size: 12px; min-width: 260px; white-space: normal; }
    .thesis { color: var(--muted); margin-top: 2px; }
  `],
})
export class HoldingsTableComponent {
  holdings = input<Holding[]>([]);
  showPlan = input(false);
  cls = signClass;
}

@Component({
  selector: 'app-trades-table',
  standalone: true,
  imports: [DatePipe, MoneyPipe, VolumePipe],
  template: `
    <table class="tbl">
      <thead><tr>
        <th>Thời gian</th><th>Lệnh</th><th>Mã</th><th class="num">KL</th><th class="num">Giá</th>
        <th class="num">Phí+thuế</th><th class="num">Lãi/lỗ chốt</th><th>Thanh toán T+2</th>@if (showNote()) {<th>Lý do (AI)</th>}
      </tr></thead>
      <tbody>
        @for (t of trades(); track t.id) {
          <tr>
            <td class="muted">{{ t.createdAt | date:'HH:mm:ss dd/MM' }}</td>
            <td><span class="badge" [class.up]="t.side === 'Buy'" [class.down]="t.side === 'Sell'">{{ t.side === 'Buy' ? 'MUA' : 'BÁN' }}</span></td>
            <td><strong>{{ t.symbol }}</strong></td>
            <td class="num">{{ t.quantity | vol }}</td>
            <td class="num">{{ t.price | money }}</td>
            <td class="num muted">{{ t.fee | money }}</td>
            <td class="num" [class]="t.realizedPnl == null ? '' : t.realizedPnl >= 0 ? 'c-up' : 'c-down'">{{ t.realizedPnl == null ? '—' : (t.realizedPnl | money) }}</td>
            <td class="small">
              @if (isPending(t)) { <span class="wait">⏳ {{ t.side === 'Buy' ? 'CP' : 'Tiền' }} về {{ t.settleAt | date:'HH:mm dd/MM' }}</span> }
              @else { <span class="muted">✓ Đã về</span> }
            </td>
            @if (showNote()) { <td class="note">{{ t.note }}</td> }
          </tr>
        } @empty { <tr><td [attr.colspan]="showNote() ? 9 : 8" class="empty">Chưa có giao dịch.</td></tr> }
      </tbody>
    </table>
  `,
  styles: [`
    .note { white-space: normal; min-width: 260px; color: var(--muted); font-size: 13px; }
    .small { font-size: 12px; white-space: nowrap; }
    .wait { color: #f59e0b; }
  `],
})
export class TradesTableComponent {
  trades = input<Trade[]>([]);
  showNote = input(false);
  isPending(t: Trade) { return new Date(t.settleAt).getTime() > Date.now(); }
}

@Component({
  selector: 'app-portfolio',
  standalone: true,
  imports: [MoneyPipe, PctPipe, HoldingsTableComponent, TradesTableComponent, PositionsComponent],
  template: `
    <div class="row space" style="margin-bottom:16px">
      <h1>Danh mục của tôi
        @if (account.demo()) { <span class="badge-demo">🎮 Demo</span> } @else { <span class="badge-real">🏆 Thi đấu</span> }
      </h1>
      <button class="btn btn-sm" (click)="reset()">↺ Chơi lại từ đầu</button>
    </div>
    @if (account.demo()) {
      <div class="demo-note">Tài khoản <strong>demo</strong> để tập chơi: khớp lệnh <strong>mọi lúc</strong> theo giá gần nhất (kể cả tối, cuối tuần), mua xong <strong>bán được ngay</strong> (T+0), không tính vào thi đấu với AI. Phí 0,15% và thuế bán 0,1% vẫn tính như thật. Đổi về 🏆 Thi đấu ở góc trên.</div>
    }
    @if (p(); as p) {
      <div class="grid grid-4" style="margin-bottom:16px">
        <div class="card stat"><div class="label">Tổng tài sản</div><div class="value">{{ p.equity | money }}</div></div>
        <div class="card stat">
          <div class="label">Sức mua</div><div class="value">{{ p.buyingPower | money }}</div>
          @if (p.pendingCash > 0) { <div class="muted" style="font-size:12px">+ {{ p.pendingCash | money }} tiền bán chờ về (T+2)</div> }
        </div>
        <div class="card stat"><div class="label">Lãi/lỗ</div><div class="value" [class]="cls(p.pnl)">{{ p.pnl | money }}</div></div>
        <div class="card stat"><div class="label">Lợi nhuận</div><div class="value" [class]="cls(p.pnl)">{{ p.returnPercent | pct }}</div></div>
      </div>
    }
    <div class="tabs">
      <button [class.active]="tab() === 'holdings'" (click)="setTab('holdings')">📦 Đang nắm giữ @if (p(); as p) { ({{ p.holdings.length }}) }</button>
      <button [class.active]="tab() === 'positions'" (click)="setTab('positions')">🗂 Nhật ký mua/bán theo mã</button>
      <button [class.active]="tab() === 'trades'" (click)="setTab('trades')">🧾 Lịch sử lệnh ({{ trades().length }})</button>
    </div>
    @switch (tab()) {
      @case ('holdings') { @if (p(); as p) { <div class="card scroll"><app-holdings-table [holdings]="p.holdings" /></div> } }
      @case ('positions') { <app-positions kind="human" [refresh]="refresh()" /> }
      @case ('trades') { <div class="card scroll"><app-trades-table [trades]="trades()" /></div> }
    }
  `,
  styles: [`
    h1 .badge-demo, h1 .badge-real { font-size: 13px; font-weight: 600; padding: 3px 8px; border-radius: 6px; vertical-align: middle; margin-left: 8px; }
    h1 .badge-demo { background: color-mix(in srgb, #f59e0b 25%, transparent); color: #fbbf24; }
    h1 .badge-real { background: color-mix(in srgb, var(--accent) 20%, transparent); color: var(--text); }
    .demo-note { background: color-mix(in srgb, #f59e0b 10%, transparent); border: 1px solid color-mix(in srgb, #f59e0b 40%, transparent); border-radius: 8px; padding: 10px 14px; margin: -6px 0 16px; font-size: 13px; }
    .tabs { display: flex; gap: 6px; margin: 4px 0 12px; border-bottom: 1px solid var(--border); flex-wrap: wrap; }
    .tabs button { background: none; border: none; color: var(--muted); padding: 10px 14px; cursor: pointer; font-size: 14px; border-bottom: 2px solid transparent; }
    .tabs button.active { color: var(--text); border-bottom-color: var(--accent); font-weight: 600; }
  `],
})
export class PortfolioComponent {
  private api = inject(ApiService);
  account = inject(AccountService);
  p = signal<Portfolio | null>(null);
  trades = signal<Trade[]>([]);
  tab = signal<'holdings' | 'positions' | 'trades'>((localStorage.getItem('portfolioTab') as any) || 'holdings');
  refresh = signal(0);
  cls = signClass;

  setTab(t: 'holdings' | 'positions' | 'trades') {
    this.tab.set(t);
    localStorage.setItem('portfolioTab', t);
    if (t === 'trades') this.loadTrades();
    if (t === 'positions') this.refresh.update(n => n + 1);
  }

  constructor() {
    timer(0, 5000).pipe(switchMap(() => this.api.portfolio()), takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(p => this.p.set(p));
    // Đổi Thi đấu ↔ Demo: tải lại ngay
    effect(() => {
      this.account.demo();
      untracked(() => {
        this.p.set(null);
        this.api.portfolio().subscribe(p => this.p.set(p));
        this.loadTrades();
        this.refresh.update(n => n + 1);
      });
    });
  }

  loadTrades() { this.api.orders('human').subscribe(t => this.trades.set(t)); }

  reset() {
    const msg = this.account.demo()
      ? 'Xoá toàn bộ lệnh của tài khoản demo và đưa về 100 triệu? (Danh mục thi đấu và AI không bị ảnh hưởng)'
      : 'Xoá toàn bộ lệnh và đưa cả danh mục thi đấu của bạn lẫn AI về vốn ban đầu? (Tài khoản demo không bị ảnh hưởng)';
    if (!confirm(msg)) return;
    this.api.reset().subscribe(() => {
      this.api.portfolio().subscribe(p => this.p.set(p));
      this.loadTrades();
      this.refresh.update(n => n + 1);
    });
  }
}
