import { initFederation } from '@angular-architects/native-federation';
import { environment } from './environments/environment';

// Shell (app chính) nạp các microfrontend theo bản đồ remotes trong environment (vd module auth).
// Remote không tải được (chưa chạy / lỗi mạng) thì app vẫn khởi động, trang của remote báo lỗi riêng.
initFederation(environment.remotes)
  .catch(err => console.error('Không nạp được bản đồ microfrontend', err))
  .then(() => import('./bootstrap'))
  .catch(err => console.error(err));
