import { Routes } from '@angular/router';
import { adminGuard, authGuard, guestGuard } from './core/auth.guard';
import { remoteComponent, remoteRoutes } from './core/remote';
import { ShellComponent } from './layout/shell.component';

export const routes: Routes = [
  // Microfrontend "auth" (frontend-auth): đăng nhập. Không có đăng ký công khai.
  { path: 'login', canActivate: [guestGuard], loadComponent: remoteComponent('auth', './Login', 'LoginComponent') },
  {
    path: '',
    component: ShellComponent,
    canActivate: [authGuard],
    children: [
      { path: 'market', loadComponent: () => import('./pages/market/market.component').then(m => m.MarketComponent) },
      { path: 'stock/:symbol', loadComponent: () => import('./pages/stock/stock.component').then(m => m.StockComponent) },
      { path: 'overview', loadComponent: () => import('./pages/overview/overview.component').then(m => m.OverviewComponent) },
      { path: 'real', loadComponent: () => import('./pages/real/real.component').then(m => m.RealComponent) },
      { path: 'portfolio', loadComponent: () => import('./pages/portfolio/portfolio.component').then(m => m.PortfolioComponent) },
      { path: 'ai-arena', loadComponent: () => import('./pages/ai-arena/ai-arena.component').then(m => m.AiArenaComponent) },
      { path: 'ai-manager', canActivate: [adminGuard], loadComponent: () => import('./pages/ai-manager/ai-manager.component').then(m => m.AiManagerComponent) },
      { path: 'ai-chat', loadComponent: () => import('./pages/ai-chat/ai-chat.component').then(m => m.AiChatComponent) },
      { path: 'history', loadComponent: () => import('./pages/history/history.component').then(m => m.HistoryComponent) },
      { path: 'orders', loadComponent: () => import('./pages/orders/orders.component').then(m => m.OrdersComponent) },
      { path: 'backtest', loadComponent: () => import('./pages/backtest/backtest.component').then(m => m.BacktestComponent) },
      { path: 'system', canActivate: [adminGuard], loadComponent: () => import('./pages/system/system.component').then(m => m.SystemComponent) },
      { path: 'news', loadComponent: () => import('./pages/news/news.component').then(m => m.NewsComponent) },
      // Microfrontend "auth": hồ sơ, đổi mật khẩu, quản lý tài khoản & phân quyền, nhật ký
      { path: 'account', loadChildren: remoteRoutes('auth', './Routes') },
      { path: '', pathMatch: 'full', redirectTo: 'market' },
    ],
  },
  { path: '**', redirectTo: '' },
];
