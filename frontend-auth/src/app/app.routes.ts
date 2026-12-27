import { CanActivateFn, Router, Routes } from '@angular/router';
import { inject } from '@angular/core';
import { LoginComponent } from './pages/login.component';
import { routes as accountRoutes } from './routes';
import { readSession } from './core/session';

const loggedIn: CanActivateFn = () => (readSession() ? true : inject(Router).createUrlTree(['/login']));

/** Chỉ dùng khi chạy riêng microfrontend (ng serve 4201) để phát triển/thử nghiệm. */
export const appRoutes: Routes = [
  { path: 'login', component: LoginComponent },
  { path: 'account', canActivate: [loggedIn], children: accountRoutes },
  { path: 'market', redirectTo: 'account' },
  { path: '', pathMatch: 'full', redirectTo: 'account' },
];
