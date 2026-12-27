import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthApi, errorText } from '../core/auth-api';
import { ROLE_LABEL, isAdmin, patchSessionUser, readSession, writeSession } from '../core/session';

@Component({
  selector: 'auth-profile',
  standalone: true,
  imports: [FormsModule, RouterLink],
  template: `
    <h2>👤 Hồ sơ của tôi</h2>
    <div class="grid grid-2">
      <form class="card" (ngSubmit)="saveProfile()">
        <h3>Thông tin</h3>
        <div class="kv"><span class="muted">Tên đăng nhập</span><strong>{{ user?.username }}</strong></div>
        <div class="kv"><span class="muted">Quyền</span>
          <span class="role" [class]="'role r-' + user?.role">{{ user ? roleLabel[user.role] : '' }}</span></div>
        @if (profileMsg()) { <div class="alert" [class.ok]="profileOk()" [class.error]="!profileOk()">{{ profileMsg() }}</div> }
        <label class="field"><span>Họ tên</span><input class="input" name="fullName" [(ngModel)]="fullName" required maxlength="100" /></label>
        <label class="field"><span>Email</span><input class="input" type="email" name="email" [(ngModel)]="email" required maxlength="200" /></label>
        <button class="btn btn-primary" [disabled]="busy()">Lưu thông tin</button>
        @if (admin) {
          <p class="muted hint">Bạn là quản trị viên: <a routerLink="users">quản lý tài khoản &amp; phân quyền</a> · <a routerLink="audit">nhật ký thao tác</a></p>
        }
      </form>

      <form class="card" (ngSubmit)="changePassword()">
        <h3>Đổi mật khẩu</h3>
        <p class="muted hint">Đổi xong, các thiết bị khác đang đăng nhập sẽ bị đăng xuất.</p>
        @if (pwMsg()) { <div class="alert" [class.ok]="pwOk()" [class.error]="!pwOk()">{{ pwMsg() }}</div> }
        <label class="field"><span>Mật khẩu hiện tại</span>
          <input class="input" type="password" name="cur" [(ngModel)]="current" required autocomplete="current-password" /></label>
        <label class="field"><span>Mật khẩu mới (≥ 8 ký tự, có chữ và số)</span>
          <input class="input" type="password" name="next" [(ngModel)]="next" required autocomplete="new-password" /></label>
        <label class="field"><span>Nhập lại mật khẩu mới</span>
          <input class="input" type="password" name="confirm" [(ngModel)]="confirm" required autocomplete="new-password" /></label>
        <button class="btn btn-primary" [disabled]="busy()">Đổi mật khẩu</button>
      </form>
    </div>
  `,
  styles: [`
    h3 { margin-top: 0; }
    .kv { display: flex; justify-content: space-between; padding: 6px 0; border-bottom: 1px dashed var(--border); margin-bottom: 8px; }
    .hint { font-size: 13px; margin-top: 12px; }
    .role { font-size: 12px; padding: 1px 8px; border-radius: 99px; border: 1px solid var(--border); }
    .r-SuperAdmin { color: #f59e0b; border-color: #f59e0b; }
    .r-Admin { color: var(--accent-2); border-color: var(--accent-2); }
    @media (max-width: 900px) { .grid-2 { grid-template-columns: 1fr; } }
  `],
})
export class ProfileComponent {
  private api = inject(AuthApi);
  roleLabel = ROLE_LABEL;
  user = readSession()?.user;
  admin = isAdmin(this.user?.role);
  fullName = this.user?.fullName ?? '';
  email = this.user?.email ?? '';
  current = '';
  next = '';
  confirm = '';
  busy = signal(false);
  profileMsg = signal('');
  profileOk = signal(false);
  pwMsg = signal('');
  pwOk = signal(false);

  constructor() {
    // Lấy bản mới nhất từ service (email/tên có thể vừa được Admin sửa)
    this.api.me().subscribe({
      next: u => { this.user = u; this.fullName = u.fullName; this.email = u.email; this.admin = isAdmin(u.role); },
      error: () => {},
    });
  }

  saveProfile() {
    this.busy.set(true);
    this.api.updateProfile({ fullName: this.fullName, email: this.email }).subscribe({
      next: u => { this.user = u; patchSessionUser(u); this.profileOk.set(true); this.profileMsg.set('Đã lưu.'); this.busy.set(false); },
      error: e => { this.profileOk.set(false); this.profileMsg.set(errorText(e)); this.busy.set(false); },
    });
  }

  changePassword() {
    if (this.next !== this.confirm) { this.pwOk.set(false); this.pwMsg.set('Hai lần nhập mật khẩu mới không khớp.'); return; }
    this.busy.set(true);
    this.api.changePassword(this.current, this.next).subscribe({
      next: s => {
        writeSession(s); // token mới (token cũ đã hết hiệu lực)
        this.current = this.next = this.confirm = '';
        this.pwOk.set(true); this.pwMsg.set('Đã đổi mật khẩu.'); this.busy.set(false);
      },
      error: e => { this.pwOk.set(false); this.pwMsg.set(errorText(e)); this.busy.set(false); },
    });
  }
}
