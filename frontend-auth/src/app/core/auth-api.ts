import { HttpClient, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../environments/environment';
import { Role, Session, SessionUser, readSession } from './session';

export interface AdminUser {
  id: number; username: string; email: string; fullName: string; role: Role;
  isLocked: boolean; createdAt: string; lastLoginAt: string | null; canManage: boolean;
}
export interface AuditEntry { id: number; at: string; actor: string; action: string; target: string; detail: string; ip: string; }

/** Gọi microservice StockAI.Auth. Tự gắn token từ phiên (chạy được cả khi nạp trong shell lẫn chạy riêng). */
@Injectable({ providedIn: 'root' })
export class AuthApi {
  private http = inject(HttpClient);
  private base = `${environment.authUrl}/auth`;

  private get opts() {
    const t = readSession()?.token;
    return { headers: t ? new HttpHeaders({ Authorization: `Bearer ${t}` }) : new HttpHeaders() };
  }

  login(username: string, password: string) { return this.http.post<Session>(`${this.base}/login`, { username, password }); }
  me() { return this.http.get<SessionUser>(`${this.base}/me`, this.opts); }
  updateProfile(body: { fullName: string; email: string }) { return this.http.put<SessionUser>(`${this.base}/me`, body, this.opts); }
  changePassword(currentPassword: string, newPassword: string) {
    return this.http.post<Session>(`${this.base}/me/password`, { currentPassword, newPassword }, this.opts);
  }

  users(q = '') { return this.http.get<AdminUser[]>(`${this.base}/users`, { ...this.opts, params: q ? { q } : {} }); }
  createUser(body: { username: string; email: string; fullName: string; password: string; role: Role }) {
    return this.http.post<AdminUser>(`${this.base}/users`, body, this.opts);
  }
  updateUser(id: number, body: { fullName: string; email: string; role: Role }) {
    return this.http.put<AdminUser>(`${this.base}/users/${id}`, body, this.opts);
  }
  setLocked(id: number, locked: boolean) {
    return this.http.post<AdminUser>(`${this.base}/users/${id}/${locked ? 'lock' : 'unlock'}`, {}, this.opts);
  }
  resetPassword(id: number, newPassword: string) {
    return this.http.post<AdminUser>(`${this.base}/users/${id}/reset-password`, { newPassword }, this.opts);
  }
  deleteUser(id: number) { return this.http.delete<void>(`${this.base}/users/${id}`, this.opts); }
  audit(take = 200) { return this.http.get<AuditEntry[]>(`${this.base}/audit`, { ...this.opts, params: { take } }); }
}

export function errorText(e: unknown): string {
  if (e instanceof HttpErrorResponse) {
    if (e.status === 0) return 'Không kết nối được máy chủ xác thực.';
    const body = e.error as { message?: string; errors?: Record<string, string[]> } | null;
    if (body?.message) return body.message;
    if (body?.errors) return Object.values(body.errors).flat().join(' ');
    if (e.status === 429) return 'Thử quá nhiều lần, đợi 1 phút rồi thử lại.';
    return `Lỗi ${e.status}`;
  }
  return 'Có lỗi xảy ra.';
}
