import { DatePipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { ApiService } from '../../core/api.service';
import {
  Activity, ActivityPage, ActivityQuery, AiBot, Holding, MarketSession, Portfolio, TradePage, TradeQuery,
} from '../../core/models';
import { MoneyPipe, PctPipe, PricePipe, VolumePipe, signClass } from '../../shared/format';
import { PositionsComponent } from '../../shared/positions.component';

type Tab = 'holdings' | 'positions' | 'trades' | 'activity';

const PALETTE = ['#3b82f6', '#f59e0b', '#10b981', '#a855f7', '#ef4444', '#06b6d4', '#eab308', '#ec4899', '#84cc16', '#f97316'];
const PHASES: Record<string, string> = {
  premarket: 'Trước phiên', opening: 'ATO & đầu phiên', morning: 'Giữa phiên sáng', lunch: 'Nghỉ trưa',
  afternoon: 'Phiên chiều', closing: 'Trước ATC', postmarket: 'Sau phiên', holiday: 'Ngày nghỉ',
};
const TYPES: { id: string; label: string; icon: string }[] = [
  { id: 'analysis', label: 'Phân tích', icon: '🧠' },
  { id: 'trade', label: 'Lệnh', icon: '💱' },
  { id: 'stop', label: 'Cắt lỗ/chốt lời', icon: '✂️' },
  { id: 'plan', label: 'Kế hoạch', icon: '🗺' },
  { id: 'review', label: 'Tổng kết', icon: '📝' },
  { id: 'lesson', label: 'Bài học', icon: '🎓' },
  { id: 'error', label: 'Lỗi', icon: '⚠️' },
];

/**
 * Quản lý AI: mỗi AI đang nắm giữ gì (tỷ trọng, cắt lỗ/mục tiêu, luận điểm), toàn bộ lịch sử vào lệnh
 * (lọc theo mã, mua/bán, nguồn lệnh, ngày) và nhật ký hoạt động dạng dòng thời gian.
 */
@Component({
  selector: 'app-ai-manager',
  standalone: true,
  imports: [DatePipe, MoneyPipe, PctPipe, PricePipe, VolumePipe, RouterLink, PositionsComponent],
  template: `
    <div class="head row space wrap">
      <h2>🧭 Quản lý AI</h2>
      <div class="muted small">
        @if (session(); as s) { {{ s.session }} · {{ s.timeVn | date:'HH:mm dd/MM' }} (giờ VN) }
        · tự cập nhật mỗi 30 giây
      </div>
    </div>

    <!-- Chọn AI -->
    <div class="bots">
      @for (b of bots(); track b.id) {
        @let p = portfolios()[b.id];
        <button class="bot card" [class.active]="bot() === b.id" [style.--c]="b.color" (click)="selectBot(b.id)">
          <div class="row space">
            <strong>🤖 {{ b.name }}</strong>
            @if (!b.active) { <span class="badge down" [title]="b.disabledReason ?? ''">Chưa có key</span> }
            @else if (p?.autoTrade) { <span class="badge up">● Tự động</span> }
            @else { <span class="badge">Tạm dừng</span> }
          </div>
          <div class="muted small">{{ b.model || b.provider }}</div>
          @if (p) {
            <div class="eq">{{ p.equity | money }}</div>
            <div class="row space small">
              <span [class]="cls(p.returnPercent)">{{ p.returnPercent | pct }}</span>
              <span class="muted">{{ p.holdings.length }} mã · tiền {{ cashPct(p) | pct:false }}</span>
            </div>
          }
        </button>
      }
    </div>

    @if (current(); as p) {
      <!-- Tổng quan -->
      <div class="card overview">
        <div class="stats">
          <div class="stat"><div class="label">Tổng tài sản</div><div class="value">{{ p.equity | money }}</div>
            <div class="small" [class]="cls(p.pnl)">{{ p.pnl | money }} ({{ p.returnPercent | pct }})</div></div>
          <div class="stat"><div class="label">Giá trị cổ phiếu</div><div class="value">{{ stockValue() | money }}</div>
            <div class="small muted">{{ 100 - cashPct(p) | pct:false }} tài sản · lãi/lỗ tạm tính
              <span [class]="cls(unrealized())">{{ unrealized() | money }}</span></div></div>
          <div class="stat"><div class="label">Tiền mặt / Sức mua</div><div class="value">{{ p.cash | money }}</div>
            <div class="small muted">Sức mua {{ p.buyingPower | money }}@if (p.pendingCash) { · chờ về {{ p.pendingCash | money }} }</div></div>
          <div class="stat"><div class="label">Lượt AI gần nhất</div>
            <div class="value sm">{{ p.lastAiRunAt ? (p.lastAiRunAt | date:'HH:mm dd/MM') : '—' }}</div>
            <div class="small muted">Lượt kế tiếp: {{ nextRun() }}</div></div>
        </div>
        @if (p.pausedUntil) {
          <div class="paused">
            <div>⛔ <strong>Cầu dao an toàn đã ngắt</strong> — AI ngừng mua/bán {{ pausedText(p.pausedUntil) }}.
              <div class="small">Lý do: {{ p.pauseReason }}. Cắt lỗ/chốt lời tự động vẫn chạy.</div></div>
            <button class="btn btn-sm btn-primary" (click)="resume()">▶ Bật lại AI</button>
          </div>
        }
        <div class="row actions">
          <button class="btn btn-ai btn-sm" (click)="runNow()" [disabled]="running() || !activeBot()?.active">
            {{ running() ? '⏳ AI đang phân tích…' : '▶ Cho AI chơi 1 lượt ngay' }}</button>
          <a class="btn btn-sm" routerLink="/ai-arena">⚙️ Cấu hình AI</a>
          <a class="btn btn-sm" routerLink="/ai-chat" [queryParams]="{ bot: bot() }">💬 Hỏi {{ activeBot()?.name }}</a>
          <a class="btn btn-sm" routerLink="/history" [queryParams]="{ who: bot() }">📒 Sổ phiên theo ngày</a>
          @if (runMsg()) { <span class="small" [class.c-down]="runErr()">{{ runMsg() }}</span> }
        </div>
      </div>

      <!-- Tabs -->
      <div class="tabs">
        <button [class.active]="tab() === 'holdings'" (click)="setTab('holdings')">📦 Đang nắm giữ ({{ p.holdings.length }})</button>
        <button [class.active]="tab() === 'positions'" (click)="setTab('positions')">🗂 Mua/bán theo mã</button>
        <button [class.active]="tab() === 'trades'" (click)="setTab('trades')">🧾 Lịch sử lệnh @if (trades(); as t) { ({{ t.total }}) }</button>
        <button [class.active]="tab() === 'activity'" (click)="setTab('activity')">📜 Nhật ký hoạt động</button>
      </div>

      <!-- ĐANG NẮM GIỮ -->
      @if (tab() === 'holdings') {
        <div class="card">
          <div class="label muted small">Phân bổ tài sản</div>
          <div class="alloc">
            @for (a of allocation(); track a.symbol) {
              <div class="seg" [style.width.%]="a.pct" [style.background]="a.color" [title]="a.symbol + ' ' + a.pct.toFixed(1) + '%'">
                @if (a.pct >= 6) { {{ a.symbol }} }
              </div>
            }
          </div>
          <div class="legend">
            @for (a of allocation(); track a.symbol) {
              <span><i [style.background]="a.color"></i>{{ a.symbol }} {{ a.pct | pct:false }}</span>
            }
          </div>
        </div>

        <div class="holdings">
          @for (h of p.holdings; track h.symbol; let i = $index) {
            <div class="card hold" [style.--c]="color(i)">
              <div class="row space">
                <div>
                  <a class="sym" [routerLink]="['/stock', h.symbol]">{{ h.symbol }}</a>
                  <span class="muted small"> · {{ weight(h) | pct:false }} danh mục</span>
                </div>
                <div class="pnl" [class]="cls(h.unrealizedPnl)">{{ h.unrealizedPnlPercent | pct }}
                  <div class="small">{{ h.unrealizedPnl | money }}</div></div>
              </div>

              <div class="kv">
                <div><span>Khối lượng</span><b>{{ h.quantity | vol }}</b></div>
                <div><span>Khả dụng / chờ về</span><b>{{ h.available | vol }} / {{ h.pending | vol }}</b></div>
                <div><span>Giá vốn</span><b>{{ h.avgPrice | money }}</b></div>
                <div><span>Giá hiện tại</span><b>{{ h.marketPrice | money }}</b></div>
                <div><span>Giá trị</span><b>{{ h.marketValue | money }}</b></div>
                <div><span>Ngày mua</span><b>{{ h.openedAt ? (h.openedAt | date:'dd/MM') : '—' }}
                  @if (h.openedAt) { <span class="muted">({{ daysHeld(h) }}{{ h.horizonDays ? '/' + h.horizonDays : '' }} ngày)</span> }</b></div>
              </div>

              @if (h.pendingLots.length) {
                <div class="small wait">⏳ @for (l of h.pendingLots; track $index) { {{ l.quantity | vol }} cp về {{ l.settleAt | date:'HH:mm dd/MM' }}{{ $last ? '' : ', ' }} }</div>
              }

              @if (h.stopPrice || h.targetPrice) {
                <div class="range">
                  <div class="labels small">
                    <span class="c-down">✂ {{ h.stopPrice ? (h.stopPrice | money) : '—' }}
                      @if (h.stopPrice) { ({{ dist(h.stopPrice, h.marketPrice) | pct }}) }</span>
                    <span class="c-up">🎯 {{ h.targetPrice ? (h.targetPrice | money) : '—' }}
                      @if (h.targetPrice) { ({{ dist(h.targetPrice, h.marketPrice) | pct }}) }</span>
                  </div>
                  <div class="bar"><div class="cost" [style.left.%]="pos(h, h.avgPrice)" title="Giá vốn"></div>
                    <div class="now" [style.left.%]="pos(h, h.marketPrice)" title="Giá hiện tại"></div></div>
                </div>
              }

              @if (h.thesis) { <div class="thesis">💡 {{ h.thesis }}</div> }
              <div class="row links small">
                <a (click)="filterSymbol(h.symbol, 'trades')">🧾 Lệnh {{ h.symbol }}</a>
                <a (click)="filterSymbol(h.symbol, 'activity')">📜 Nhật ký {{ h.symbol }}</a>
              </div>
            </div>
          } @empty {
            <div class="card empty">AI đang giữ 100% tiền mặt, chưa nắm giữ cổ phiếu nào.</div>
          }
        </div>
      }

      <!-- LỊCH SỬ LỆNH -->
      @if (tab() === 'positions') { <app-positions kind="ai" [bot]="bot()" /> }

      @if (tab() === 'trades') {
        <div class="card filters">
          <label>Mã
            <select class="input" [value]="tq().symbol ?? ''" (change)="setTq({ symbol: val($event) })">
              <option value="">Tất cả</option>
              @for (s of trades()?.symbols ?? []; track s) { <option [value]="s">{{ s }}</option> }
            </select></label>
          <label>Chiều
            <select class="input" [value]="tq().side ?? ''" (change)="setTq({ side: val($event) })">
              <option value="">Mua & bán</option><option value="buy">Mua</option><option value="sell">Bán</option>
            </select></label>
          <label>Nguồn lệnh
            <select class="input" [value]="tq().source ?? ''" (change)="setTq({ source: val($event) })">
              <option value="">Tất cả</option><option value="ai">AI quyết định</option><option value="stop">Cắt lỗ/chốt lời tự động</option>
            </select></label>
          <label>Từ ngày <input class="input" type="date" [value]="tq().from ?? ''" (change)="setTq({ from: val($event) })"></label>
          <label>Đến ngày <input class="input" type="date" [value]="tq().to ?? ''" (change)="setTq({ to: val($event) })"></label>
          <button class="btn btn-sm" (click)="resetTq()">Xoá lọc</button>
        </div>

        @if (trades(); as t) {
          <div class="sum">
            <div><span>Lệnh mua</span><b>{{ t.summary.buys }}</b><em>{{ t.summary.buyValue | money }}</em></div>
            <div><span>Lệnh bán</span><b>{{ t.summary.sells }}</b><em>{{ t.summary.sellValue | money }}</em></div>
            <div><span>Lãi/lỗ đã chốt</span><b [class]="cls(t.summary.realizedPnl)">{{ t.summary.realizedPnl | money }}</b>
              <em>{{ t.summary.closedTrades }} lần bán</em></div>
            <div><span>Tỷ lệ thắng</span><b>{{ t.summary.closedTrades ? (t.summary.winRate | pct:false) : '—' }}</b>
              <em>{{ t.summary.wins }} lần lãi</em></div>
            <div><span>Phí + thuế</span><b>{{ t.summary.fees | money }}</b></div>
          </div>

          <div class="card scroll">
            <table class="tbl">
              <thead><tr>
                <th>Thời gian</th><th>Lệnh</th><th>Mã</th><th class="num">KL</th><th class="num">Giá khớp</th>
                <th class="num">Giá trị</th><th class="num">Phí+thuế</th><th class="num">Lãi/lỗ chốt</th>
                <th>Nguồn</th><th>T+2</th><th>Lý do</th>
              </tr></thead>
              <tbody>
                @for (r of t.items; track r.trade.id) {
                  <tr>
                    <td class="muted">{{ r.trade.createdAt | date:'HH:mm:ss dd/MM/yy' }}</td>
                    <td><span class="badge" [class.up]="r.trade.side === 'Buy'" [class.down]="r.trade.side === 'Sell'">{{ r.trade.side === 'Buy' ? 'MUA' : 'BÁN' }}</span></td>
                    <td><a class="sym-link" (click)="setTq({ symbol: r.trade.symbol })">{{ r.trade.symbol }}</a></td>
                    <td class="num">{{ r.trade.quantity | vol }}</td>
                    <td class="num">{{ r.trade.price | money }}</td>
                    <td class="num">{{ r.trade.price * r.trade.quantity | money }}</td>
                    <td class="num muted">{{ r.trade.fee | money }}</td>
                    <td class="num" [class]="r.trade.realizedPnl == null ? '' : cls(r.trade.realizedPnl)">
                      {{ r.trade.realizedPnl == null ? '—' : (r.trade.realizedPnl | money) }}</td>
                    <td class="small">
                      @switch (r.source) {
                        @case ('stop') { <span class="badge warn">✂ Tự động</span> }
                        @case ('ai') { <span class="badge ai">🤖 {{ phase(r.phase) }}</span> }
                        @default { <span class="badge">Thủ công</span> }
                      }
                    </td>
                    <td class="small">@if (isPending(r.trade.settleAt)) { <span class="wait">⏳ {{ r.trade.settleAt | date:'dd/MM' }}</span> } @else { <span class="muted">✓</span> }</td>
                    <td class="note">{{ r.trade.note }}</td>
                  </tr>
                } @empty { <tr><td colspan="11" class="empty">Không có lệnh nào khớp bộ lọc.</td></tr> }
              </tbody>
            </table>
          </div>
          @if (t.total > t.pageSize) {
            <div class="pager">
              <button class="btn btn-sm" [disabled]="t.page <= 1" (click)="setTq({ page: t.page - 1 }, false)">‹ Trước</button>
              <span class="muted small">Trang {{ t.page }} / {{ pages(t.total, t.pageSize) }}</span>
              <button class="btn btn-sm" [disabled]="t.page >= pages(t.total, t.pageSize)" (click)="setTq({ page: t.page + 1 }, false)">Sau ›</button>
            </div>
          }
        } @else { <div class="card empty">Đang tải…</div> }
      }

      <!-- NHẬT KÝ HOẠT ĐỘNG -->
      @if (tab() === 'activity') {
        <div class="card filters">
          <div class="chips">
            @for (ty of types; track ty.id) {
              <button class="chip" [class.on]="aTypes().has(ty.id)" (click)="toggleType(ty.id)">
                {{ ty.icon }} {{ ty.label }} <b>{{ activity()?.counts?.[ty.id] ?? 0 }}</b></button>
            }
          </div>
          <label>Mã <input class="input sym-in" [value]="aq().symbol ?? ''" placeholder="VD: FPT" (change)="setAq({ symbol: val($event) })"></label>
          <label>Từ ngày <input class="input" type="date" [value]="aq().from ?? ''" (change)="setAq({ from: val($event) })"></label>
          <label>Đến ngày <input class="input" type="date" [value]="aq().to ?? ''" (change)="setAq({ to: val($event) })"></label>
          <button class="btn btn-sm" (click)="resetAq()">Xoá lọc</button>
        </div>
        <p class="muted small">Mặc định hiện 7 ngày gần nhất (tối đa 92 ngày mỗi lần xem).</p>

        <div class="timeline">
          @for (a of activityItems(); track $index) {
            @if (newDay(a, $index)) { <div class="day">{{ dow(a.time) }}, {{ a.time | date:'dd/MM/yyyy' }}</div> }
            <div class="ev" [class]="'lv-' + a.level">
              <div class="time">{{ a.time | date:'HH:mm' }}</div>
              <div class="dot">{{ icon(a.type) }}</div>
              <div class="body">
                <div class="title">{{ a.title }}</div>
                @if (a.detail) { <div class="detail" [class.clamp]="!expanded().has($index)" (click)="toggleExpand($index)">{{ a.detail }}</div> }
                @if (a.decisions?.length) {
                  <div class="decs">
                    @for (d of a.decisions; track $index) {
                      <div class="dec" [class.fail]="!d.executed">
                        <span class="badge" [class.up]="d.action.toLowerCase() === 'buy'" [class.down]="d.action.toLowerCase() === 'sell'">{{ action(d.action) }}</span>
                        <b>{{ d.symbol }}</b> {{ d.quantity ? (d.quantity | vol) : '' }}
                        <span class="muted">— {{ d.reason }}</span>
                        @if (d.error) { <span class="c-down"> ({{ d.error }})</span> }
                      </div>
                    }
                  </div>
                }
              </div>
            </div>
          } @empty { <div class="card empty">{{ activity() ? 'Không có hoạt động nào trong khoảng này.' : 'Đang tải…' }}</div> }
        </div>
        @if (activity(); as ac) {
          @if (ac.total > activityItems().length) {
            <div class="pager"><button class="btn btn-sm" (click)="moreActivity()">Tải thêm ({{ ac.total - activityItems().length }} mục)</button></div>
          }
        }
      }
    }
  `,
  styles: [`
    .paused { display: flex; justify-content: space-between; align-items: center; gap: 12px; padding: 10px 14px; margin: 10px 0; border: 1px solid #ef4444; border-radius: 10px; background: color-mix(in srgb, #ef4444 12%, transparent); }
    .head h2 { margin: 0; } .small { font-size: 12px; }
    .bots { display: grid; grid-template-columns: repeat(auto-fill, minmax(230px, 1fr)); gap: 12px; margin: 14px 0; }
    .bot { text-align: left; cursor: pointer; color: inherit; border-left: 4px solid var(--c); }
    .bot.active { outline: 2px solid var(--c); }
    .bot .eq { font-size: 20px; font-weight: 600; margin-top: 6px; font-variant-numeric: tabular-nums; }
    .overview .stats { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 16px; }
    @media (max-width: 1000px) { .overview .stats { grid-template-columns: 1fr 1fr; } }
    .value.sm { font-size: 16px; }
    .actions { margin-top: 14px; flex-wrap: wrap; } .actions a { text-decoration: none; }
    .tabs { display: flex; gap: 6px; margin: 16px 0 12px; border-bottom: 1px solid var(--border); }
    .tabs button { background: none; border: none; color: var(--muted); padding: 10px 14px; cursor: pointer; font-size: 14px; border-bottom: 2px solid transparent; }
    .tabs button.active { color: var(--text); border-bottom-color: var(--accent); font-weight: 600; }

    .alloc { display: flex; height: 26px; border-radius: 6px; overflow: hidden; margin: 8px 0; background: var(--panel-2); }
    .seg { display: flex; align-items: center; justify-content: center; font-size: 11px; font-weight: 600; color: #fff; overflow: hidden; }
    .legend { display: flex; flex-wrap: wrap; gap: 12px; font-size: 12px; color: var(--muted); }
    .legend i { display: inline-block; width: 10px; height: 10px; border-radius: 2px; margin-right: 4px; }

    .holdings { display: grid; grid-template-columns: repeat(auto-fill, minmax(360px, 1fr)); gap: 12px; margin-top: 12px; }
    .hold { border-top: 3px solid var(--c); }
    .sym { font-size: 20px; font-weight: 700; color: var(--text); text-decoration: none; }
    .pnl { text-align: right; font-weight: 600; font-size: 18px; }
    .kv { display: grid; grid-template-columns: 1fr 1fr; gap: 6px 16px; margin: 12px 0 6px; }
    .kv div { display: flex; justify-content: space-between; font-size: 13px; } .kv span { color: var(--muted); white-space: nowrap; margin-right: 8px; }
    .kv b { font-weight: 500; font-variant-numeric: tabular-nums; text-align: right; }
    .wait { color: #f59e0b; }
    .range { margin: 10px 0; } .labels { display: flex; justify-content: space-between; margin-bottom: 4px; }
    .bar { position: relative; height: 8px; border-radius: 4px; background: linear-gradient(90deg, var(--down), var(--panel-2) 45%, var(--panel-2) 55%, var(--up)); }
    .bar .now, .bar .cost { position: absolute; top: -4px; width: 4px; height: 16px; border-radius: 2px; transform: translateX(-2px); }
    .bar .now { background: var(--text); } .bar .cost { background: var(--muted); opacity: .7; }
    .thesis { font-size: 13px; color: var(--muted); border-left: 2px solid var(--border); padding-left: 8px; margin-top: 8px; white-space: pre-wrap; }
    .links { margin-top: 10px; gap: 16px; } .links a, .sym-link { cursor: pointer; color: var(--accent); }

    .filters { display: flex; flex-wrap: wrap; gap: 12px; align-items: flex-end; }
    .filters label { font-size: 12px; color: var(--muted); display: flex; flex-direction: column; gap: 4px; min-width: 140px; }
    .filters .input { padding: 6px 10px; } .sym-in { width: 110px; }
    .sum { display: grid; grid-template-columns: repeat(5, minmax(0, 1fr)); gap: 12px; margin: 12px 0; }
    @media (max-width: 1000px) { .sum { grid-template-columns: 1fr 1fr; } }
    .sum div { background: var(--panel); border: 1px solid var(--border); border-radius: var(--radius); padding: 10px 12px; display: flex; flex-direction: column; }
    .sum span { color: var(--muted); font-size: 12px; } .sum b { font-size: 18px; font-variant-numeric: tabular-nums; } .sum em { font-style: normal; color: var(--muted); font-size: 12px; }
    .note { white-space: normal; min-width: 260px; color: var(--muted); font-size: 12px; }
    .badge.warn { color: #f59e0b; border-color: rgba(245,158,11,.4); }
    .pager { display: flex; justify-content: center; align-items: center; gap: 12px; margin: 12px 0; }

    .chips { display: flex; flex-wrap: wrap; gap: 6px; width: 100%; }
    .chip { background: var(--panel-2); border: 1px solid var(--border); color: var(--muted); border-radius: 999px; padding: 4px 10px; cursor: pointer; font-size: 12px; }
    .chip.on { color: var(--text); border-color: var(--accent); background: color-mix(in srgb, var(--accent) 15%, transparent); }
    .chip b { margin-left: 4px; }
    .timeline { margin-top: 8px; }
    .day { font-weight: 600; margin: 18px 0 8px; color: var(--muted); font-size: 13px; text-transform: uppercase; }
    .ev { display: grid; grid-template-columns: 52px 32px 1fr; gap: 8px; padding: 10px 12px; background: var(--panel); border: 1px solid var(--border); border-left: 3px solid var(--border); border-radius: 8px; margin-bottom: 6px; }
    .ev.lv-success { border-left-color: var(--up); } .ev.lv-error { border-left-color: var(--down); }
    .ev.lv-warn { border-left-color: #f59e0b; } .ev.lv-info { border-left-color: var(--accent); }
    .ev .time { color: var(--muted); font-variant-numeric: tabular-nums; font-size: 13px; padding-top: 1px; }
    .ev .dot { font-size: 16px; } .ev .title { font-weight: 600; font-size: 14px; }
    .ev .detail { font-size: 13px; color: var(--muted); margin-top: 4px; white-space: pre-wrap; cursor: pointer; }
    .ev .detail.clamp { display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
    .decs { margin-top: 6px; display: flex; flex-direction: column; gap: 3px; }
    .dec { font-size: 12px; } .dec.fail { opacity: .6; }
  `],
})
export class AiManagerComponent implements OnInit, OnDestroy {
  private api = inject(ApiService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private timer?: ReturnType<typeof setInterval>;

  cls = signClass;
  types = TYPES;

  bots = signal<AiBot[]>([]);
  portfolios = signal<Record<string, Portfolio>>({});
  session = signal<MarketSession | null>(null);
  bot = signal('');
  tab = signal<Tab>('holdings');

  trades = signal<TradePage | null>(null);
  tq = signal<TradeQuery>({ page: 1, pageSize: 50 });

  activity = signal<ActivityPage | null>(null);
  activityItems = signal<Activity[]>([]);
  aq = signal<ActivityQuery>({ page: 1, pageSize: 50 });
  aTypes = signal<Set<string>>(new Set());
  expanded = signal<Set<number>>(new Set());

  running = signal(false);
  runMsg = signal('');
  runErr = signal(false);

  activeBot = computed(() => this.bots().find(b => b.id === this.bot()));
  current = computed(() => this.portfolios()[this.bot()] ?? null);
  stockValue = computed(() => (this.current()?.holdings ?? []).reduce((s, h) => s + h.marketValue, 0));
  unrealized = computed(() => (this.current()?.holdings ?? []).reduce((s, h) => s + h.unrealizedPnl, 0));
  allocation = computed(() => {
    const p = this.current();
    if (!p || p.equity <= 0) return [];
    const list = p.holdings.map((h, i) => ({ symbol: h.symbol, pct: h.marketValue / p.equity * 100, color: this.color(i) }));
    list.push({ symbol: 'Tiền', pct: Math.max(0, p.cash / p.equity * 100), color: '#475569' });
    return list;
  });
  nextRun = computed(() => {
    const p = this.current(), s = this.session();
    if (!p || !s) return '—';
    if (!p.autoTrade) return 'đang tắt tự động';
    const slots = [...(p.config?.schedule ?? [])].sort();
    if (!slots.length) return 'chưa đặt lịch';
    const now = s.timeVn.substring(11, 16);
    const today = s.timeVn.substring(0, 10);
    const later = slots.find(t => t > now);
    if (later && s.session !== 'Ngày nghỉ') return `${later} hôm nay`;
    const d = s.nextTradingDay > today ? s.nextTradingDay : today;
    return `${slots[0]} ngày ${d.substring(8, 10)}/${d.substring(5, 7)}`;
  });

  ngOnInit() {
    const qp = this.route.snapshot.queryParamMap;
    const t = qp.get('tab') as Tab | null;
    if (t) this.tab.set(t);
    this.api.aiBots().subscribe(bots => {
      this.bots.set(bots);
      const want = qp.get('bot');
      this.selectBot(bots.find(b => b.id === want)?.id ?? bots.find(b => b.active)?.id ?? bots[0]?.id ?? '');
      this.loadPortfolios();
    });
    this.api.session().subscribe(s => this.session.set(s));
    this.timer = setInterval(() => this.refresh(), 30_000);
  }

  ngOnDestroy() { clearInterval(this.timer); }

  private loadPortfolios() {
    const bots = this.bots();
    if (!bots.length) return;
    forkJoin(Object.fromEntries(bots.map(b => [b.id, this.api.aiPortfolio(b.id)]))).subscribe(r => this.portfolios.set(r));
  }

  /** Cập nhật định kỳ: danh mục, phiên, và tab đang xem (giữ nguyên bộ lọc). */
  private refresh() {
    this.loadPortfolios();
    this.api.session().subscribe(s => this.session.set(s));
    if (this.tab() === 'trades') this.loadTrades();
    if (this.tab() === 'activity' && (this.aq().page ?? 1) === 1) this.loadActivity();
  }

  selectBot(id: string) {
    this.bot.set(id);
    this.trades.set(null);
    this.activity.set(null);
    this.activityItems.set([]);
    this.runMsg.set('');
    this.syncUrl();
    this.loadTab();
  }

  setTab(t: Tab) { this.tab.set(t); this.syncUrl(); this.loadTab(); }

  private syncUrl() {
    this.router.navigate([], { queryParams: { bot: this.bot(), tab: this.tab() }, replaceUrl: true });
  }

  private loadTab() {
    if (!this.bot()) return;
    if (this.tab() === 'trades') this.loadTrades();
    if (this.tab() === 'activity') this.loadActivity();
    if (this.tab() === 'holdings' && !this.trades()) this.loadTrades(); // để hiện số lệnh trên tab
  }

  // ----- Lịch sử lệnh -----
  loadTrades() {
    const bot = this.bot();
    this.api.historyTrades(bot, this.tq()).subscribe(t => { if (bot === this.bot()) this.trades.set(t); });
  }
  setTq(patch: Partial<TradeQuery>, resetPage = true) {
    this.tq.update(q => ({ ...q, ...patch, ...(resetPage ? { page: 1 } : {}) }));
    this.loadTrades();
  }
  resetTq() { this.tq.set({ page: 1, pageSize: 50 }); this.loadTrades(); }

  // ----- Nhật ký -----
  loadActivity(append = false) {
    const bot = this.bot();
    const q = { ...this.aq(), types: [...this.aTypes()].join(',') };
    this.api.historyActivity(bot, q).subscribe(a => {
      if (bot !== this.bot()) return;
      this.activity.set(a);
      this.activityItems.set(append ? [...this.activityItems(), ...a.items] : a.items);
      if (!append) this.expanded.set(new Set());
    });
  }
  setAq(patch: Partial<ActivityQuery>) { this.aq.update(q => ({ ...q, ...patch, page: 1 })); this.loadActivity(); }
  resetAq() { this.aq.set({ page: 1, pageSize: 50 }); this.aTypes.set(new Set()); this.loadActivity(); }
  moreActivity() { this.aq.update(q => ({ ...q, page: (q.page ?? 1) + 1 })); this.loadActivity(true); }
  toggleType(id: string) {
    const s = new Set(this.aTypes());
    s.has(id) ? s.delete(id) : s.add(id);
    this.aTypes.set(s);
    this.aq.update(q => ({ ...q, page: 1 }));
    this.loadActivity();
  }
  toggleExpand(i: number) {
    const s = new Set(this.expanded());
    s.has(i) ? s.delete(i) : s.add(i);
    this.expanded.set(s);
  }

  filterSymbol(symbol: string, tab: 'trades' | 'activity') {
    if (tab === 'trades') this.tq.set({ page: 1, pageSize: 50, symbol });
    else this.aq.set({ page: 1, pageSize: 50, symbol, from: this.daysAgo(92) });
    this.setTab(tab);
  }

  pausedText(until: string) {
    const d = new Date(until);
    return d.getFullYear() >= 2099 ? 'cho tới khi bạn bật lại' : 'tới ' + d.toLocaleString('vi-VN', { hour: '2-digit', minute: '2-digit', day: '2-digit', month: '2-digit' });
  }

  resume() {
    this.api.aiResume(this.bot()).subscribe({
      next: () => { this.runErr.set(false); this.runMsg.set('Đã bật lại AI.'); this.refresh(); },
      error: e => { this.runErr.set(true); this.runMsg.set(e?.error?.message ?? 'Không bật lại được'); },
    });
  }

  runNow() {
    this.running.set(true);
    this.runMsg.set('');
    this.api.aiRun(this.bot()).subscribe({
      next: r => {
        this.running.set(false);
        const done = r.decisions.filter(d => d.executed).length;
        const err = !!r.error && !r.error.startsWith('ℹ') && !r.error.startsWith('Dùng lại');
        this.runErr.set(err);
        this.runMsg.set(err ? r.error! : `Xong: ${done}/${r.decisions.length} lệnh khớp. ${r.error ?? ''}`);
        this.refresh();
        if (this.tab() !== 'activity') this.loadTrades();
      },
      error: e => { this.running.set(false); this.runErr.set(true); this.runMsg.set(e?.error?.message ?? 'Lỗi khi chạy AI'); },
    });
  }

  // ----- Hiển thị -----
  color(i: number) { return PALETTE[i % PALETTE.length]; }
  cashPct(p: Portfolio) { return p.equity > 0 ? p.cash / p.equity * 100 : 100; }
  weight(h: Holding) { const e = this.current()?.equity ?? 0; return e > 0 ? h.marketValue / e * 100 : 0; }
  dist(level: number, price: number) { return price > 0 ? (level - price) / price * 100 : 0; }
  daysHeld(h: Holding) { return h.openedAt ? Math.max(0, Math.floor((Date.now() - new Date(h.openedAt).getTime()) / 86_400_000)) : 0; }
  /** Vị trí (0–100%) của một mức giá trên thanh cắt lỗ → mục tiêu. */
  pos(h: Holding, price: number) {
    const lo = h.stopPrice ?? Math.min(h.avgPrice, h.marketPrice) * 0.95;
    const hi = h.targetPrice ?? Math.max(h.avgPrice, h.marketPrice) * 1.05;
    return hi > lo ? Math.min(100, Math.max(0, (price - lo) / (hi - lo) * 100)) : 50;
  }
  isPending(settleAt: string) { return new Date(settleAt).getTime() > Date.now(); }
  pages(total: number, size: number) { return Math.max(1, Math.ceil(total / size)); }
  phase(id: string | null) { return id ? PHASES[id] ?? id : 'AI'; }
  icon(type: string) { return TYPES.find(t => t.id === type)?.icon ?? '•'; }
  action(a: string) { return ({ buy: 'MUA', sell: 'BÁN', hold: 'GIỮ' } as Record<string, string>)[a.toLowerCase()] ?? a; }
  dow(t: string) { return ['Chủ nhật', 'Thứ 2', 'Thứ 3', 'Thứ 4', 'Thứ 5', 'Thứ 6', 'Thứ 7'][new Date(t).getDay()]; }
  newDay(a: Activity, i: number) {
    if (i === 0) return true;
    return new Date(this.activityItems()[i - 1].time).toDateString() !== new Date(a.time).toDateString();
  }
  val(e: Event) { return (e.target as HTMLInputElement).value || undefined; }
  private daysAgo(n: number) { const d = new Date(Date.now() - n * 86_400_000); return d.toISOString().substring(0, 10); }
}
