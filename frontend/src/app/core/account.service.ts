import { Injectable, signal } from '@angular/core';

/**
 * Tài khoản đang dùng để đặt lệnh:
 * - thi đấu: danh mục chính, theo giờ HOSE + T+2, so tài với AI.
 * - demo: tài khoản tập chơi riêng 100 triệu, khớp lệnh mọi lúc theo giá gần nhất, T+0, không tính thi đấu.
 */
@Injectable({ providedIn: 'root' })
export class AccountService {
  readonly demo = signal(localStorage.getItem('account') === 'demo');

  set(demo: boolean) {
    this.demo.set(demo);
    localStorage.setItem('account', demo ? 'demo' : 'real');
  }
  toggle() { this.set(!this.demo()); }
}
