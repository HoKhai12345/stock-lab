import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { catchError, of, switchMap, timer } from 'rxjs';
import { ApiService, errorMessage } from '../../core/api.service';
import { ActionKey, HeatStock, Overview, OverviewPeriod, Recommendation } from '../../core/models';
import { PctPipe, PricePipe, signClass } from '../../shared/format';
import { Rect, heatColor, squarify } from '../../shared/treemap';

interface Tile { key: string; sector: string; s: HeatStock; r: Rect; bg: string; }
interface SectorTile { name: string; chg: number; r: Rect; }

const PERIODS: { id: OverviewPeriod; label: string }[] = [
  { id: '1D', label: 'Hôm nay' }, { id: '1W', label: '1 tuần' }, { id: '1M', label: '1 tháng' }, { id: '3M', label: '3 tháng' }, { id: '6M', label: '6 tháng' },
];
const ACTIONS: { key: ActionKey | ''; label: string }[] = [
  { key: '', label: 'Tất cả' }, { key: 'buy', label: 'Mua' }, { key: 'accumulate', label: 'Tích luỹ' },
  { key: 'hold', label: 'Theo dõi' }, { key: 'reduce', label: 'Giảm tỷ trọng' }, { key: 'sell', label: 'Bán / tránh' },
];

@Component({
  selector: 'app-overview',
  standalone: true,
  imports: [FormsModule, DecimalPipe, PricePipe, PctPipe],
  template: `
    <div class="row space wrap" style="margin-bottom:12px">
      <h1>Tổng quan thị trường</h1>
      <div class="row wrap">
        <div class="seg">
          @for (p of periods; track p.id) {
            <button class="btn btn-sm" [class.on]="period() === p.id" (click)="period.set(p.id)">{{ p.label }}</button>
          }
        </div>
        <div class="seg">
          <button class="btn btn-sm" [class.on]="sizeBy() === 'value'" (click)="sizeBy.set('value')" title="Ô to = giá trị giao dịch lớn">Theo GTGD</button>
          <button class="btn btn-sm" [class.on]="sizeBy() === 'equal'" (click)="sizeBy.set('equal')">Bằng nhau</button>
        </div>
      </div>
    </div>
    @if (error()) { <div class="alert">{{ error() }}</div> }

    @if (ov(); as o) {
      <!-- Độ rộng thị trường -->
      <div class="grid grid-4" style="margin-bottom:12px">
        <div class="card kpi"><div class="muted">Tăng / Giảm / Đứng</div>
          <div class="big"><span class="c-up">{{ o.breadth.up }}</span> / <span class="c-down">{{ o.breadth.down }}</span> / <span class="c-ref">{{ o.breadth.flat }}</span></div>
          <div class="breadth">
            <i class="bu" [style.flex]="o.breadth.up || 0.0001"></i><i class="bf" [style.flex]="o.breadth.flat || 0.0001"></i><i class="bd" [style.flex]="o.breadth.down || 0.0001"></i>
          </div>
        </div>
        <div class="card kpi"><div class="muted">Thay đổi bình quân ({{ periodLabel() }})</div>
          <div class="big" [class]="cls(o.breadth.avgChangePercent)">{{ o.breadth.avgChangePercent | pct }}</div>
          @if (o.period === '1D') { <div class="muted small">Trần <span class="c-ceil">{{ o.breadth.ceiling }}</span> · Sàn <span class="c-floor">{{ o.breadth.floor }}</span></div> }
        </div>
        <div class="card kpi"><div class="muted">Ngành mạnh nhất</div>
          @if (bestSector(); as b) { <div class="big">{{ b.industry }}</div><div [class]="cls(b.changePercent)">{{ b.changePercent | pct }}</div> }
        </div>
        <div class="card kpi"><div class="muted">Ngành yếu nhất</div>
          @if (worstSector(); as w) { <div class="big">{{ w.industry }}</div><div [class]="cls(w.changePercent)">{{ w.changePercent | pct }}</div> }
        </div>
      </div>

      <!-- Biểu đồ nhiệt -->
      <div class="card" style="padding:10px">
        <div class="row space" style="margin-bottom:6px">
          <h2>🌡️ Biểu đồ nhiệt theo ngành <span class="muted small">({{ periodLabel() }}, ô to = {{ sizeBy() === 'value' ? 'giá trị giao dịch lớn' : 'bằng nhau' }})</span></h2>
          <div class="legend">
            <span style="background:#dc2626">-{{ maxPct() }}%</span><span style="background:#7f3b3e"></span><span style="background:#4b5563">0</span>
            <span style="background:#2f7a4b"></span><span style="background:#16a34a">+{{ maxPct() }}%</span>
            @if (o.period === '1D') { <span style="background:#a21caf">Trần</span><span style="background:#0e7490">Sàn</span> }
          </div>
        </div>
        <div class="heat">
          @for (t of tiles(); track t.key) {
            <div class="tile" [style.left.%]="t.r.x / 2" [style.top.%]="t.r.y" [style.width.%]="t.r.w / 2" [style.height.%]="t.r.h"
                 [style.background]="t.bg" (click)="open(t.s.symbol)"
                 [title]="t.s.symbol + ' — ' + t.s.name + '\n' + t.sector + '\nGiá ' + (t.s.price / 1000) + ' · ' + t.s.changePercent + '%'">
              @if (t.r.w > 9 && t.r.h > 7) {
                <b>{{ t.s.symbol }}</b>
                @if (t.r.h > 12) { <span>{{ t.s.changePercent | pct }}</span> }
              }
            </div>
          }
          @for (s of sectorTiles(); track s.name) {
            <div class="sector" [style.left.%]="s.r.x / 2" [style.top.%]="s.r.y" [style.width.%]="s.r.w / 2" [style.height.%]="s.r.h">
              <span>{{ s.name }} <em [class]="cls(s.chg)">{{ s.chg | pct }}</em></span>
            </div>
          }
        </div>
      </div>

      <div class="grid grid-2" style="margin-top:12px">
        <!-- Ngành tăng/giảm -->
        <div class="card">
          <h2>Biến động theo ngành</h2>
          <div class="bars">
            @for (s of sectorsSorted(); track s.industry) {
              <div class="bar-row">
                <span class="lbl" [title]="s.up + ' tăng · ' + s.down + ' giảm · ' + s.flat + ' đứng'">{{ s.industry }} <em class="muted">({{ s.stocks.length }})</em></span>
                <div class="axis">
                  <div class="half neg">@if (s.changePercent < 0) { <i class="b-down" [style.width.%]="barW(s.changePercent)"></i> }</div>
                  <div class="half pos">@if (s.changePercent > 0) { <i class="b-up" [style.width.%]="barW(s.changePercent)"></i> }</div>
                </div>
                <span class="num v" [class]="cls(s.changePercent)">{{ s.changePercent | pct }}</span>
              </div>
            }
          </div>
          <p class="muted small">% ngành = bình quân theo giá trị giao dịch của các mã trong ngành.</p>
        </div>

        <!-- Phân bổ theo mức biến động -->
        <div class="card">
          <h2>Phân bổ mã theo mức biến động</h2>
          <div class="hist">
            @for (b of o.distribution; track b.label; let i = $index) {
              <div class="col" (click)="bucket.set(bucket() === i ? -1 : i)" [class.sel]="bucket() === i">
                <span class="cnt">{{ b.count }}</span>
                <i [style.height.%]="histH(b.count)" [style.background]="bucketColor(b)"></i>
                <span class="lbl">{{ b.label }}</span>
              </div>
            }
          </div>
          @if (bucket() >= 0 && o.distribution[bucket()]; as b) {
            <div class="chips"><span class="muted small">{{ b.label }}:</span>
              @for (sym of b.symbols; track sym) { <a class="chip" (click)="open(sym)">{{ sym }}</a> } @empty { <span class="muted small">không có mã</span> }
            </div>
          } @else { <p class="muted small">Bấm vào cột để xem danh sách mã.</p> }

          <div class="grid grid-3 tops">
            <div><h3 class="c-up">Tăng mạnh</h3>
              @for (s of o.topGainers; track s.symbol) { <div class="trow" (click)="open(s.symbol)"><b>{{ s.symbol }}</b><span [class]="cls(s.changePercent)">{{ s.changePercent | pct }}</span></div> }</div>
            <div><h3 class="c-down">Giảm mạnh</h3>
              @for (s of o.topLosers; track s.symbol) { <div class="trow" (click)="open(s.symbol)"><b>{{ s.symbol }}</b><span [class]="cls(s.changePercent)">{{ s.changePercent | pct }}</span></div> }</div>
            <div><h3>GTGD lớn</h3>
              @for (s of o.topValue; track s.symbol) { <div class="trow" (click)="open(s.symbol)"><b>{{ s.symbol }}</b><span class="muted">{{ s.value / 1e9 | number:'1.0-0' }} tỷ</span></div> }</div>
          </div>
        </div>
      </div>
    } @else if (!error()) { <div class="card empty">Đang tải…</div> }

    <!-- Khuyến nghị -->
    <div class="card" style="margin-top:12px">
      <div class="row space wrap">
        <h2>🎯 Khuyến nghị đầu tư (tín hiệu kỹ thuật)</h2>
        <div class="row wrap">
          <div class="seg">
            @for (a of actions; track a.key) {
              <button class="btn btn-sm" [class.on]="act() === a.key" (click)="act.set(a.key)">{{ a.label }} @if (a.key) { ({{ countBy(a.key) }}) }</button>
            }
          </div>
          <select class="input" style="width:160px" [ngModel]="ind()" (ngModelChange)="ind.set($event)">
            <option value="">Tất cả ngành</option>
            @for (i of industries(); track i) { <option [value]="i">{{ i }}</option> }
          </select>
        </div>
      </div>

      @if (topPicks().length) {
        <div class="picks">
          @for (r of topPicks(); track r.symbol) {
            <div class="pick" (click)="open(r.symbol)">
              <div class="row space"><b>{{ r.symbol }}</b><span class="tag" [class]="'t-' + r.actionKey">{{ r.action }}</span></div>
              <div class="muted small">{{ r.industry }} · điểm {{ r.score }}</div>
              <div class="row space"><span>{{ r.price | price }}</span><span [class]="cls(r.return20d)">20p {{ r.return20d | pct }}</span></div>
              <div class="muted small">Cắt lỗ {{ r.stopLoss | price }} · Mục tiêu {{ r.takeProfit | price }}</div>
            </div>
          }
        </div>
      }

      <div class="scroll" style="margin-top:8px">
        <table class="tbl">
          <thead><tr>
            <th>Mã</th><th>Ngành</th><th class="num">Giá</th><th class="num">Hôm nay</th><th class="num">5 phiên</th><th class="num">20 phiên</th>
            <th class="num">RSI</th><th>Xu hướng</th><th>Điểm</th><th>Khuyến nghị</th><th class="num">Cắt lỗ</th><th class="num">Mục tiêu</th><th></th>
          </tr></thead>
          <tbody>
            @for (r of recsView(); track r.symbol) {
              <tr class="clickable" (click)="expanded.set(expanded() === r.symbol ? '' : r.symbol)">
                <td><b>{{ r.symbol }}</b></td>
                <td class="muted">{{ r.industry }}</td>
                <td class="num">{{ r.price | price }}</td>
                <td class="num" [class]="cls(r.changePercent)">{{ r.changePercent | pct }}</td>
                <td class="num" [class]="cls(r.return5d)">{{ r.return5d | pct }}</td>
                <td class="num" [class]="cls(r.return20d)">{{ r.return20d | pct }}</td>
                <td class="num" [class.c-down]="(r.rsi14 ?? 50) > 70" [class.c-up]="(r.rsi14 ?? 50) < 30">{{ r.rsi14 ?? '—' }}</td>
                <td class="muted small">{{ r.trend }}</td>
                <td><div class="score"><i [style.width.%]="(r.score + 100) / 2" [class]="'s-' + r.actionKey"></i><span>{{ r.score }}</span></div></td>
                <td><span class="tag" [class]="'t-' + r.actionKey">{{ r.action }}</span></td>
                <td class="num">{{ r.stopLoss | price }}</td>
                <td class="num">{{ r.takeProfit | price }}</td>
                <td><a (click)="open(r.symbol); $event.stopPropagation()">›</a></td>
              </tr>
              @if (expanded() === r.symbol) {
                <tr class="why"><td colspan="13">
                  <b>{{ r.name }}</b> —
                  @for (x of r.reasons; track x) { <span class="reason" [class.c-up]="x.startsWith('+')" [class.c-down]="!x.startsWith('+')">{{ x }}</span> }
                  <div class="muted small">
                    MA20 {{ r.ma20 | price }} · MA50 {{ r.ma50 | price }}
                    · Hỗ trợ {{ r.support | price }} · Kháng cự {{ r.resistance | price }}
                    · KL/TB20 {{ r.volRatio20 ?? '—' }} · Tin {{ r.newsCount }} ({{ r.newsSentiment }}) · 60 phiên {{ r.return60d | pct }}
                  </div>
                </td></tr>
              }
            } @empty { <tr><td colspan="13" class="empty">Không có mã phù hợp.</td></tr> }
          </tbody>
        </table>
      </div>
      <p class="muted small">
        ⚠️ Khuyến nghị được tính tự động theo luật cố định (MA20/MA50, MACD, RSI, động lượng 5/20 phiên, khối lượng, tin tức), chấm điểm −100 → +100.
        Đây chỉ là tín hiệu kỹ thuật để tham khảo, không phải lời khuyên đầu tư; hãy tự đánh giá thêm cơ bản doanh nghiệp và quản trị rủi ro.
      </p>
    </div>
  `,
  styles: [`
    h2 { margin: 0 0 8px; font-size: 16px; }
    h3 { margin: 0 0 4px; font-size: 13px; }
    .small { font-size: 12px; }
    .seg { display: flex; gap: 4px; flex-wrap: wrap; }
    .seg .on { border-color: var(--accent); background: color-mix(in srgb, var(--accent) 20%, transparent); }
    .kpi .big { font-size: 20px; font-weight: 700; margin: 4px 0; }
    .breadth { display: flex; height: 6px; border-radius: 3px; overflow: hidden; gap: 2px; }
    .breadth i { display: block; } .bu { background: var(--up); } .bd { background: var(--down); } .bf { background: var(--ref); }
    .legend { display: flex; gap: 2px; font-size: 11px; }
    .legend span { padding: 2px 6px; min-width: 18px; border-radius: 3px; color: #fff; text-align: center; }
    .heat { position: relative; width: 100%; aspect-ratio: 2 / 1; max-height: 560px; background: var(--bg); border-radius: 6px; overflow: hidden; }
    .tile { position: absolute; box-sizing: border-box; border: 1px solid var(--bg); color: #fff; cursor: pointer;
      display: flex; flex-direction: column; align-items: center; justify-content: center; overflow: hidden; font-size: 12px; line-height: 1.2; }
    .tile:hover { filter: brightness(1.25); z-index: 1; }
    .tile b { font-size: 13px; }
    .sector { position: absolute; box-sizing: border-box; border: 2px solid var(--bg); pointer-events: none; }
    .sector span { position: absolute; left: 0; top: 0; background: #0d1117cc; padding: 1px 5px; font-size: 11px; border-bottom-right-radius: 4px; white-space: nowrap; }
    .sector em { font-style: normal; }
    .bars { display: flex; flex-direction: column; gap: 6px; }
    .bar-row { display: grid; grid-template-columns: 140px 1fr 64px; align-items: center; gap: 8px; font-size: 13px; }
    .bar-row .lbl { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .bar-row em { font-style: normal; font-size: 11px; }
    .axis { display: flex; height: 14px; }
    .half { flex: 1; display: flex; } .half.neg { justify-content: flex-end; border-right: 1px solid var(--border); }
    .half i { display: block; height: 100%; border-radius: 2px; } .b-up { background: var(--up); } .b-down { background: var(--down); }
    .v { text-align: right; }
    .hist { display: flex; align-items: flex-end; gap: 6px; height: 200px; padding-top: 8px; }
    .hist .col { flex: 1; display: flex; flex-direction: column; align-items: center; justify-content: flex-end; height: 100%; cursor: pointer; }
    .hist .col i { display: block; width: 100%; border-radius: 4px 4px 0 0; min-height: 2px; }
    .hist .col.sel i { outline: 2px solid var(--accent); }
    .hist .cnt { font-size: 12px; font-weight: 600; }
    .hist .lbl { font-size: 10px; color: var(--muted); margin-top: 4px; text-align: center; white-space: nowrap; }
    .chips { display: flex; flex-wrap: wrap; gap: 4px; margin: 8px 0; align-items: center; }
    .chip { padding: 2px 8px; border: 1px solid var(--border); border-radius: 10px; font-size: 12px; cursor: pointer; }
    .tops { margin-top: 10px; }
    .trow { display: flex; justify-content: space-between; font-size: 13px; padding: 2px 0; cursor: pointer; }
    .picks { display: grid; grid-template-columns: repeat(auto-fill, minmax(190px, 1fr)); gap: 8px; margin-top: 8px; }
    .pick { border: 1px solid var(--border); border-radius: 8px; padding: 8px 10px; cursor: pointer; background: var(--panel-2); }
    .pick:hover { border-color: var(--accent); }
    .tag { padding: 2px 8px; border-radius: 10px; font-size: 12px; font-weight: 600; white-space: nowrap; }
    .t-buy { background: #16a34a; color: #fff; } .t-accumulate { background: #14532d; color: #86efac; }
    .t-hold { background: #374151; color: #e5e7eb; } .t-reduce { background: #7c2d12; color: #fdba74; } .t-sell { background: #b91c1c; color: #fff; }
    .score { position: relative; width: 90px; height: 14px; background: var(--panel-2); border-radius: 3px; }
    .score i { position: absolute; left: 0; top: 0; bottom: 0; border-radius: 3px; opacity: .8; }
    .score span { position: absolute; right: 4px; top: -1px; font-size: 11px; }
    .s-buy { background: #16a34a; } .s-accumulate { background: #15803d; } .s-hold { background: #6b7280; } .s-reduce { background: #c2410c; } .s-sell { background: #dc2626; }
    tr.why td { background: var(--panel-2); font-size: 13px; }
    .reason { margin-right: 10px; white-space: nowrap; }
    @media (max-width: 900px) { .heat { aspect-ratio: 1 / 1; } .bar-row { grid-template-columns: 100px 1fr 56px; } }
  `],
})
export class OverviewComponent {
  private api = inject(ApiService);
  private router = inject(Router);
  readonly periods = PERIODS;
  readonly actions = ACTIONS;

  period = signal<OverviewPeriod>('1D');
  sizeBy = signal<'value' | 'equal'>('value');
  ov = signal<Overview | null>(null);
  recs = signal<Recommendation[]>([]);
  error = signal('');
  bucket = signal(-1);
  act = signal<ActionKey | ''>('');
  ind = signal('');
  expanded = signal('');

  periodLabel = computed(() => PERIODS.find(p => p.id === this.period())?.label ?? '');
  /** Mức % ứng với màu đậm nhất, theo khung thời gian */
  maxPct = computed(() => ({ '1D': 4, '1W': 8, '1M': 15, '3M': 25, '6M': 35 })[this.period()]);

  sectorsSorted = computed(() => [...(this.ov()?.sectors ?? [])].sort((a, b) => b.changePercent - a.changePercent));
  bestSector = computed(() => this.sectorsSorted()[0]);
  worstSector = computed(() => this.sectorsSorted().at(-1));
  private maxAbsSector = computed(() => Math.max(0.5, ...this.sectorsSorted().map(s => Math.abs(s.changePercent))));
  private maxCount = computed(() => Math.max(1, ...(this.ov()?.distribution ?? []).map(b => b.count)));

  /** Treemap 2 tầng: ngành → mã. Toạ độ x trong [0,200], y trong [0,100] (khung tỷ lệ 2:1). */
  private layout = computed(() => {
    const o = this.ov();
    if (!o) return { tiles: [] as Tile[], sectors: [] as SectorTile[] };
    const byValue = this.sizeBy() === 'value' && o.breadth.totalValue > 0;
    const size = (s: HeatStock) => byValue ? Math.max(s.value, o.breadth.totalValue * 0.002) : 1;
    const sectors = o.sectors.filter(s => s.stocks.length);
    const outer = squarify(sectors.map(s => s.stocks.reduce((t, x) => t + size(x), 0)), { x: 0, y: 0, w: 200, h: 100 });
    const tiles: Tile[] = [];
    const secTiles: SectorTile[] = [];
    sectors.forEach((sec, i) => {
      const box = outer[i];
      secTiles.push({ name: sec.industry, chg: sec.changePercent, r: box });
      // chừa 3.2% chiều cao cho nhãn ngành nếu ô đủ lớn
      const pad = box.h > 12 && box.w > 16 ? 3.6 : 0;
      const inner = squarify(sec.stocks.map(size), { x: box.x, y: box.y + pad, w: box.w, h: box.h - pad });
      sec.stocks.forEach((s, j) => tiles.push({
        key: s.symbol, sector: sec.industry, s, r: inner[j], bg: heatColor(s.changePercent, this.maxPct(), s.status),
      }));
    });
    return { tiles, sectors: secTiles };
  });
  tiles = computed(() => this.layout().tiles);
  sectorTiles = computed(() => this.layout().sectors);

  industries = computed(() => [...new Set(this.recs().map(r => r.industry))].sort());
  recsView = computed(() => this.recs().filter(r => (!this.act() || r.actionKey === this.act()) && (!this.ind() || r.industry === this.ind())));
  topPicks = computed(() => this.recs().filter(r => r.actionKey === 'buy' || r.actionKey === 'accumulate').slice(0, 6));

  constructor() {
    const destroy = inject(DestroyRef);
    // Tải lại mỗi 30 giây và khi đổi khung thời gian
    toObservable(this.period).pipe(
      switchMap(p => timer(0, 30_000).pipe(switchMap(() => this.api.overview(p).pipe(catchError(e => { this.error.set(errorMessage(e)); return of(null); }))))),
      takeUntilDestroyed(destroy),
    ).subscribe(o => { if (o) { this.ov.set(o); this.error.set(''); } });
    timer(0, 60_000).pipe(switchMap(() => this.api.recommendations().pipe(catchError(() => of(null)))), takeUntilDestroyed(destroy))
      .subscribe(r => { if (r) this.recs.set(r); });
  }

  cls(v: number) { return signClass(v); }
  barW(v: number) { return Math.min(100, Math.abs(v) / this.maxAbsSector() * 100); }
  histH(n: number) { return n / this.maxCount() * 80; }
  bucketColor(b: { from: number | null; to: number | null }) {
    const mid = b.from == null ? (b.to ?? 0) - 1 : b.to == null ? b.from + 1 : (b.from + b.to) / 2;
    return heatColor(mid, Math.max(Math.abs(b.from ?? 0), Math.abs(b.to ?? 0), 1));
  }
  countBy(k: ActionKey) { return this.recs().filter(r => r.actionKey === k).length; }
  open(symbol: string) { this.router.navigate(['/stock', symbol]); }
}
