/**
 * Hợp đồng phiên đăng nhập với shell (không chia sẻ code, chỉ chia sẻ dữ liệu):
 *  - localStorage['stockai.auth'] = { token, expiresAt, user }
 *  - phát sự kiện window 'stockai:session' mỗi khi phiên đổi để shell cập nhật
 */
export type Role = 'SuperAdmin' | 'Admin' | 'User';
export interface SessionUser { id: number; username: string; email: string; fullName: string; role: Role; }
export interface Session { token: string; expiresAt: string; user: SessionUser; }

const KEY = 'stockai.auth';
const EVENT = 'stockai:session';

export function readSession(): Session | null {
  try {
    const raw = localStorage.getItem(KEY);
    if (!raw) return null;
    const s = JSON.parse(raw) as Session;
    return new Date(s.expiresAt) > new Date() ? s : null;
  } catch { return null; }
}

export function writeSession(s: Session | null) {
  if (s) localStorage.setItem(KEY, JSON.stringify(s));
  else localStorage.removeItem(KEY);
  window.dispatchEvent(new CustomEvent(EVENT, { detail: s }));
}

/** Cập nhật thông tin user trong phiên (giữ token). */
export function patchSessionUser(user: SessionUser) {
  const s = readSession();
  if (s) writeSession({ ...s, user });
}

export const ROLE_LABEL: Record<Role, string> = { SuperAdmin: 'Super Admin', Admin: 'Admin', User: 'User' };
export const rank = (r: Role) => (r === 'SuperAdmin' ? 3 : r === 'Admin' ? 2 : 1);
export const isAdmin = (r?: Role) => !!r && rank(r) >= 2;
