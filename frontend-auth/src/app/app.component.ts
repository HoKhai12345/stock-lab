import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';

/** Vỏ tối giản khi chạy riêng. Trong sản phẩm, các trang được shell (frontend) nạp qua Native Federation. */
@Component({
  selector: 'auth-root',
  standalone: true,
  imports: [RouterOutlet],
  template: `<div style="padding:24px"><div class="muted" style="margin-bottom:12px">🧩 Microfrontend <strong>auth</strong> — chế độ chạy riêng</div><router-outlet /></div>`,
})
export class AppComponent {}
