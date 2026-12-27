import { Component, effect, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, errorMessage } from '../../core/api.service';
import { AiBot, AiPlayConfig, Portfolio, RiskLevel } from '../../core/models';

const PRESETS: Record<Exclude<RiskLevel, 'custom'>, Partial<AiPlayConfig>> = {
  conservative: { maxWeightPercent: 15, maxPositions: 7, minCashPercent: 20, stopLossPercent: 5, takeProfitPercent: 15 },
  balanced: { maxWeightPercent: 25, maxPositions: 5, minCashPercent: 5, stopLossPercent: 7, takeProfitPercent: 20 },
  aggressive: { maxWeightPercent: 40, maxPositions: 3, minCashPercent: 0, stopLossPercent: 10, takeProfitPercent: 35 },
};

const SCHEDULES: { label: string; times: string[] }[] = [
  { label: 'Đầy đủ (trước phiên → sau phiên)', times: ['08:45', '09:20', '13:15', '14:20', '15:00'] },
  { label: 'Mỗi phiên 1 lần + tổng kết', times: ['09:20', '13:15', '15:00'] },
  { label: 'Tối giản (1 lần/ngày)', times: ['09:30'] },
];

/** Vai trò AI theo mốc giờ (khớp với backend SessionPhase) */
export function phaseOf(t: string): string {
  if (t < '09:00') return 'trước phiên';
  if (t < '10:00') return 'đầu phiên';
  if (t < '11:30') return 'giữa phiên sáng';
  if (t < '13:00') return 'nghỉ trưa';
  if (t < '14:15') return 'phiên chiều';
  if (t < '14:45') return 'trước ATC';
  return 'sau phiên';
}

/** Cấu hình cách AI chơi trong danh mục của người dùng */
@Component({
  selector: 'app-ai-config',
  standalone: true,
  imports: [FormsModule],
  template: `
    @if (cfg(); as c) {
      <div class="cfg">
        <label class="row toggle">
          <input type="checkbox" [disabled]="!bot().active" [ngModel]="auto()" (ngModelChange)="auto.set($event); dirty.set(true)" />
          <strong>Tự động giao dịch theo lịch</strong>
        </label>

        <div class="section">
          <div class="label">Lịch chạy trong ngày giao dịch (giờ VN)</div>
          <div class="chips">
            @for (t of c.schedule; track t) {
              <span class="chip">{{ t }} <span class="muted">· {{ phase(t) }}</span> <button type="button" (click)="removeTime(t)" title="Xoá">×</button></span>
            } @empty { <span class="muted small">Chưa có mốc nào — AI chỉ chạy khi bấm "Chơi ngay".</span> }
          </div>
          <div class="row wrap">
            <input class="input time" type="time" min="08:00" max="16:00" [(ngModel)]="newTime" />
            <button type="button" class="btn btn-sm" (click)="addTime()">+ Thêm giờ</button>
            @for (s of schedules; track s.label) {
              <button type="button" class="btn btn-sm ghost" (click)="patch({ schedule: s.times })">{{ s.label }}</button>
            }
          </div>
          <div class="muted small">08:00–16:00. AI đổi vai trò theo giờ: trước phiên lập kế hoạch ngày; trong phiên (9:00–11:30, 13:00–14:45) thực hiện & đặt lệnh;
            sau phiên tổng kết và rút kinh nghiệm. Mỗi mốc chạy 1 lần/ngày.</div>
        </div>

        <div class="section">
          <div class="label">Khẩu vị rủi ro</div>
          <div class="row wrap">
            @for (r of risks; track r.id) {
              <button type="button" class="btn btn-sm" [class.active]="c.riskLevel === r.id" (click)="preset(r.id)">{{ r.label }}</button>
            }
            @if (c.riskLevel === 'custom') { <span class="badge">Tuỳ chỉnh</span> }
          </div>
          <div class="grid-f">
            <label>Tỉ trọng tối đa / mã (%)
              <input class="input" type="number" min="5" max="100" [ngModel]="c.maxWeightPercent" (ngModelChange)="custom({ maxWeightPercent: +$event })" /></label>
            <label>Số mã tối đa
              <input class="input" type="number" min="1" max="15" [ngModel]="c.maxPositions" (ngModelChange)="custom({ maxPositions: +$event })" /></label>
            <label>Tiền mặt tối thiểu (%)
              <input class="input" type="number" min="0" max="90" [ngModel]="c.minCashPercent" (ngModelChange)="custom({ minCashPercent: +$event })" /></label>
            <label>Cắt lỗ khi lỗ (%) <span class="muted">trống = tắt</span>
              <input class="input" type="number" min="1" max="50" [ngModel]="c.stopLossPercent" (ngModelChange)="custom({ stopLossPercent: num($event) })" /></label>
            <label>Chốt lời khi lãi (%) <span class="muted">trống = tắt</span>
              <input class="input" type="number" min="1" max="300" [ngModel]="c.takeProfitPercent" (ngModelChange)="custom({ takeProfitPercent: num($event) })" /></label>
          </div>
          <div class="muted small">Cắt lỗ/chốt lời do hệ thống tự kiểm tra mỗi phút trong phiên, chỉ bán được phần cổ phiếu đã về (T+2).</div>
        </div>

        <div class="section">
          <div class="label">⛔ Cầu dao an toàn</div>
          <div class="grid-f">
            <label>Lỗ trong ngày quá (%) → dừng tới phiên sau <span class="muted">trống = tắt</span>
              <input class="input" type="number" min="0.5" max="50" [ngModel]="c.maxDailyLossPercent" (ngModelChange)="patch({ maxDailyLossPercent: num($event) })" /></label>
            <label>Giảm từ đỉnh quá (%) → dừng hẳn <span class="muted">trống = tắt</span>
              <input class="input" type="number" min="1" max="90" [ngModel]="c.maxDrawdownPercent" (ngModelChange)="patch({ maxDrawdownPercent: num($event) })" /></label>
            <label>Số lệnh AI tối đa / ngày
              <input class="input" type="number" min="1" max="200" [ngModel]="c.maxTradesPerDay" (ngModelChange)="patch({ maxTradesPerDay: +$event })" /></label>
            <label>Lỗi liên tiếp → dừng tới phiên sau
              <input class="input" type="number" min="1" max="50" [ngModel]="c.maxErrorsInRow" (ngModelChange)="patch({ maxErrorsInRow: +$event })" /></label>
            <label>Mỗi lệnh ≤ (% KL bình quân 20 phiên)
              <input class="input" type="number" min="0.5" max="100" step="0.5" [ngModel]="c.maxVolumePercent" (ngModelChange)="patch({ maxVolumePercent: +$event })" /></label>
          </div>
          <div class="muted small">Khi cầu dao ngắt, AI ngừng mua/bán (cắt lỗ/chốt lời tự động vẫn chạy) và chuông 🔔 sẽ báo. Bật lại ở trang Quản lý AI.</div>
        </div>

        <div class="section">
          <div class="grid-f">
            <label>Phong cách
              <select class="input" [ngModel]="c.style" (ngModelChange)="patch({ style: $event })">
                <option value="short">Lướt sóng ngắn hạn (T+)</option>
                <option value="swing">Swing vài ngày – vài tuần</option>
                <option value="position">Trung hạn 1–3 tháng</option>
                <option value="value">Đầu tư giá trị dài hạn</option>
              </select></label>
            <label>Phạm vi mã được mua
              <select class="input" [ngModel]="c.universe" (ngModelChange)="patch({ universe: $event })">
                <option value="all">Toàn bộ rổ (35 mã)</option>
                <option value="watchlist">Danh sách theo dõi của tôi</option>
                <option value="custom">Tự chọn mã</option>
              </select></label>
          </div>
          @if (c.universe === 'custom') {
            <label class="full">Mã được phép (cách nhau bởi dấu phẩy)
              <input class="input" [ngModel]="c.symbols.join(', ')" (ngModelChange)="patch({ symbols: splitSymbols($event) })" placeholder="FPT, VCB, HPG, MWG" /></label>
          }
          <label class="full">Chỉ dẫn thêm cho AI
            <textarea class="input" rows="3" maxlength="1000" [ngModel]="c.instructions" (ngModelChange)="patch({ instructions: $event })"
              placeholder="VD: Ưu tiên ngân hàng và công nghệ, tránh bất động sản. Không mua mã đang tăng trần."></textarea></label>
        </div>

        @if (msg(); as m) { <div class="alert" [class.ok]="m.ok" [class.error]="!m.ok">{{ m.text }}</div> }
        <div class="row">
          <button type="button" class="btn btn-ai" [disabled]="saving() || !dirty()" (click)="save()">{{ saving() ? 'Đang lưu…' : '💾 Lưu cấu hình' }}</button>
          @if (dirty()) { <button type="button" class="btn btn-sm ghost" (click)="reset()">Huỷ thay đổi</button> }
        </div>
      </div>
    }
  `,
  styles: [`
    .cfg { display: flex; flex-direction: column; gap: 14px; }
    .section { display: flex; flex-direction: column; gap: 8px; padding-top: 12px; border-top: 1px solid var(--border); }
    .label { font-weight: 600; font-size: 13px; }
    .small { font-size: 12px; }
    .chips { display: flex; flex-wrap: wrap; gap: 6px; }
    .chip { background: color-mix(in srgb, var(--accent-2, #a371f7) 20%, transparent); border-radius: 999px; padding: 3px 4px 3px 10px; font-variant-numeric: tabular-nums; }
    .chip button { background: none; border: none; color: inherit; cursor: pointer; font-size: 14px; padding: 0 6px; }
    .time { width: 120px; }
    .grid-f { display: grid; grid-template-columns: repeat(auto-fill, minmax(170px, 1fr)); gap: 10px; }
    label { display: flex; flex-direction: column; gap: 4px; font-size: 12px; color: var(--muted); }
    label.toggle { flex-direction: row; align-items: center; color: inherit; font-size: 14px; }
    label.full { width: 100%; }
    .btn.active { outline: 2px solid var(--accent-2, #a371f7); }
    .ghost { background: transparent; }
    textarea.input { resize: vertical; font-family: inherit; }
  `],
})
export class AiConfigComponent {
  private api = inject(ApiService);
  bot = input.required<AiBot>();
  portfolio = input.required<Portfolio>();
  saved = output<Portfolio>();

  cfg = signal<AiPlayConfig | null>(null);
  auto = signal(true);
  dirty = signal(false);
  saving = signal(false);
  msg = signal<{ ok: boolean; text: string } | null>(null);
  newTime = '10:30';
  schedules = SCHEDULES;
  phase = phaseOf;
  risks: { id: Exclude<RiskLevel, 'custom'>; label: string }[] = [
    { id: 'conservative', label: 'Thận trọng' }, { id: 'balanced', label: 'Cân bằng' }, { id: 'aggressive', label: 'Mạo hiểm' },
  ];

  constructor() {
    // Nạp lại khi đổi bot / có dữ liệu mới, nhưng không đè lên thay đổi đang sửa dở
    effect(() => {
      const p = this.portfolio();
      if (!this.dirty() && p.config) {
        this.cfg.set(structuredClone(p.config));
        this.auto.set(p.autoTrade);
      }
    }, { allowSignalWrites: true });
  }

  patch(part: Partial<AiPlayConfig>) {
    this.cfg.update(c => c ? { ...c, ...part } : c);
    this.dirty.set(true);
    this.msg.set(null);
  }
  custom(part: Partial<AiPlayConfig>) { this.patch({ ...part, riskLevel: 'custom' }); }
  preset(id: Exclude<RiskLevel, 'custom'>) { this.patch({ ...PRESETS[id], riskLevel: id }); }
  num(v: unknown) { return v === '' || v === null || v === undefined ? null : +v; }
  splitSymbols(v: string) { return v.split(/[\s,;]+/).map(s => s.trim().toUpperCase()).filter(Boolean); }

  addTime() {
    const t = this.newTime;
    const c = this.cfg();
    if (!t || !c) return;
    if (t < '08:00' || t > '16:00') { this.msg.set({ ok: false, text: 'Giờ phải trong khoảng 08:00–16:00.' }); return; }
    if (!c.schedule.includes(t)) this.patch({ schedule: [...c.schedule, t].sort() });
  }
  removeTime(t: string) { const c = this.cfg(); if (c) this.patch({ schedule: c.schedule.filter(x => x !== t) }); }

  reset() {
    this.dirty.set(false);
    const p = this.portfolio();
    this.cfg.set(p.config ? structuredClone(p.config) : null);
    this.auto.set(p.autoTrade);
    this.msg.set(null);
  }

  save() {
    const c = this.cfg();
    if (!c) return;
    this.saving.set(true);
    this.api.aiSettings(this.bot().id, this.auto(), c).subscribe({
      next: p => {
        this.saving.set(false);
        this.dirty.set(false);
        this.msg.set({ ok: true, text: 'Đã lưu. AI sẽ áp dụng từ lượt chạy tiếp theo.' });
        this.saved.emit(p);
      },
      error: e => { this.saving.set(false); this.msg.set({ ok: false, text: errorMessage(e) }); },
    });
  }
}
