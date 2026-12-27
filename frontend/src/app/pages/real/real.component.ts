import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Observable, forkJoin } from 'rxjs';
import { ApiService, errorMessage } from '../../core/api.service';
import { CashKind, RealCash, RealPosition, RealSummary, RealTrade, RealTradeInput, Stock } from '../../core/models';
import { MoneyPipe, PctPipe, PricePipe, signClass } from '../../shared/format';
import { ValueChartComponent, ValueSeries } from '../../shared/charts';
import { SLICE_COLORS, arcPath } from '../../shared/treemap';

const today = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10); // ngày theo giờ VN

const CASH_KINDS: { id: CashKind; label: string }[] = [
  { id: 'deposit', label: 'Nạp tiền' }, { id: 'withdraw', label: 'Rút tiền' }, { id: 'dividend', label: 'Cổ tức tiền' }, { id: 'other', label: 'Khác (+/−)' },
];

@Component({
  selector: 'app-real',
  standalone: true,
  imports: [FormsModule, PricePipe, PctPipe, MoneyPipe, ValueChartComponent],
  template: `
    <div class="row space wrap" style="margin-bottom:12px">
      <div>
        <h1>📘 Danh mục thật</h1>
        <div class="muted small">Tự nhập lệnh đã khớp ở công ty chứng khoán của bạn — web tính giá vốn, lãi/lỗ theo giá realtime và gắn tín hiệu phân tích cho từng mã.</div>
      </div>
      <button class="btn btn-sm" (click)="load()">↻ Tải lại</button>
    </div>
    @if (error()) { <div class="alert">{{ error() }}</div> }

    @if (sum(); as s) {
      <div class="grid grid-4">
        <div class="card kpi">
          <div class="row space"><span class="muted">Tổng tài sản{{ s.hasCashFlows ? '' : ' (cổ phiếu)' }}</span>
            @if (!editTotal()) { <a class="edit" (click)="startTotal(s)" title="Nhập tổng tài sản theo app chứng khoán">✏️ Nhập</a> }</div>
          @if (editTotal()) {
            <input class="input" type="number" min="0" [(ngModel)]="totalInput" placeholder="VD: 250000000" (keyup.enter)="saveTotal()" />
            <div class="row" style="margin-top:6px;gap:6px">
              <button class="btn btn-sm btn-primary" (click)="saveTotal()">Lưu</button>
              <button class="btn btn-sm" (click)="editTotal.set(false)">Huỷ</button>
              @if (s.manualTotal != null) { <button class="btn btn-sm" (click)="clearTotal()" title="Quay về tự tính từ nạp/rút">Bỏ</button> }
            </div>
            <div class="muted small">Gõ đúng "Tổng tài sản" trong app CTCK. Tiền mặt = số này − giá trị CP hiện tại; các lệnh / nạp rút bạn nhập sau đó sẽ tự cộng trừ tiếp.</div>
          } @else {
            <div class="big">{{ (s.hasCashFlows ? s.equity : s.holdingsValue) | money }}</div>
            <div class="muted small">CP {{ s.holdingsValue | money }} · Tiền {{ s.cash | money }}</div>
            @if (s.manualTotal != null) { <div class="muted small">Bạn nhập {{ s.manualTotal | money }} ngày {{ s.manualTotalDate }}</div> }
          }
        </div>
        <div class="card kpi"><div class="muted">Lãi/lỗ tổng</div>
          <div class="big" [class]="cls(s.totalPnl)">{{ s.totalPnl | money }}</div>
          <div [class]="cls(s.totalPnl)">{{ s.totalPnlPercent | pct }} <span class="muted small">{{ s.hasDeposits && s.manualTotal == null ? 'trên vốn nạp ròng' : 'trên tổng tiền mua' }}</span></div></div>
        <div class="card kpi"><div class="muted">Hôm nay</div>
          <div class="big" [class]="cls(s.dayPnl)">{{ s.dayPnl | money }}</div><div [class]="cls(s.dayPnl)">{{ s.dayPnlPercent | pct }}</div></div>
        <div class="card kpi"><div class="muted">Chưa chốt / Đã chốt</div>
          <div class="big"><span [class]="cls(s.unrealizedPnl)">{{ s.unrealizedPnl | money }}</span></div>
          <div class="small">Đã chốt <span [class]="cls(s.realizedPnl)">{{ s.realizedPnl | money }}</span> · Phí+thuế {{ s.totalFees | money }}
            @if (s.dividends) { · Cổ tức {{ s.dividends | money }} }</div></div>
      </div>

      @if (s.warnings.length) {
        <div class="card warn">@for (w of s.warnings; track w) { <div>⚠️ {{ w }}</div> }</div>
      }

      <div class="tabs">
        <button [class.active]="view() === 'cards'" (click)="view.set('cards')">📦 Đang nắm giữ ({{ s.positions.length }})</button>
        <button [class.active]="view() === 'table'" (click)="view.set('table')">📋 Dạng bảng</button>
      </div>

      @if (view() === 'cards') {
        <div class="card">
          <div class="muted small">Phân bổ tài sản</div>
          <div class="alloc">
            @for (a of allocation(); track a.symbol) {
              <div class="aseg" [style.width.%]="a.pct" [style.background]="a.color" [title]="a.symbol + ' ' + a.pct.toFixed(1) + '%'">
                @if (a.pct >= 6) { {{ a.symbol }} }
              </div>
            }
          </div>
          <div class="alegend">
            @for (a of allocation(); track a.symbol) { <span><i [style.background]="a.color"></i>{{ a.symbol }} {{ a.pct | pct:false }}</span> }
          </div>
        </div>

        <div class="holdings">
          @for (p of s.positions; track p.symbol; let i = $index) {
            <div class="card hold" [style.--c]="color(i)">
              <div class="row space">
                <div>
                  <a class="sym" (click)="open(p.symbol)">{{ p.symbol }}</a>
                  <span class="muted small"> · {{ p.weight | pct:false }} danh mục · {{ p.industry }}</span>
                  @if (p.signal; as g) { <div><span class="tag" [class]="'t-' + g.actionKey" [title]="g.reasons.join('\n')">{{ g.action }} ({{ g.score }})</span></div> }
                </div>
                <div class="pnl" [class]="cls(p.unrealizedPnl)">{{ p.unrealizedPnlPercent | pct }}
                  <div class="small">{{ p.unrealizedPnl | money }}</div></div>
              </div>

              <div class="kv">
                <div><span>Khối lượng</span><b>{{ p.quantity | money }}</b></div>
                <div><span>Hôm nay</span><b [class]="cls(p.dayChangePercent)">{{ p.dayChangePercent | pct }}</b></div>
                <div><span>Giá vốn</span><b>{{ p.avgCost | money }}</b></div>
                <div><span>Giá hiện tại</span><b [class]="cls(p.price - p.refPrice)">{{ p.price | money }}</b></div>
                <div><span>Giá trị</span><b>{{ p.marketValue | money }}</b></div>
                <div><span>Ngày mua</span><b>{{ p.firstBuy ? ddmm(p.firstBuy) : '—' }} <span class="muted">({{ p.holdingDays }} ngày)</span></b></div>
              </div>

              @if (stopOf(p) || targetOf(p)) {
                <div class="range">
                  <div class="labels small">
                    <span class="c-down">✂ {{ stopOf(p) | money }} ({{ dist(stopOf(p), p.price) | pct }})</span>
                    <span class="muted src">{{ p.planStop || p.planTarget ? 'kế hoạch của bạn' : 'mức kỹ thuật' }}</span>
                    <span class="c-up">🎯 {{ targetOf(p) | money }} ({{ dist(targetOf(p), p.price) | pct }})</span>
                  </div>
                  <div class="bar"><div class="cost" [style.left.%]="pos(p, p.avgCost)" title="Giá vốn"></div>
                    <div class="now" [style.left.%]="pos(p, p.price)" title="Giá hiện tại"></div></div>
                </div>
              }

              @if (p.thesis || p.lastNote) { <div class="thesis">💡 {{ p.thesis || p.lastNote }}</div> }
              @for (a of p.alerts; track a) { <div class="alert-line">• {{ a }}</div> }

              @if (planFor() === p.symbol) {
                <div class="plan">
                  <label>Cắt lỗ (nghìn đ)<input class="input" type="number" step="0.05" [(ngModel)]="plan.stop" /></label>
                  <label>Mục tiêu (nghìn đ)<input class="input" type="number" step="0.05" [(ngModel)]="plan.target" /></label>
                  <label class="wide">Luận điểm / lý do nắm giữ<textarea class="input" rows="2" [(ngModel)]="plan.thesis"></textarea></label>
                  <div class="row wide" style="gap:6px">
                    <button class="btn btn-sm btn-primary" (click)="savePlan(p.symbol)">Lưu kế hoạch</button>
                    <button class="btn btn-sm" (click)="planFor.set('')">Huỷ</button>
                  </div>
                </div>
              }
              <div class="row links small">
                <a (click)="startPlan(p)">✏️ Kế hoạch</a>
                <a (click)="showTrades(p.symbol)">🧾 Lệnh {{ p.symbol }}</a>
                <a (click)="open(p.symbol)">📈 Biểu đồ</a>
              </div>
            </div>
          } @empty {
            <div class="card empty">Chưa nắm giữ cổ phiếu nào. Nhập lệnh mua đầu tiên ở khung bên dưới.</div>
          }
        </div>
      } @else {
      <!-- Vị thế dạng bảng -->
      <div class="card" style="margin-top:12px;padding:0">
        <div class="scroll">
          <table class="tbl">
            <thead><tr>
              <th>Mã</th><th class="num">KL</th><th class="num">Giá vốn</th><th class="num">Giá TT</th><th class="num">Hôm nay</th>
              <th class="num">Giá trị</th><th class="num">Lãi/lỗ</th><th class="num">%</th><th class="num">Tỷ trọng</th><th class="num">Ngày giữ</th>
              <th>Tín hiệu</th><th class="num">Cắt lỗ / Mục tiêu</th>
            </tr></thead>
            <tbody>
              @for (p of s.positions; track p.symbol) {
                <tr>
                  <td><a (click)="open(p.symbol)"><b>{{ p.symbol }}</b></a><div class="muted small">{{ p.industry }}</div></td>
                  <td class="num">{{ p.quantity | money }}</td>
                  <td class="num">{{ p.avgCost | price }}</td>
                  <td class="num" [class]="cls(p.price - p.refPrice)">{{ p.price | price }}</td>
                  <td class="num" [class]="cls(p.dayChangePercent)">{{ p.dayChangePercent | pct }}<div class="small">{{ p.dayPnl | money }}</div></td>
                  <td class="num">{{ p.marketValue | money }}</td>
                  <td class="num" [class]="cls(p.unrealizedPnl)">{{ p.unrealizedPnl | money }}</td>
                  <td class="num" [class]="cls(p.unrealizedPnl)">{{ p.unrealizedPnlPercent | pct }}</td>
                  <td class="num">{{ p.weight | pct:false }}</td>
                  <td class="num">{{ p.holdingDays }}</td>
                  <td>
                    @if (p.signal; as g) {
                      <span class="tag" [class]="'t-' + g.actionKey" [title]="g.reasons.join('\n')">{{ g.action }} ({{ g.score }})</span>
                      <div class="muted small">RSI {{ g.rsi14 ?? '—' }}</div>
                    }
                    @for (a of p.alerts; track a) { <div class="alert-line">• {{ a }}</div> }
                  </td>
                  <td class="num">@if (stopOf(p) || targetOf(p)) { <span class="c-down">{{ stopOf(p) | price }}</span> / <span class="c-up">{{ targetOf(p) | price }}</span> }</td>
                </tr>
              } @empty { <tr><td colspan="12" class="empty">Chưa có cổ phiếu nào. Nhập lệnh mua đầu tiên ở khung bên dưới.</td></tr> }
            </tbody>
          </table>
        </div>
      </div>
      }

      <div class="grid grid-2" style="margin-top:12px">
        <div class="card">
          <h2>Phân bổ</h2>
          <div class="seg" style="margin-bottom:6px">
            <button class="btn btn-sm" [class.on]="pieBy() === 'stock'" (click)="pieBy.set('stock')">Theo mã</button>
            <button class="btn btn-sm" [class.on]="pieBy() === 'industry'" (click)="pieBy.set('industry')">Theo ngành</button>
          </div>
          @if (slices().length) {
            <div class="pie-wrap">
              <svg viewBox="0 0 120 120" class="pie">
                @for (sl of slices(); track sl.name) { <path [attr.d]="sl.d" [attr.fill]="sl.color"><title>{{ sl.name }}: {{ sl.weight }}%</title></path> }
                <text x="60" y="58" text-anchor="middle" class="pie-t">{{ slices().length }}</text>
                <text x="60" y="70" text-anchor="middle" class="pie-s">{{ pieBy() === 'stock' ? 'mã' : 'nhóm' }}</text>
              </svg>
              <div class="legend">
                @for (sl of slices(); track sl.name) {
                  <div><i [style.background]="sl.color"></i>{{ sl.name }} <b>{{ sl.weight | pct:false }}</b> <span class="muted">{{ sl.value | money }}</span></div>
                }
              </div>
            </div>
          } @else { <div class="empty">Chưa có dữ liệu.</div> }
        </div>
        <div class="card">
          <h2>Diễn biến danh mục</h2>
          <div class="seg" style="margin-bottom:6px">
            <button class="btn btn-sm" [class.on]="curveBy() === 'pnl'" (click)="curveBy.set('pnl')">Lãi/lỗ luỹ kế</button>
            <button class="btn btn-sm" [class.on]="curveBy() === 'value'" (click)="curveBy.set('value')">Giá trị vs giá vốn</button>
          </div>
          @if (s.curve.length > 1) { <app-value-chart [series]="curve()" [height]="260" /> }
          @else { <div class="empty">Cần ít nhất 2 phiên dữ liệu.</div> }
        </div>
      </div>

      @if (s.closed.length) {
        <div class="card" style="margin-top:12px">
          <h2>Mã đã bán hết</h2>
          <div class="closed">
            @for (c of s.closed; track c.symbol) { <span><b>{{ c.symbol }}</b> <span [class]="cls(c.realizedPnl)">{{ c.realizedPnl | money }}</span> <span class="muted small">({{ c.trades }} lệnh)</span></span> }
          </div>
        </div>
      }
    }

    <!-- Nhập liệu -->
    <div class="grid grid-2" style="margin-top:12px">
      <div class="card">
        <h2>{{ editId() ? '✏️ Sửa lệnh #' + editId() : '➕ Nhập lệnh đã khớp' }}</h2>
        <div class="form">
          <label>Ngày khớp <input class="input" type="date" [(ngModel)]="f.tradeDate" [max]="maxDate" /></label>
          <label>Chiều
            <div class="seg">
              <button class="btn btn-sm" [class.btn-buy]="f.side === 'Buy'" (click)="f.side = 'Buy'">MUA</button>
              <button class="btn btn-sm" [class.btn-sell]="f.side === 'Sell'" (click)="f.side = 'Sell'">BÁN</button>
            </div>
          </label>
          <label>Mã <input class="input" list="real-syms" [(ngModel)]="f.symbol" (ngModelChange)="f.symbol = $event.toUpperCase()" placeholder="VD: FPT" maxlength="10" />
            <datalist id="real-syms">@for (st of stocks(); track st.symbol) { <option [value]="st.symbol">{{ st.name }}</option> }</datalist>
          </label>
          <label>Khối lượng <input class="input" type="number" min="1" step="100" [(ngModel)]="f.quantity" /></label>
          <label>Giá khớp (nghìn đ) <input class="input" type="number" min="0" step="0.05" [(ngModel)]="f.price" placeholder="VD: 47.7" /></label>
          <label>Phí (đ) <input class="input" type="number" min="0" [(ngModel)]="f.fee" [placeholder]="'tự tính ' + (estFee() | money)" /></label>
          <label>Thuế (đ) <input class="input" type="number" min="0" [(ngModel)]="f.tax" [placeholder]="f.side === 'Sell' ? 'tự tính ' + (estTax() | money) : '0'" /></label>
          <label class="wide">Ghi chú / lý do <input class="input" [(ngModel)]="f.note" placeholder="Vì sao mua/bán — để sau xem lại" /></label>
        </div>
        <div class="row" style="margin-top:8px">
          <button class="btn btn-primary" [disabled]="busy()" (click)="saveTrade()">{{ editId() ? 'Lưu thay đổi' : 'Thêm lệnh' }}</button>
          @if (editId()) { <button class="btn" (click)="resetForm()">Huỷ sửa</button> }
          <span class="muted small">Giá trị: {{ (f.quantity || 0) * (f.price || 0) * 1000 | money }} đ</span>
        </div>
        @if (error()) { <div class="alert" style="margin-top:8px">{{ error() }}</div> }
        <p class="muted small">Bỏ trống phí/thuế để tự tính (phí 0,15%, thuế bán 0,1%). Mã ngoài danh sách sẽ được tự thêm từ sàn.</p>

        <details>
          <summary>📋 Nhập nhiều lệnh (dán từ Excel / sao kê)</summary>
          <p class="muted small">Mỗi dòng: <code>ngày, MUA|BAN, mã, KL, giá[, phí][, thuế][, ghi chú]</code> — ví dụ <code>15/12/2026, MUA, FPT, 1000, 118.5</code></p>
          <textarea class="input" rows="5" [(ngModel)]="importText" placeholder="15/12/2026;MUA;FPT;1000;118.5&#10;18/12/2026;BAN;FPT;500;121"></textarea>
          <button class="btn btn-sm" style="margin-top:6px" [disabled]="busy() || !importText.trim()" (click)="doImport()">Nhập</button>
        </details>
      </div>

      <div class="card">
        <h2>💵 Nạp / rút tiền, cổ tức</h2>
        <div class="form">
          <label>Ngày <input class="input" type="date" [(ngModel)]="c.date" [max]="maxDate" /></label>
          <label>Loại
            <select class="input" [(ngModel)]="c.kind">@for (k of cashKinds; track k.id) { <option [value]="k.id">{{ k.label }}</option> }</select>
          </label>
          <label>Số tiền (đ) <input class="input" type="number" [(ngModel)]="c.amount" placeholder="VD: 100000000" /></label>
          <label>Ghi chú <input class="input" [(ngModel)]="c.note" /></label>
        </div>
        <button class="btn btn-primary" style="margin-top:8px" [disabled]="busy()" (click)="saveCash()">Thêm</button>
        <p class="muted small">Nhập tiền nạp để web tính được tiền mặt còn lại và lãi/lỗ trên tổng vốn.</p>
        <table class="tbl small-tbl">
          <tbody>
            @for (x of cash(); track x.id) {
              <tr><td>{{ x.date }}</td><td>{{ kindLabel(x.kind) }}</td><td class="num" [class]="cls(x.amount)">{{ x.amount | money }}</td>
                <td class="muted">{{ x.note }}</td><td><a class="del" (click)="delCash(x)">✕</a></td></tr>
            } @empty { <tr><td class="empty">Chưa có.</td></tr> }
          </tbody>
        </table>
      </div>
    </div>

    <!-- Sổ lệnh -->
    <div class="card" id="real-trades" style="margin-top:12px;padding:0">
      <div class="row space" style="padding:10px 12px">
        <h2 style="margin:0">Sổ lệnh thật ({{ trades().length }})</h2>
        <input class="input" style="width:140px" placeholder="Lọc mã…" [ngModel]="filter()" (ngModelChange)="filter.set($event.toUpperCase())" />
      </div>
      <div class="scroll">
        <table class="tbl">
          <thead><tr><th>Ngày</th><th>Lệnh</th><th>Mã</th><th class="num">KL</th><th class="num">Giá</th><th class="num">Giá trị</th>
            <th class="num">Phí + thuế</th><th class="num">Lãi/lỗ chốt</th><th>Ghi chú</th><th></th></tr></thead>
          <tbody>
            @for (t of tradesView(); track t.id) {
              <tr>
                <td>{{ t.tradeDate }}</td>
                <td><span [class]="t.side === 'Buy' ? 'c-up' : 'c-down'">{{ t.side === 'Buy' ? 'MUA' : 'BÁN' }}</span></td>
                <td><a (click)="open(t.symbol)"><b>{{ t.symbol }}</b></a></td>
                <td class="num">{{ t.quantity | money }}</td>
                <td class="num">{{ t.price | price }}</td>
                <td class="num">{{ t.value | money }}</td>
                <td class="num muted">{{ t.fee + t.tax | money }}</td>
                <td class="num" [class]="cls(t.realizedPnl ?? 0)">{{ t.realizedPnl == null ? '' : (t.realizedPnl | money) }}</td>
                <td class="muted small">{{ t.note }}</td>
                <td class="nowrap"><a (click)="edit(t)" title="Sửa">✏️</a> <a class="del" (click)="delTrade(t)" title="Xoá">✕</a></td>
              </tr>
            } @empty { <tr><td colspan="10" class="empty">Chưa có lệnh.</td></tr> }
          </tbody>
        </table>
      </div>
    </div>
  `,
  styles: [`
    h2 { margin: 0 0 8px; font-size: 16px; }
    .small { font-size: 12px; }
    .kpi .big { font-size: 20px; font-weight: 700; margin: 4px 0; }
    .warn { margin-top: 12px; border-color: #a16207; background: color-mix(in srgb, #eab308 8%, transparent); font-size: 13px; display: grid; gap: 4px; }
    .seg { display: flex; gap: 4px; }
    .seg .on { border-color: var(--accent); background: color-mix(in srgb, var(--accent) 20%, transparent); }
    .tag { padding: 2px 8px; border-radius: 10px; font-size: 12px; font-weight: 600; white-space: nowrap; }
    .t-buy { background: #16a34a; color: #fff; } .t-accumulate { background: #14532d; color: #86efac; }
    .t-hold { background: #374151; color: #e5e7eb; } .t-reduce { background: #7c2d12; color: #fdba74; } .t-sell { background: #b91c1c; color: #fff; }
    .alert-line { font-size: 11px; color: #fbbf24; max-width: 360px; }
    .edit { cursor: pointer; font-size: 12px; color: var(--accent); }
    .tabs { display: flex; gap: 6px; margin: 16px 0 12px; border-bottom: 1px solid var(--border); }
    .tabs button { background: none; border: none; color: var(--muted); padding: 10px 14px; cursor: pointer; font-size: 14px; border-bottom: 2px solid transparent; }
    .tabs button.active { color: var(--text); border-bottom-color: var(--accent); font-weight: 600; }
    .alloc { display: flex; height: 26px; border-radius: 6px; overflow: hidden; margin: 8px 0; background: var(--panel-2); }
    .aseg { display: flex; align-items: center; justify-content: center; font-size: 11px; font-weight: 600; color: #fff; overflow: hidden; }
    .alegend { display: flex; flex-wrap: wrap; gap: 12px; font-size: 12px; color: var(--muted); }
    .alegend i { display: inline-block; width: 10px; height: 10px; border-radius: 2px; margin-right: 4px; }
    .holdings { display: grid; grid-template-columns: repeat(auto-fill, minmax(360px, 1fr)); gap: 12px; margin-top: 12px; }
    .hold { border-top: 3px solid var(--c); }
    .sym { font-size: 20px; font-weight: 700; color: var(--text); cursor: pointer; }
    .pnl { text-align: right; font-weight: 600; font-size: 18px; }
    .kv { display: grid; grid-template-columns: 1fr 1fr; gap: 6px 16px; margin: 12px 0 6px; }
    .kv div { display: flex; justify-content: space-between; font-size: 13px; } .kv span { color: var(--muted); white-space: nowrap; margin-right: 8px; }
    .kv b { font-weight: 500; font-variant-numeric: tabular-nums; text-align: right; }
    .range { margin: 10px 0; } .labels { display: flex; justify-content: space-between; margin-bottom: 4px; gap: 6px; }
    .labels .src { font-size: 10px; }
    .bar { position: relative; height: 8px; border-radius: 4px; background: linear-gradient(90deg, var(--down), var(--panel-2) 45%, var(--panel-2) 55%, var(--up)); }
    .bar .now, .bar .cost { position: absolute; top: -4px; width: 4px; height: 16px; border-radius: 2px; transform: translateX(-2px); }
    .bar .now { background: var(--text); } .bar .cost { background: var(--muted); opacity: .7; }
    .thesis { font-size: 13px; color: var(--muted); border-left: 2px solid var(--border); padding-left: 8px; margin: 8px 0 4px; white-space: pre-wrap; }
    .links { margin-top: 10px; gap: 16px; } .links a { cursor: pointer; color: var(--accent); }
    .plan { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; margin-top: 10px; padding: 8px; border: 1px dashed var(--border); border-radius: 8px; }
    .plan label { display: flex; flex-direction: column; gap: 4px; font-size: 12px; color: var(--muted); }
    .plan .wide { grid-column: 1 / -1; }
    .pie-wrap { display: flex; gap: 16px; align-items: center; flex-wrap: wrap; }
    .pie { width: 180px; height: 180px; flex: none; }
    .pie-t { fill: var(--text); font-size: 16px; font-weight: 700; } .pie-s { fill: var(--muted); font-size: 8px; }
    .legend { display: grid; gap: 4px; font-size: 13px; flex: 1; min-width: 200px; }
    .legend i { display: inline-block; width: 10px; height: 10px; border-radius: 2px; margin-right: 6px; }
    .closed { display: flex; flex-wrap: wrap; gap: 14px; font-size: 13px; }
    .form { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 8px; }
    .form label { display: flex; flex-direction: column; gap: 4px; font-size: 12px; color: var(--muted); }
    .form .wide { grid-column: 1 / -1; }
    details { margin-top: 10px; } summary { cursor: pointer; font-size: 13px; }
    textarea { width: 100%; font-family: monospace; box-sizing: border-box; }
    code { background: var(--panel-2); padding: 0 4px; border-radius: 3px; }
    .small-tbl { margin-top: 8px; font-size: 13px; }
    .del { color: var(--down); cursor: pointer; }
    .nowrap { white-space: nowrap; }
    a { cursor: pointer; }
  `],
})
export class RealComponent {
  private api = inject(ApiService);
  private router = inject(Router);
  readonly cashKinds = CASH_KINDS;
  readonly maxDate = today();

  sum = signal<RealSummary | null>(null);
  trades = signal<RealTrade[]>([]);
  cash = signal<RealCash[]>([]);
  stocks = signal<Stock[]>([]);
  error = signal('');
  busy = signal(false);
  editId = signal(0);
  filter = signal('');
  pieBy = signal<'stock' | 'industry'>('stock');
  view = signal<'cards' | 'table'>('cards');
  editTotal = signal(false);
  totalInput: number | null = null;
  planFor = signal('');
  plan = { stop: null as number | null, target: null as number | null, thesis: '' };

  /** Thanh phân bổ: từng mã + tiền mặt, theo % tổng tài sản (chưa biết tiền mặt → % giá trị cổ phiếu). */
  allocation = computed(() => {
    const s = this.sum();
    if (!s) return [];
    const cash = s.hasCashFlows ? Math.max(0, s.cash) : 0;
    const total = s.holdingsValue + cash;
    if (total <= 0) return [];
    const list = s.positions.map((p, i) => ({ symbol: p.symbol, pct: p.marketValue / total * 100, color: this.color(i) }));
    if (cash > 0) list.push({ symbol: 'Tiền', pct: cash / total * 100, color: '#475569' });
    return list;
  });
  curveBy = signal<'pnl' | 'value'>('pnl');

  f = this.blankTrade();
  c = { date: today(), kind: 'deposit' as CashKind, amount: null as number | null, note: '' };
  importText = '';

  tradesView = computed(() => this.trades().filter(t => !this.filter() || t.symbol.includes(this.filter())));

  slices = computed(() => {
    const s = this.sum();
    if (!s) return [];
    const raw = this.pieBy() === 'industry'
      ? s.industries.map(x => ({ name: x.name, value: x.value }))
      : [...s.positions.map(p => ({ name: p.symbol, value: p.marketValue })), ...(s.hasCashFlows && s.cash > 0 ? [{ name: 'Tiền mặt', value: s.cash }] : [])];
    const total = raw.reduce((t, x) => t + x.value, 0);
    if (total <= 0) return [];
    let acc = 0;
    return raw.map((x, i) => {
      const start = acc / total; acc += x.value;
      return { ...x, weight: x.value / total * 100, color: x.name === 'Tiền mặt' ? '#6b7280' : SLICE_COLORS[i % SLICE_COLORS.length], d: arcPath(start, acc / total) };
    });
  });

  curve = computed<ValueSeries[]>(() => {
    const pts = this.sum()?.curve ?? [];
    return this.curveBy() === 'pnl'
      ? [{ name: 'Lãi/lỗ luỹ kế', color: '#4f8cff', area: true, points: pts.map(p => ({ date: p.date, value: p.pnl })) }]
      : [
          { name: 'Giá trị TT', color: '#22c55e', points: pts.map(p => ({ date: p.date, value: p.marketValue })) },
          { name: 'Giá vốn', color: '#f59e0b', points: pts.map(p => ({ date: p.date, value: p.costBasis })) },
        ];
  });

  constructor() {
    this.load();
    this.api.stocks().subscribe(s => this.stocks.set(s));
  }

  load() {
    forkJoin({ s: this.api.realSummary(), t: this.api.realTrades(), c: this.api.realCash() }).subscribe({
      next: ({ s, t, c }) => { this.sum.set(s); this.trades.set(t); this.cash.set(c); this.error.set(''); },
      error: e => this.error.set(errorMessage(e)),
    });
  }

  estFee() { return (this.f.quantity || 0) * (this.f.price || 0) * 1000 * 0.0015; }
  estTax() { return (this.f.quantity || 0) * (this.f.price || 0) * 1000 * 0.001; }

  saveTrade() {
    const f = this.f;
    if (!f.symbol || !f.quantity || !f.price) { this.error.set('Nhập đủ mã, khối lượng và giá.'); return; }
    const body: RealTradeInput = {
      symbol: f.symbol.trim().toUpperCase(), side: f.side, quantity: Math.round(f.quantity), price: Math.round(f.price * 1000),
      fee: f.fee ?? null, tax: f.tax ?? null, tradeDate: f.tradeDate, note: f.note || null,
    };
    this.busy.set(true);
    const req: Observable<unknown> = this.editId() ? this.api.updateRealTrade(this.editId(), body) : this.api.addRealTrade(body);
    req.subscribe({
      next: () => { this.busy.set(false); this.resetForm(); this.load(); },
      error: e => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }

  edit(t: RealTrade) {
    this.editId.set(t.id);
    this.f = { symbol: t.symbol, side: t.side, quantity: t.quantity, price: t.price / 1000, fee: t.fee, tax: t.tax, tradeDate: t.tradeDate, note: t.note ?? '' };
    window.scrollTo({ top: document.body.scrollHeight / 2, behavior: 'smooth' });
  }

  resetForm() {
    const keep = { tradeDate: this.f.tradeDate, side: this.f.side };
    this.editId.set(0);
    this.f = { ...this.blankTrade(), ...keep };
  }

  delTrade(t: RealTrade) {
    if (!confirm(`Xoá lệnh ${t.side === 'Buy' ? 'MUA' : 'BÁN'} ${t.quantity} ${t.symbol} ngày ${t.tradeDate}?`)) return;
    this.api.deleteRealTrade(t.id).subscribe({ next: () => this.load(), error: e => this.error.set(errorMessage(e)) });
  }

  doImport() {
    this.busy.set(true);
    this.api.importRealTrades(this.importText).subscribe({
      next: r => { this.busy.set(false); this.importText = ''; this.error.set(''); alert(`Đã nhập ${r.imported} lệnh.`); this.load(); },
      error: e => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }

  saveCash() {
    if (!this.c.amount) { this.error.set('Nhập số tiền.'); return; }
    this.busy.set(true);
    this.api.addRealCash(this.c.date, this.c.amount, this.c.kind, this.c.note || null).subscribe({
      next: () => { this.busy.set(false); this.c = { ...this.c, amount: null, note: '' }; this.load(); },
      error: e => { this.busy.set(false); this.error.set(errorMessage(e)); },
    });
  }

  delCash(x: RealCash) {
    if (!confirm(`Xoá khoản ${this.kindLabel(x.kind)} ${x.amount.toLocaleString('vi-VN')} đ ngày ${x.date}?`)) return;
    this.api.deleteRealCash(x.id).subscribe({ next: () => this.load(), error: e => this.error.set(errorMessage(e)) });
  }

  color(i: number) { return SLICE_COLORS[i % SLICE_COLORS.length]; }
  ddmm(d: string) { return d.slice(8, 10) + '/' + d.slice(5, 7); }
  /** Cắt lỗ / mục tiêu: ưu tiên kế hoạch bạn đặt, không có thì dùng mức kỹ thuật. */
  stopOf(p: RealPosition) { return p.planStop ?? p.signal?.stopLoss ?? 0; }
  targetOf(p: RealPosition) { return p.planTarget ?? p.signal?.takeProfit ?? 0; }
  dist(level: number, price: number) { return price > 0 ? (level - price) / price * 100 : 0; }
  pos(p: RealPosition, price: number) {
    const lo = this.stopOf(p) || Math.min(p.avgCost, p.price) * 0.95;
    const hi = this.targetOf(p) || Math.max(p.avgCost, p.price) * 1.05;
    return hi > lo ? Math.min(100, Math.max(0, (price - lo) / (hi - lo) * 100)) : 50;
  }

  startTotal(s: RealSummary) { this.totalInput = s.manualTotal ?? (s.hasCashFlows ? Math.round(s.equity) : null); this.editTotal.set(true); }
  saveTotal() {
    if (this.totalInput == null || this.totalInput <= 0) { this.error.set('Nhập tổng tài sản > 0.'); return; }
    this.api.setRealTotal(this.totalInput).subscribe({ next: () => { this.editTotal.set(false); this.load(); }, error: e => this.error.set(errorMessage(e)) });
  }
  clearTotal() {
    this.api.setRealTotal(null).subscribe({ next: () => { this.editTotal.set(false); this.load(); }, error: e => this.error.set(errorMessage(e)) });
  }

  startPlan(p: RealPosition) {
    this.plan = { stop: p.planStop ? p.planStop / 1000 : null, target: p.planTarget ? p.planTarget / 1000 : null, thesis: p.thesis ?? '' };
    this.planFor.set(p.symbol);
  }
  savePlan(symbol: string) {
    const k = (v: number | null) => v ? Math.round(v * 1000) : null;
    this.api.setRealPlan(symbol, k(this.plan.stop), k(this.plan.target), this.plan.thesis || null).subscribe({
      next: () => { this.planFor.set(''); this.load(); }, error: e => this.error.set(errorMessage(e)),
    });
  }
  showTrades(symbol: string) {
    this.filter.set(symbol);
    document.getElementById('real-trades')?.scrollIntoView({ behavior: 'smooth' });
  }

  kindLabel(k: CashKind) { return CASH_KINDS.find(x => x.id === k)?.label ?? k; }
  cls(v: number) { return signClass(v); }
  open(symbol: string) { this.router.navigate(['/stock', symbol]); }

  private blankTrade() {
    return { symbol: '', side: 'Buy' as 'Buy' | 'Sell', quantity: null as number | null, price: null as number | null,
      fee: null as number | null, tax: null as number | null, tradeDate: today(), note: '' };
  }
}
