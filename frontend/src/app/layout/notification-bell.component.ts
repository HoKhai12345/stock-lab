import { DatePipe } from '@angular/common';
import { Component, DestroyRef, HostListener, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { catchError, of, switchMap, timer } from 'rxjs';
import { ApiService } from '../core/api.service';
import { AppNotification } from '../core/models';

/** Chuông thông báo: khớp lệnh chờ, cảnh báo giá, cầu dao AI, chốt sổ cuối ngày. Cập nhật mỗi 15 giây. */
@Component({
  selector: 'app-notification-bell',
  standalone: true,
  imports: [DatePipe],
  template: `
    <div class="bell-wrap">
      <button class="bell btn btn-sm" (click)="toggle($event)" title="Thông báo">
        🔔 @if (unread() > 0) { <span class="badge">{{ unread() > 99 ? '99+' : unread() }}</span> }
      </button>
      @if (open()) {
        <div class="panel" (click)="$event.stopPropagation()">
          <div class="head">
            <strong>Thông báo</strong>
            @if (unread() > 0) { <button class="link" (click)="readAll()">Đánh dấu đã đọc hết</button> }
          </div>
          @for (n of items(); track n.id) {
            <div class="item" [class.unread]="!n.read" (click)="go(n)">
              <div class="title">{{ n.title }}</div>
              @if (n.body) { <div class="body muted">{{ n.body }}</div> }
              <div class="time muted">{{ n.createdAt | date: 'HH:mm dd/MM' }} · {{ kindText(n.kind) }}</div>
            </div>
          } @empty {
            <div class="empty muted">Chưa có thông báo. Đặt cảnh báo giá ở trang cổ phiếu, hoặc đặt lệnh LO/ATO/ATC — khi khớp sẽ báo ở đây.</div>
          }
        </div>
      }
    </div>
  `,
  styles: [`
    .bell-wrap { position: relative; }
    .bell { position: relative; font-size: 15px; }
    .badge { position: absolute; top: -6px; right: -8px; background: var(--down, #ef4444); color: #fff; border-radius: 10px; font-size: 11px; padding: 1px 6px; font-weight: 700; }
    .panel { position: absolute; right: 0; top: 38px; width: 400px; max-height: 70vh; overflow: auto; background: var(--panel); border: 1px solid var(--border); border-radius: 10px; box-shadow: 0 10px 30px rgba(0,0,0,.4); z-index: 50; }
    .head { display: flex; justify-content: space-between; align-items: center; padding: 10px 14px; border-bottom: 1px solid var(--border); position: sticky; top: 0; background: var(--panel); }
    .link { background: none; border: none; color: var(--accent-2); cursor: pointer; font-size: 12px; }
    .item { padding: 10px 14px; border-bottom: 1px solid var(--border); cursor: pointer; }
    .item:hover { background: var(--panel-2); }
    .item.unread { border-left: 3px solid var(--accent-2); }
    .title { font-weight: 600; font-size: 13px; }
    .body { font-size: 12px; margin-top: 2px; }
    .time { font-size: 11px; margin-top: 4px; }
    .empty { padding: 16px; font-size: 13px; }
  `],
})
export class NotificationBellComponent {
  private api = inject(ApiService);
  private router = inject(Router);
  items = signal<AppNotification[]>([]);
  unread = signal(0);
  open = signal(false);

  constructor() {
    timer(0, 15000).pipe(
      switchMap(() => this.api.notifications(40).pipe(catchError(() => of(null)))),
      takeUntilDestroyed(inject(DestroyRef)),
    ).subscribe(r => {
      if (!r) return;
      this.items.set(r.items);
      this.unread.set(r.unread);
    });
  }

  @HostListener('document:click') close() { this.open.set(false); }

  toggle(e: Event) { e.stopPropagation(); this.open.update(v => !v); }

  kindText(k: string) {
    return ({ alert: 'Cảnh báo giá', order: 'Lệnh', ai: 'AI', breaker: 'Cầu dao AI', system: 'Hệ thống' } as Record<string, string>)[k] ?? k;
  }

  go(n: AppNotification) {
    if (!n.read) {
      this.api.readNotification(n.id).subscribe();
      this.items.update(l => l.map(x => x.id === n.id ? { ...x, read: true } : x));
      this.unread.update(u => Math.max(0, u - 1));
    }
    this.open.set(false);
    if (n.link) this.router.navigateByUrl(n.link);
  }

  readAll() {
    this.api.readAllNotifications().subscribe(() => {
      this.items.update(l => l.map(x => ({ ...x, read: true })));
      this.unread.set(0);
    });
  }
}
