import { Injectable, NgZone, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { AuthResponse, User } from './models';

/**
 * Phiên đăng nhập của shell. Đăng nhập / hồ sơ / quản lý tài khoản nằm ở microfrontend "auth";
 * hai bên trao đổi qua một hợp đồng nhỏ, không chia sẻ code:
 *  - localStorage['stockai.auth'] = AuthResponse (token + user)
 *  - sự kiện window 'stockai:session' (detail = AuthResponse | null) mỗi khi phiên đổi
 * Tab khác đăng nhập/đăng xuất → sự kiện 'storage' → tab này cập nhật theo.
 */
export const SESSION_KEY = 'stockai.auth';
export const SESSION_EVENT = 'stockai:session';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private router = inject(Router);
  private zone = inject(NgZone);
  private session = signal<AuthResponse | null>(this.load());

  readonly user = computed<User | null>(() => this.session()?.user ?? null);
  readonly isLoggedIn = computed(() => !!this.session());
  readonly role = computed(() => this.user()?.role ?? 'User');
  readonly isAdmin = computed(() => this.role() === 'Admin' || this.role() === 'SuperAdmin');
  readonly isSuperAdmin = computed(() => this.role() === 'SuperAdmin');

  constructor() {
    const sync = () => this.zone.run(() => {
      const before = this.session();
      const now = this.load();
      this.session.set(now);
      if (before && !now) this.router.navigateByUrl('/login');
    });
    window.addEventListener(SESSION_EVENT, sync);
    window.addEventListener('storage', e => { if (e.key === SESSION_KEY || e.key === null) sync(); });
  }

  get token(): string | null { return this.session()?.token ?? null; }

  logout() {
    localStorage.removeItem(SESSION_KEY);
    this.session.set(null);
    window.dispatchEvent(new CustomEvent(SESSION_EVENT, { detail: null }));
    this.router.navigateByUrl('/login');
  }

  private load(): AuthResponse | null {
    try {
      const raw = localStorage.getItem(SESSION_KEY);
      if (!raw) return null;
      const s = JSON.parse(raw) as AuthResponse;
      return new Date(s.expiresAt) > new Date() && s.user?.role ? s : null; // phiên kiểu cũ (chưa có role) → đăng nhập lại
    } catch { return null; }
  }
}
