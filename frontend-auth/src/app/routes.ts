import { CanActivateFn, Router, Routes } from '@angular/router';
import { inject } from '@angular/core';
import { isAdmin, readSession } from './core/session';

/** Chỉ Admin trở lên (service auth vẫn kiểm tra lại quyền ở mọi API). */
const adminOnly: CanActivateFn = () =>
  isAdmin(readSession()?.user.role) ? true : inject(Router).createUrlTree(['/account']);

/** Các trang được shell nạp tại /account (exposed './Routes'). */
export const routes: Routes = [
  { path: '', pathMatch: 'full', loadComponent: () => import('./pages/profile.component').then(m => m.ProfileComponent) },
  { path: 'users', canActivate: [adminOnly], loadComponent: () => import('./pages/users.component').then(m => m.UsersComponent) },
  { path: 'audit', canActivate: [adminOnly], loadComponent: () => import('./pages/audit.component').then(m => m.AuditComponent) },
];
