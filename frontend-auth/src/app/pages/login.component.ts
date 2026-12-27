import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthApi, errorText } from '../core/auth-api';
import { writeSession } from '../core/session';

/** Trang đăng nhập (microfrontend auth). Không có đăng ký công khai: tài khoản do quản trị viên cấp. */
@Component({
  selector: 'auth-login',
  standalone: true,
  imports: [FormsModule],
  template: `
    <div class="auth-wrap">
      <form class="card auth-card" (ngSubmit)="submit()">
        <div class="brand">📈 Stock<span>AI</span></div>
        <div class="sub">Xem chứng khoán, giao dịch demo và thi đấu với AI</div>
        @if (error()) { <div class="alert error">{{ error() }}</div> }
        <label class="field"><span>Tên đăng nhập hoặc email</span>
          <input class="input" name="username" [(ngModel)]="username" required autocomplete="username" autofocus />
        </label>
        <label class="field"><span>Mật khẩu</span>
          <div class="pw">
            <input class="input" [type]="show() ? 'text' : 'password'" name="password" [(ngModel)]="password" required autocomplete="current-password" />
            <button type="button" class="eye" (click)="show.set(!show())" [title]="show() ? 'Ẩn' : 'Hiện'">{{ show() ? '🙈' : '👁️' }}</button>
          </div>
        </label>
        <button class="btn btn-primary" [disabled]="loading()">{{ loading() ? 'Đang đăng nhập…' : 'Đăng nhập' }}</button>
        <div class="foot">Chưa có tài khoản? Liên hệ quản trị viên để được cấp.</div>
      </form>
    </div>
  `,
  styles: [`
    .auth-wrap { min-height: 100vh; display: grid; place-items: center; padding: 24px;
      background: radial-gradient(circle at 20% 20%, #1e2a4a 0, transparent 40%), radial-gradient(circle at 80% 80%, #2a1e4a 0, transparent 40%), var(--bg); }
    .auth-card { width: 100%; max-width: 400px; }
    .brand { font-size: 26px; font-weight: 700; margin-bottom: 4px; }
    .brand span { color: var(--accent-2); }
    .sub { color: var(--muted); margin-bottom: 20px; }
    .btn { width: 100%; padding: 11px; margin-top: 4px; }
    .foot { margin-top: 16px; text-align: center; color: var(--muted); font-size: 13px; }
    .pw { position: relative; }
    .pw .input { width: 100%; padding-right: 40px; }
    .eye { position: absolute; right: 6px; top: 50%; transform: translateY(-50%); background: none; border: 0; cursor: pointer; font-size: 15px; }
  `],
})
export class LoginComponent {
  private api = inject(AuthApi);
  private router = inject(Router);
  username = '';
  password = '';
  loading = signal(false);
  error = signal('');
  show = signal(false);

  submit() {
    if (!this.username || !this.password) { this.error.set('Vui lòng nhập đầy đủ thông tin.'); return; }
    this.loading.set(true);
    this.error.set('');
    this.api.login(this.username, this.password).subscribe({
      next: s => { writeSession(s); this.router.navigateByUrl('/market'); },
      error: e => { this.error.set(errorText(e)); this.loading.set(false); },
    });
  }
}
