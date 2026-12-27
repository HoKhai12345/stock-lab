import { DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, of, switchMap, timer } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { SystemStatus } from '../../core/models';

/** Tình trạng hệ thống: DB, giá, tin, tiến trình nền, lịch AI. Tự làm mới mỗi 10 giây. */
@Component({
  selector: 'app-system',
  standalone: true,
  imports: [DatePipe, RouterLink],
  template: `
    <div class="row space wrap">
      <h1>🩺 Tình trạng hệ thống</h1>
      @if (s(); as s) {
        <span class="muted">Giờ VN {{ s.timeVn | date:'HH:mm:ss dd/MM/yyyy' }} · {{ s.session }} · máy chủ chạy từ {{ s.startedAt | date:'HH:mm dd/MM' }}</span>
      }
    </div>

    @if (down()) {
      <div class="alert error">❌ Không kết nối được backend (http://localhost:5193). Kiểm tra cửa sổ watchdog hoặc chạy lại <code>scripts\\start-stockai.ps1</code>.</div>
    }

    @if (s(); as s) {
      <div class="overall" [class]="'overall ' + s.overall">
        {{ s.overall === 'ok' ? '✅ Mọi thứ đang chạy bình thường' : s.overall === 'warn' ? '⚠️ Có mục cần chú ý' : '❌ Có lỗi' }}
        @if (!s.enforceSessionHours) { <span class="test">CHẾ ĐỘ THỬ: đang tắt kiểm tra giờ giao dịch</span> }
      </div>

      <div class="card">
        <h2>Thành phần</h2>
        <table class="tbl">
          <tbody>
            @for (c of s.checks; track c.key) {
              <tr>
                <td class="lv">{{ icon(c.level) }}</td>
                <td><strong>{{ c.name }}</strong></td>
                <td class="muted">{{ c.detail }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <div class="card">
        <h2>AI của bạn</h2>
        <table class="tbl">
          <thead><tr><th>AI</th><th>Trạng thái</th><th>Tự chơi</th><th>Lượt gần nhất</th><th>Lượt kế tiếp</th><th>Hôm nay</th><th>Ghi chú</th></tr></thead>
          <tbody>
            @for (b of s.bots; track b.id) {
              <tr>
                <td><a [routerLink]="['/ai-manager']" [queryParams]="{ bot: b.id }"><strong>{{ b.name }}</strong></a><div class="muted small">{{ b.provider }} · {{ b.model }}</div></td>
                <td>
                  @if (!b.active) { <span class="c-down">Tắt</span><div class="muted small">{{ b.disabledReason }}</div> }
                  @else if (b.pausedUntil) { <span class="c-down">⛔ Cầu dao ngắt</span><div class="muted small">{{ b.pauseReason }}</div> }
                  @else { <span class="c-up">Sẵn sàng</span> }
                </td>
                <td>{{ b.autoTrade ? 'Bật' : 'Tắt' }}</td>
                <td>{{ b.lastRunAt ? (b.lastRunAt | date:'HH:mm dd/MM') : '—' }}</td>
                <td>{{ b.nextRunAt ? (b.nextRunAt | date:'HH:mm dd/MM') : '—' }}</td>
                <td>{{ b.runsToday }} lượt @if (b.errorsToday) { · <span class="c-down">{{ b.errorsToday }} lỗi</span> }</td>
                <td class="muted small err" [title]="b.lastError ?? ''">{{ b.lastError }}</td>
              </tr>
            }
          </tbody>
        </table>
        <div class="muted small hint">Lượt kế tiếp tính theo lịch trong Cấu hình AI (giờ VN, chỉ ngày giao dịch). Máy phải bật và backend đang chạy thì AI mới tự chơi.</div>
      </div>
    }
  `,
  styles: [`
    .overall { padding: 14px 16px; border-radius: 10px; margin: 8px 0 16px; font-weight: 600; background: var(--panel); border: 1px solid var(--border); }
    .overall.ok { border-color: #22c55e; } .overall.warn { border-color: #f59e0b; } .overall.error { border-color: #ef4444; }
    .test { margin-left: 12px; font-size: 12px; color: #f59e0b; }
    .card { margin-bottom: 16px; }
    .lv { width: 28px; }
    .small { font-size: 12px; }
    .err { max-width: 320px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .hint { margin-top: 8px; }
  `],
})
export class SystemComponent {
  private api = inject(ApiService);
  s = signal<SystemStatus | null>(null);
  down = signal(false);

  constructor() {
    timer(0, 10000).pipe(
      switchMap(() => this.api.systemStatus().pipe(catchError(() => of(null)))),
      takeUntilDestroyed(inject(DestroyRef)),
    ).subscribe(s => { this.down.set(!s); if (s) this.s.set(s); });
  }

  icon(l: string) { return l === 'ok' ? '✅' : l === 'warn' ? '⚠️' : '❌'; }
}
