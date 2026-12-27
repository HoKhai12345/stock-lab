import { DatePipe } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { switchMap, timer } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { News } from '../../core/models';

@Component({
  selector: 'app-news',
  standalone: true,
  imports: [DatePipe, RouterLink],
  template: `
    <div class="row space" style="margin-bottom:16px">
      <h1>Tin tức thị trường</h1>
      <div class="row">
        @for (f of filters; track f.key) {
          <button class="btn btn-sm" [class.on]="filter() === f.key" (click)="filter.set(f.key)">{{ f.label }}</button>
        }
      </div>
    </div>
    <div class="card">
      @for (n of rows(); track n.id) {
        <div class="item">
          <div class="row">
            @if (n.symbol) { <a class="badge" [routerLink]="['/stock', n.symbol]">{{ n.symbol }}</a> } @else { <span class="badge">Thị trường</span> }
            @if (n.url) {
              <a class="title" [href]="n.url" target="_blank" rel="noopener noreferrer">{{ n.title }}</a>
            } @else { <strong>{{ n.title }}</strong> }
          </div>
          <div class="muted">{{ n.summary }}</div>
          <div class="row small">
            <span [class]="n.sentiment > 0.1 ? 'c-up' : n.sentiment < -0.1 ? 'c-down' : 'c-ref'"
                  title="Ước tính theo từ khoá, chỉ mang tính tham khảo">
              {{ n.sentiment > 0.1 ? 'Tích cực' : n.sentiment < -0.1 ? 'Tiêu cực' : 'Trung tính' }} ({{ n.sentiment > 0 ? '+' : '' }}{{ n.sentiment.toFixed(2) }})
            </span>
            <span class="muted">{{ n.source }} · {{ n.publishedAt | date:'HH:mm dd/MM/yyyy' }}</span>
            @if (n.url) { <a class="small" [href]="n.url" target="_blank" rel="noopener noreferrer">Đọc bài gốc ↗</a> }
          </div>
        </div>
      } @empty { <div class="empty">Chưa có tin tức.</div> }
    </div>
    <p class="muted" style="font-size:12px">
      Tin từ RSS của CafeF, Vietstock, VnExpress, cập nhật 10 phút/lần. Bản quyền nội dung thuộc các báo; bấm tiêu đề để đọc bài gốc.
      Mã cổ phiếu và sắc thái (tích cực/tiêu cực) được gắn tự động theo từ khoá nên có thể sai.
    </p>
  `,
  styles: [`
    .item { padding: 12px 0; border-bottom: 1px solid var(--border); display: flex; flex-direction: column; gap: 6px; }
    .small { font-size: 12px; }
    .title { color: var(--text); font-weight: 600; }
    .title:hover { color: var(--accent); }
    .on { border-color: var(--accent); background: color-mix(in srgb, var(--accent) 20%, transparent); }
  `],
})
export class NewsComponent {
  private api = inject(ApiService);
  news = signal<News[]>([]);
  filter = signal<'all' | 'pos' | 'neg'>('all');
  filters = [{ key: 'all', label: 'Tất cả' }, { key: 'pos', label: 'Tích cực' }, { key: 'neg', label: 'Tiêu cực' }] as const;
  rows = computed(() => this.news().filter(n =>
    this.filter() === 'all' || (this.filter() === 'pos' ? n.sentiment > 0.1 : n.sentiment < -0.1)));

  constructor() {
    timer(0, 10000).pipe(switchMap(() => this.api.news(undefined, 100)), takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(n => this.news.set(n));
  }
}
