import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuditEntry, AuthApi, errorText } from '../core/auth-api';

const LABEL: Record<string, string | undefined> = {
  'user.create': '＋ Tạo tài khoản', 'user.update': '✏️ Sửa', 'user.lock': '🔒 Khoá', 'user.unlock': '🔓 Mở khoá',
  'user.reset-password': '🔑 Đặt lại mật khẩu', 'user.delete': '🗑️ Xoá', 'password.change': '🔐 Tự đổi mật khẩu',
};

@Component({
  selector: 'auth-audit',
  standalone: true,
  imports: [DatePipe, RouterLink],
  template: `
    <div class="head"><h2>📜 Nhật ký quản trị</h2><a class="btn btn-sm" routerLink="../users">← Tài khoản</a></div>
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    <div class="card scroll">
      <table class="tbl">
        <thead><tr><th>Thời điểm</th><th>Người thao tác</th><th>Hành động</th><th>Tài khoản</th><th>Chi tiết</th><th>IP</th></tr></thead>
        <tbody>
          @for (a of rows(); track a.id) {
            <tr>
              <td class="small">{{ a.at | date: 'dd/MM/yyyy HH:mm:ss' }}</td>
              <td><strong>{{ a.actor }}</strong></td>
              <td>{{ label[a.action] ?? a.action }}</td>
              <td>{{ a.target || '—' }}</td>
              <td class="small">{{ a.detail }}</td>
              <td class="small muted">{{ a.ip }}</td>
            </tr>
          } @empty { <tr><td colspan="6" class="empty">Chưa có thao tác nào.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
  styles: [`.head { display: flex; justify-content: space-between; align-items: center; } .small { font-size: 12px; }`],
})
export class AuditComponent {
  private api = inject(AuthApi);
  label = LABEL;
  rows = signal<AuditEntry[]>([]);
  error = signal('');
  constructor() { this.api.audit().subscribe({ next: r => this.rows.set(r), error: e => this.error.set(errorText(e)) }); }
}
