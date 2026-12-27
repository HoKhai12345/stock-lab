import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AdminUser, AuthApi, errorText } from '../core/auth-api';
import { ROLE_LABEL, Role, readSession } from '../core/session';

type Dialog =
  | { kind: 'create' }
  | { kind: 'edit'; user: AdminUser }
  | { kind: 'reset'; user: AdminUser }
  | { kind: 'delete'; user: AdminUser };

/**
 * Quản lý tài khoản & phân quyền.
 * SuperAdmin: quản lý Admin + User, cấp/thu quyền Admin. Admin: chỉ quản lý User.
 * Nút nào không được phép thì service trả canManage=false và giao diện ẩn đi (service vẫn kiểm tra lại).
 */
@Component({
  selector: 'auth-users',
  standalone: true,
  imports: [FormsModule, DatePipe, RouterLink],
  template: `
    <div class="head">
      <div>
        <h2>👥 Tài khoản &amp; phân quyền</h2>
        <p class="muted">Không có đăng ký công khai: tài khoản mới do quản trị viên tạo ở đây.
          @if (superAdmin) { Bạn là <strong>Super Admin</strong>: quản lý được cả Admin. } @else { Admin quản lý được tài khoản quyền User. }</p>
      </div>
      <div class="actions">
        <a class="btn btn-sm" routerLink="../audit">📜 Nhật ký</a>
        <button class="btn btn-primary" (click)="open({ kind: 'create' })">＋ Tạo tài khoản</button>
      </div>
    </div>

    <div class="stats">
      <div class="card stat"><span class="muted">Tổng</span><strong>{{ users().length }}</strong></div>
      <div class="card stat"><span class="muted">Admin</span><strong>{{ count('Admin') + count('SuperAdmin') }}</strong></div>
      <div class="card stat"><span class="muted">User</span><strong>{{ count('User') }}</strong></div>
      <div class="card stat"><span class="muted">Đang khoá</span><strong class="c-down">{{ lockedCount() }}</strong></div>
    </div>

    <div class="card">
      <div class="toolbar">
        <input class="input" placeholder="🔎 Tìm theo tên đăng nhập, email, họ tên…" [(ngModel)]="q" (ngModelChange)="search()" />
        <select class="input role-filter" [(ngModel)]="roleFilter">
          <option value="">Mọi quyền</option>
          <option value="SuperAdmin">Super Admin</option>
          <option value="Admin">Admin</option>
          <option value="User">User</option>
        </select>
      </div>
      @if (msg()) { <div class="alert" [class.ok]="msgOk()" [class.error]="!msgOk()">{{ msg() }}</div> }
      <div class="scroll">
        <table class="tbl">
          <thead><tr><th>Tài khoản</th><th>Quyền</th><th>Trạng thái</th><th>Tạo lúc</th><th>Đăng nhập gần nhất</th><th></th></tr></thead>
          <tbody>
            @for (u of filtered(); track u.id) {
              <tr [class.me]="u.id === meId" [class.locked]="u.isLocked">
                <td><strong>{{ u.username }}</strong>@if (u.id === meId) { <span class="muted"> (bạn)</span> }<div class="muted small">{{ u.fullName }} · {{ u.email }}</div></td>
                <td><span class="role" [class]="'role r-' + u.role">{{ roleLabel[u.role] }}</span></td>
                <td>@if (u.isLocked) { <span class="badge down">🔒 Khoá</span> } @else { <span class="badge up">Hoạt động</span> }</td>
                <td class="small">{{ u.createdAt | date: 'dd/MM/yyyy' }}</td>
                <td class="small">{{ u.lastLoginAt ? (u.lastLoginAt | date: 'dd/MM/yyyy HH:mm') : '—' }}</td>
                <td class="ops">
                  @if (u.canManage) {
                    <button class="btn btn-sm" (click)="open({ kind: 'edit', user: u })" title="Sửa thông tin / quyền">✏️</button>
                    <button class="btn btn-sm" (click)="open({ kind: 'reset', user: u })" title="Đặt lại mật khẩu">🔑</button>
                    <button class="btn btn-sm" (click)="toggleLock(u)" [title]="u.isLocked ? 'Mở khoá' : 'Khoá (đăng xuất ngay)'">{{ u.isLocked ? '🔓' : '🔒' }}</button>
                    <button class="btn btn-sm danger" (click)="open({ kind: 'delete', user: u })" title="Xoá tài khoản và dữ liệu">🗑️</button>
                  } @else { <span class="muted small">—</span> }
                </td>
              </tr>
            } @empty { <tr><td colspan="6" class="empty">Không có tài khoản phù hợp.</td></tr> }
          </tbody>
        </table>
      </div>
    </div>

    @if (dialog(); as d) {
      <div class="backdrop" (click)="close()">
        <form class="card modal" (click)="$event.stopPropagation()" (ngSubmit)="submit(d)">
          @switch (d.kind) {
            @case ('create') {
              <h3>Tạo tài khoản</h3>
              <label class="field"><span>Tên đăng nhập (3–32 ký tự: chữ, số, _ . -)</span><input class="input" name="u" [(ngModel)]="f.username" required autocomplete="off" /></label>
              <label class="field"><span>Email</span><input class="input" type="email" name="e" [(ngModel)]="f.email" required autocomplete="off" /></label>
              <label class="field"><span>Họ tên</span><input class="input" name="n" [(ngModel)]="f.fullName" /></label>
              <label class="field"><span>Mật khẩu ban đầu (≥ 8 ký tự, có chữ và số)</span>
                <div class="pw-row"><input class="input" name="p" [(ngModel)]="f.password" required autocomplete="new-password" />
                  <button type="button" class="btn btn-sm" (click)="f.password = randomPassword()">🎲 Tạo ngẫu nhiên</button></div></label>
              <label class="field"><span>Quyền</span>
                <select class="input" name="r" [(ngModel)]="f.role">@for (r of assignable; track r) { <option [value]="r">{{ roleLabel[r] }}</option> }</select></label>
            }
            @case ('edit') {
              <h3>Sửa tài khoản {{ d.user.username }}</h3>
              <label class="field"><span>Email</span><input class="input" type="email" name="e" [(ngModel)]="f.email" required /></label>
              <label class="field"><span>Họ tên</span><input class="input" name="n" [(ngModel)]="f.fullName" required /></label>
              <label class="field"><span>Quyền</span>
                <select class="input" name="r" [(ngModel)]="f.role" [disabled]="!superAdmin">@for (r of assignable; track r) { <option [value]="r">{{ roleLabel[r] }}</option> }</select></label>
              @if (!superAdmin) { <p class="muted small">Chỉ Super Admin cấp/thu quyền Admin.</p> }
              @if (superAdmin && f.role !== d.user.role) { <p class="muted small">Đổi quyền: tài khoản này sẽ phải đăng nhập lại.</p> }
            }
            @case ('reset') {
              <h3>Đặt lại mật khẩu cho {{ d.user.username }}</h3>
              <p class="muted small">Tài khoản sẽ bị đăng xuất khỏi mọi thiết bị. Gửi mật khẩu mới cho họ qua kênh riêng.</p>
              <label class="field"><span>Mật khẩu mới</span>
                <div class="pw-row"><input class="input" name="p" [(ngModel)]="f.password" required autocomplete="new-password" />
                  <button type="button" class="btn btn-sm" (click)="f.password = randomPassword()">🎲 Tạo ngẫu nhiên</button></div></label>
            }
            @case ('delete') {
              <h3>Xoá tài khoản {{ d.user.username }}?</h3>
              <div class="alert error">Xoá vĩnh viễn tài khoản cùng toàn bộ dữ liệu: danh mục, lệnh, AI, sổ phiên, danh mục thật, cảnh báo, chat. <strong>Không hoàn tác được.</strong>
                Muốn tạm chặn thì dùng 🔒 Khoá.</div>
              <label class="field"><span>Gõ <strong>{{ d.user.username }}</strong> để xác nhận</span><input class="input" name="c" [(ngModel)]="f.confirm" autocomplete="off" /></label>
            }
          }
          @if (dialogError()) { <div class="alert error">{{ dialogError() }}</div> }
          <div class="modal-actions">
            <button type="button" class="btn" (click)="close()">Huỷ</button>
            <button class="btn" [class.btn-primary]="d.kind !== 'delete'" [class.danger]="d.kind === 'delete'"
              [disabled]="busy() || (d.kind === 'delete' && f.confirm !== d.user.username)">
              {{ busy() ? 'Đang xử lý…' : d.kind === 'create' ? 'Tạo' : d.kind === 'delete' ? 'Xoá vĩnh viễn' : 'Lưu' }}
            </button>
          </div>
        </form>
      </div>
    }
  `,
  styles: [`
    .head { display: flex; justify-content: space-between; align-items: flex-start; gap: 16px; flex-wrap: wrap; }
    .head h2 { margin: 0 0 4px; }
    .actions { display: flex; gap: 8px; align-items: center; }
    .stats { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; margin: 16px 0; }
    .stat { display: flex; flex-direction: column; gap: 4px; padding: 12px 16px; }
    .stat strong { font-size: 22px; }
    .toolbar { display: flex; gap: 8px; margin-bottom: 12px; }
    .toolbar .input:first-child { flex: 1; }
    .role-filter { width: 160px; }
    .small { font-size: 12px; }
    .role { font-size: 12px; padding: 1px 8px; border-radius: 99px; border: 1px solid var(--border); white-space: nowrap; }
    .r-SuperAdmin { color: #f59e0b; border-color: #f59e0b; }
    .r-Admin { color: var(--accent-2); border-color: var(--accent-2); }
    tr.me td { background: color-mix(in srgb, var(--accent-2) 7%, transparent); }
    tr.locked td { opacity: .65; }
    .ops { white-space: nowrap; text-align: right; }
    .ops .btn { margin-left: 4px; }
    .danger { color: var(--down); border-color: color-mix(in srgb, var(--down) 50%, transparent); }
    .backdrop { position: fixed; inset: 0; background: rgba(0,0,0,.55); display: grid; place-items: center; z-index: 50; padding: 16px; }
    .modal { width: 100%; max-width: 460px; }
    .modal h3 { margin-top: 0; }
    .modal .field .input { width: 100%; }
    .pw-row { display: flex; gap: 8px; }
    .pw-row .input { flex: 1; font-family: ui-monospace, monospace; }
    .modal-actions { display: flex; justify-content: flex-end; gap: 8px; margin-top: 8px; }
    @media (max-width: 800px) { .stats { grid-template-columns: repeat(2, 1fr); } }
  `],
})
export class UsersComponent {
  private api = inject(AuthApi);
  roleLabel = ROLE_LABEL;
  meId = readSession()?.user.id ?? 0;
  superAdmin = readSession()?.user.role === 'SuperAdmin';
  assignable: Role[] = this.superAdmin ? ['User', 'Admin'] : ['User'];

  users = signal<AdminUser[]>([]);
  q = '';
  roleFilter = '';
  msg = signal('');
  msgOk = signal(true);
  dialog = signal<Dialog | null>(null);
  dialogError = signal('');
  busy = signal(false);
  f = { username: '', email: '', fullName: '', password: '', role: 'User' as Role, confirm: '' };

  lockedCount = computed(() => this.users().filter(u => u.isLocked).length);
  private timer?: ReturnType<typeof setTimeout>;

  constructor() { this.load(); }

  filtered() { return this.roleFilter ? this.users().filter(u => u.role === this.roleFilter) : this.users(); }
  count(r: Role) { return this.users().filter(u => u.role === r).length; }

  load() {
    this.api.users(this.q.trim()).subscribe({
      next: u => this.users.set(u),
      error: e => { this.msgOk.set(false); this.msg.set(errorText(e)); },
    });
  }

  search() { clearTimeout(this.timer); this.timer = setTimeout(() => this.load(), 250); }

  open(d: Dialog) {
    this.dialogError.set('');
    if (d.kind === 'create') this.f = { username: '', email: '', fullName: '', password: this.randomPassword(), role: 'User', confirm: '' };
    else this.f = { username: d.user.username, email: d.user.email, fullName: d.user.fullName, password: d.kind === 'reset' ? this.randomPassword() : '', role: d.user.role, confirm: '' };
    this.dialog.set(d);
  }

  close() { if (!this.busy()) this.dialog.set(null); }

  submit(d: Dialog) {
    this.busy.set(true);
    this.dialogError.set('');
    const done = (text: string) => {
      this.busy.set(false); this.dialog.set(null);
      this.msgOk.set(true); this.msg.set(text); this.load();
    };
    const fail = (e: unknown) => { this.busy.set(false); this.dialogError.set(errorText(e)); };
    switch (d.kind) {
      case 'create':
        this.api.createUser({ username: this.f.username, email: this.f.email, fullName: this.f.fullName, password: this.f.password, role: this.f.role })
          .subscribe({ next: u => done(`Đã tạo ${u.username} (${ROLE_LABEL[u.role]}). Nhớ gửi mật khẩu ban đầu cho người dùng.`), error: fail });
        break;
      case 'edit':
        this.api.updateUser(d.user.id, { fullName: this.f.fullName, email: this.f.email, role: this.f.role })
          .subscribe({ next: u => done(`Đã cập nhật ${u.username}.`), error: fail });
        break;
      case 'reset':
        this.api.resetPassword(d.user.id, this.f.password)
          .subscribe({ next: u => done(`Đã đặt lại mật khẩu cho ${u.username}.`), error: fail });
        break;
      case 'delete':
        this.api.deleteUser(d.user.id).subscribe({ next: () => done(`Đã xoá ${d.user.username} và toàn bộ dữ liệu.`), error: fail });
        break;
    }
  }

  toggleLock(u: AdminUser) {
    this.api.setLocked(u.id, !u.isLocked).subscribe({
      next: r => { this.msgOk.set(true); this.msg.set(r.isLocked ? `Đã khoá ${r.username} (đăng xuất khỏi mọi thiết bị).` : `Đã mở khoá ${r.username}.`); this.load(); },
      error: e => { this.msgOk.set(false); this.msg.set(errorText(e)); },
    });
  }

  randomPassword() {
    const chars = 'abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ';
    const digits = '23456789';
    const buf = new Uint32Array(12);
    crypto.getRandomValues(buf);
    let s = '';
    buf.forEach((v, i) => (s += i % 4 === 3 ? digits[v % digits.length] : chars[v % chars.length]));
    return s;
  }
}
