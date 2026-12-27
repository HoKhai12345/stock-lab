import { Component, Type } from '@angular/core';
import { Routes } from '@angular/router';
import { loadRemoteModule } from '@angular-architects/native-federation';

/** Trang thay thế khi microfrontend không tải được (chưa chạy, lỗi mạng, đang deploy...). */
@Component({
  selector: 'app-remote-error',
  standalone: true,
  template: `
    <div style="min-height:60vh;display:grid;place-items:center;padding:24px">
      <div class="card" style="max-width:440px;text-align:center">
        <div style="font-size:32px">🧩</div>
        <h3>Không tải được module tài khoản</h3>
        <p class="muted">Microfrontend <code>auth</code> chưa chạy hoặc đang được cập nhật. Thử tải lại trang sau ít phút.</p>
        <button class="btn btn-primary" onclick="location.reload()">Tải lại</button>
      </div>
    </div>`,
})
export class RemoteErrorComponent {}

export function remoteComponent(remote: string, exposed: string, name: string): () => Promise<Type<unknown>> {
  return () => loadRemoteModule(remote, exposed).then(m => m[name]).catch(err => {
    console.error(`Không tải được ${remote}/${exposed}`, err);
    return RemoteErrorComponent;
  });
}

export function remoteRoutes(remote: string, exposed: string, name = 'routes'): () => Promise<Routes> {
  return () => loadRemoteModule(remote, exposed).then(m => m[name] as Routes).catch(err => {
    console.error(`Không tải được ${remote}/${exposed}`, err);
    return [{ path: '**', component: RemoteErrorComponent }];
  });
}
