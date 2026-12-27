import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { switchMap, timer } from 'rxjs';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { AccountService } from '../core/account.service';
import { MarketIndex } from '../core/models';
import { PctPipe, signClass } from '../shared/format';
import { NotificationBellComponent } from './notification-bell.component';

@Component({
  selector: 'app-shell',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, PctPipe, NotificationBellComponent],
  template: `
    <div class="layout">
      <aside class="sidebar">
        <div class="logo">📈 Stock<span>AI</span></div>
        <nav>
          <a routerLink="/market" routerLinkActive="active">📊 Bảng giá</a>
          <a routerLink="/overview" routerLinkActive="active">🌡️ Tổng quan &amp; khuyến nghị</a>
          <a routerLink="/real" routerLinkActive="active">📘 Danh mục thật</a>
          <a routerLink="/portfolio" routerLinkActive="active">💼 Danh mục của tôi</a>
          <a routerLink="/ai-arena" routerLinkActive="active">🤖 AI Arena</a>
          @if (auth.isAdmin()) { <a routerLink="/ai-manager" routerLinkActive="active">🧭 Quản lý AI</a> }
          <a routerLink="/ai-chat" routerLinkActive="active">💬 Chat với AI</a>
          <a routerLink="/history" routerLinkActive="active">📒 Sổ phiên</a>
          <a routerLink="/orders" routerLinkActive="active">🧾 Sổ lệnh &amp; cảnh báo</a>
          <a routerLink="/backtest" routerLinkActive="active">🧪 Backtest</a>
          <a routerLink="/news" routerLinkActive="active">📰 Tin tức</a>
          @if (auth.isAdmin()) {
            <a routerLink="/system" routerLinkActive="active">🩺 Tình trạng hệ thống</a>
            <a routerLink="/account/users" routerLinkActive="active">👥 Tài khoản &amp; phân quyền</a>
          }
          <a routerLink="/account" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }">👤 Hồ sơ của tôi</a>
        </nav>
        <div class="note muted">Giá từ VPS/DNSE (có thể trễ) — giao dịch bằng tiền ảo, không phải lệnh thật.</div>
      </aside>

      <div class="main">
        <header class="topbar">
          @if (index(); as i) {
            <div class="row index">
              <strong>{{ i.name }}</strong>
              <span [class]="cls(i.change)">{{ i.value.toFixed(2) }}</span>
              <span [class]="cls(i.change)">{{ i.change > 0 ? '+' : '' }}{{ i.change.toFixed(2) }} ({{ i.changePercent | pct }})</span>
              <span class="c-up">▲ {{ i.advancers }}</span>
              <span class="c-ref">■ {{ i.unchanged }}</span>
              <span class="c-down">▼ {{ i.decliners }}</span>
            </div>
          } @else { <div></div> }
          <div class="row">
            <div class="acct" title="Thi đấu: theo giờ sàn, T+2, so tài với AI. Demo: tài khoản tập chơi riêng, khớp lệnh mọi lúc, mua xong bán được ngay.">
              <button [class.on]="!account.demo()" (click)="account.set(false)">🏆 Thi đấu</button>
              <button class="demo" [class.on]="account.demo()" (click)="account.set(true)">🎮 Demo</button>
            </div>
            <app-notification-bell />
            <a class="muted who" routerLink="/account" title="Hồ sơ của tôi">Xin chào, <strong>{{ auth.user()?.fullName }}</strong>
              <span class="role" [class]="'role r-' + auth.role()">{{ roleLabel[auth.role()] }}</span></a>
            <button class="btn btn-sm" (click)="auth.logout()">Đăng xuất</button>
          </div>
        </header>
        <main class="content"><router-outlet /></main>
      </div>
    </div>
  `,
  styles: [`
    .layout { display: flex; min-height: 100vh; }
    .sidebar { width: 220px; background: var(--panel); border-right: 1px solid var(--border); padding: 16px; display: flex; flex-direction: column; position: sticky; top: 0; height: 100vh; }
    .logo { font-size: 20px; font-weight: 700; margin-bottom: 24px; }
    .logo span { color: var(--accent-2); }
    nav { display: flex; flex-direction: column; gap: 4px; }
    nav a { color: var(--text); padding: 10px 12px; border-radius: 8px; }
    nav a:hover { background: var(--panel-2); }
    nav a.active { background: color-mix(in srgb, var(--accent) 20%, transparent); color: #fff; }
    .note { margin-top: auto; font-size: 12px; }
    .main { flex: 1; min-width: 0; display: flex; flex-direction: column; }
    .topbar { display: flex; justify-content: space-between; align-items: center; padding: 12px 24px; border-bottom: 1px solid var(--border); background: var(--panel); position: sticky; top: 0; z-index: 10; }
    .index { font-variant-numeric: tabular-nums; }
    .acct { display: inline-flex; border: 1px solid var(--border); border-radius: 8px; overflow: hidden; }
    .acct button { background: transparent; border: 0; color: var(--muted); padding: 5px 10px; font-size: 13px; cursor: pointer; white-space: nowrap; }
    .acct button.on { background: color-mix(in srgb, var(--accent) 25%, transparent); color: #fff; font-weight: 600; }
    .acct button.demo.on { background: color-mix(in srgb, #f59e0b 30%, transparent); }
    .content { padding: 24px; }
    .who { text-decoration: none; display: inline-flex; gap: 6px; align-items: center; }
    .role { font-size: 11px; padding: 1px 7px; border-radius: 99px; border: 1px solid var(--border); }
    .r-SuperAdmin { color: #f59e0b; border-color: #f59e0b; }
    .r-Admin { color: var(--accent-2); border-color: var(--accent-2); }
    @media (max-width: 800px) { .sidebar { display: none; } }
  `],
})
export class ShellComponent {
  auth = inject(AuthService);
  account = inject(AccountService);
  private api = inject(ApiService);
  index = signal<MarketIndex | null>(null);
  cls = signClass;
  roleLabel: Record<string, string> = { SuperAdmin: 'Super Admin', Admin: 'Admin', User: 'User' };

  constructor() {
    timer(0, 3000).pipe(switchMap(() => this.api.index()), takeUntilDestroyed(inject(DestroyRef)))
      .subscribe({ next: i => this.index.set(i), error: () => {} });
  }
}
