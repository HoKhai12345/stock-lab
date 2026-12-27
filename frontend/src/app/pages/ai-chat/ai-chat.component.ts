import { DatePipe } from '@angular/common';
import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ApiService, errorMessage } from '../../core/api.service';
import { AiBot, ChatMessage } from '../../core/models';

const SUGGESTIONS = [
  'Bạn đang nắm giữ những mã nào, lãi lỗ ra sao?',
  'Lệnh mua/bán gần nhất của bạn là gì và vì sao?',
  'Kế hoạch hôm nay của bạn là gì?',
  'Tin tức nào quan trọng nhất hôm nay?',
  'Nhận xét danh mục của mình, có mã nào nên cắt lỗ không?',
  'Mã nào bạn đang để mắt tới nhưng chưa mua?',
];

/** Trò chuyện với AI: hỏi về danh mục, lý do mua/bán, nhận định; ghim câu dặn thành chỉ dẫn cho lượt chơi sau. */
@Component({
  selector: 'app-ai-chat',
  standalone: true,
  imports: [DatePipe, RouterLink],
  template: `
    <div class="row space" style="margin-bottom:12px">
      <h1>💬 Trò chuyện với AI</h1>
      @if (bot()) {
        <div class="row" style="gap:8px">
          <a class="btn btn-sm" routerLink="/ai-manager" [queryParams]="{ bot: bot() }">🧭 Xem danh mục {{ activeBot()?.name }}</a>
          <button class="btn btn-sm" (click)="clear()" [disabled]="!messages().length || busy()">🗑 Xoá cuộc trò chuyện</button>
        </div>
      }
    </div>

    <div class="layout">
      <div class="bots">
        @for (b of bots(); track b.id) {
          <button class="bot card" [class.active]="bot() === b.id" [class.off]="!b.active || b.provider === 'heuristic'"
                  [style.--c]="b.color" (click)="select(b.id)"
                  [title]="b.provider === 'heuristic' ? 'AI theo luật, không trò chuyện được' : (b.disabledReason ?? b.model)">
            <span class="dot"></span>
            <span><strong>{{ b.name }}</strong><div class="muted tiny">{{ b.provider === 'heuristic' ? 'theo luật · không chat' : (b.active ? b.model : 'chưa bật') }}</div></span>
          </button>
        }
      </div>

      <div class="card chat">
        <div class="msgs" #scroller>
          @if (!messages().length && !busy()) {
            <div class="hello">
              @if (canChat()) {
                <p>Hỏi <strong>{{ activeBot()?.name }}</strong> bất cứ điều gì về danh mục, lệnh đã đặt, kế hoạch hay tin tức. AI trả lời dựa trên số liệu thật của nó và của bạn.</p>
                <p class="muted small">Muốn AI đổi cách chơi? Gõ lời dặn (vd "đừng mua thêm ngân hàng tuần này"), gửi đi, rồi bấm <b>📌 Ghi thành chỉ dẫn</b> dưới tin nhắn đó.</p>
              } @else if (activeBot()) {
                <p class="c-down">{{ offText() }}</p>
              }
            </div>
          }
          @for (m of messages(); track m.id) {
            <div class="msg" [class.me]="m.role === 'user'" [style.--c]="activeBot()?.color">
              <div class="bubble" [innerHTML]="render(m.content)"></div>
              <div class="meta">
                {{ m.role === 'user' ? 'Bạn' : activeBot()?.name }} · {{ m.createdAt | date:'HH:mm dd/MM' }}
                @if (m.role === 'user' && m.id > 0) {
                  · <a class="pin" (click)="pin(m)" [class.done]="pinned().has(m.id)">{{ pinned().has(m.id) ? '✓ Đã ghi thành chỉ dẫn' : '📌 Ghi thành chỉ dẫn' }}</a>
                }
              </div>
            </div>
          }
          @if (busy()) { <div class="msg"><div class="bubble typing">{{ activeBot()?.name }} đang xem dữ liệu và trả lời<span class="dots">…</span></div></div> }
        </div>

        @if (info()) { <div class="info" [class.c-down]="infoErr()">{{ info() }}</div> }

        @if (canChat()) {
          @if (!messages().length) {
            <div class="chips">
              @for (s of suggestions; track s) { <button class="chip" (click)="send(s)" [disabled]="busy()">{{ s }}</button> }
            </div>
          }
          <form class="composer" (submit)="$event.preventDefault(); send()">
            <textarea class="input" rows="2" [value]="draft()" (input)="draft.set($any($event.target).value)"
                      (keydown.enter)="onEnter($any($event))" maxlength="2000"
                      placeholder="Hỏi {{ activeBot()?.name }}… (Enter để gửi, Shift+Enter xuống dòng)"></textarea>
            <button class="btn btn-primary" type="submit" [disabled]="busy() || !draft().trim()">Gửi</button>
          </form>
        }
      </div>
    </div>
  `,
  styles: [`
    .layout { display: grid; grid-template-columns: 210px 1fr; gap: 14px; align-items: start; }
    .bots { display: flex; flex-direction: column; gap: 8px; }
    .bot { display: flex; gap: 10px; align-items: center; text-align: left; cursor: pointer; padding: 10px 12px; border: 1px solid var(--border); color: var(--text); }
    .bot.active { border-color: var(--c); box-shadow: inset 3px 0 0 var(--c); }
    .bot.off { opacity: .55; }
    .dot { width: 10px; height: 10px; border-radius: 50%; background: var(--c); flex: none; }
    .tiny { font-size: 11px; } .small { font-size: 13px; }
    .chat { display: flex; flex-direction: column; height: calc(100vh - 170px); min-height: 420px; padding: 0; overflow: hidden; }
    .msgs { flex: 1; overflow-y: auto; padding: 16px; display: flex; flex-direction: column; gap: 14px; }
    .hello { max-width: 560px; margin: auto; text-align: center; line-height: 1.6; }
    .msg { display: flex; flex-direction: column; align-items: flex-start; max-width: 82%; }
    .msg.me { align-self: flex-end; align-items: flex-end; }
    .bubble { padding: 10px 14px; border-radius: 12px; background: rgba(255,255,255,.05); border-left: 3px solid var(--c, var(--accent));
              line-height: 1.55; white-space: normal; word-break: break-word; }
    .msg.me .bubble { background: var(--accent); color: #fff; border-left: none; border-bottom-right-radius: 4px; }
    .bubble :is(ul) { margin: 4px 0; padding-left: 20px; }
    .bubble p { margin: 0 0 6px; } .bubble p:last-child { margin: 0; }
    .meta { font-size: 11px; color: var(--muted); margin-top: 4px; }
    .pin { cursor: pointer; color: var(--accent); } .pin.done { color: var(--up, #22c55e); cursor: default; }
    .typing { color: var(--muted); font-style: italic; }
    .dots { animation: blink 1s infinite; } @keyframes blink { 50% { opacity: .2; } }
    .info { padding: 6px 16px; font-size: 13px; color: var(--up, #22c55e); }
    .chips { display: flex; flex-wrap: wrap; gap: 6px; padding: 0 16px 10px; }
    .chip { background: none; border: 1px solid var(--border); color: var(--text); border-radius: 16px; padding: 6px 12px; cursor: pointer; font-size: 13px; }
    .chip:hover { border-color: var(--accent); }
    .composer { display: flex; gap: 8px; padding: 12px 16px; border-top: 1px solid var(--border); }
    .composer textarea { flex: 1; resize: none; font-family: inherit; }
    @media (max-width: 800px) { .layout { grid-template-columns: 1fr; } .bots { flex-direction: row; overflow-x: auto; } }
  `],
})
export class AiChatComponent {
  private api = inject(ApiService);
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private scroller = viewChild<ElementRef<HTMLElement>>('scroller');

  suggestions = SUGGESTIONS;
  bots = signal<AiBot[]>([]);
  bot = signal('');
  messages = signal<ChatMessage[]>([]);
  draft = signal('');
  busy = signal(false);
  info = signal('');
  infoErr = signal(false);
  pinned = signal(new Set<number>());

  activeBot = computed(() => this.bots().find(b => b.id === this.bot()));
  canChat = computed(() => { const b = this.activeBot(); return !!b && b.active && b.provider !== 'heuristic'; });
  offText = computed(() => {
    const b = this.activeBot();
    if (!b) return '';
    return b.provider === 'heuristic'
      ? `${b.name} là AI theo luật, không dùng mô hình ngôn ngữ nên không trò chuyện được.`
      : `${b.name} chưa hoạt động: ${b.disabledReason ?? ''}`;
  });

  constructor() {
    this.api.aiBots().subscribe(bots => {
      this.bots.set(bots);
      const want = this.route.snapshot.queryParamMap.get('bot');
      const first = bots.find(b => b.id === want) ?? bots.find(b => b.active && b.provider !== 'heuristic') ?? bots[0];
      if (first) this.select(first.id);
    });
  }

  select(id: string) {
    if (this.busy()) return;
    this.bot.set(id);
    this.messages.set([]);
    this.info.set('');
    this.pinned.set(new Set());
    this.router.navigate([], { queryParams: { bot: id }, replaceUrl: true });
    this.api.chatHistory(id).subscribe({
      next: m => { if (id === this.bot()) { this.messages.set(m); this.scrollDown(); } },
      error: e => this.showInfo(errorMessage(e), true),
    });
  }

  onEnter(e: KeyboardEvent) {
    if (e.shiftKey) return;
    e.preventDefault();
    this.send();
  }

  send(text?: string) {
    const msg = (text ?? this.draft()).trim();
    const bot = this.bot();
    if (!msg || this.busy() || !bot) return;
    this.busy.set(true);
    this.info.set('');
    // Hiện ngay câu hỏi (id tạm âm), thay bằng bản lưu khi có trả lời
    const temp: ChatMessage = { id: -Date.now(), role: 'user', content: msg, createdAt: new Date().toISOString() };
    this.messages.update(m => [...m, temp]);
    this.draft.set('');
    this.scrollDown();
    this.api.chat(bot, msg).subscribe({
      next: r => {
        this.busy.set(false);
        if (bot !== this.bot()) return;
        this.messages.update(m => [...m.filter(x => x.id !== temp.id), r.question, r.answer]);
        this.scrollDown();
      },
      error: e => {
        this.busy.set(false);
        if (bot !== this.bot()) return;
        this.messages.update(m => m.filter(x => x.id !== temp.id));
        this.draft.set(msg);
        this.showInfo(errorMessage(e), true);
      },
    });
  }

  pin(m: ChatMessage) {
    if (this.pinned().has(m.id)) return;
    this.api.addInstruction(this.bot(), m.content).subscribe({
      next: () => {
        this.pinned.update(s => new Set(s).add(m.id));
        this.showInfo(`Đã thêm vào chỉ dẫn của ${this.activeBot()?.name}. Từ lượt chơi sau AI sẽ làm theo (xem ở Cấu hình AI).`, false);
      },
      error: e => this.showInfo(errorMessage(e), true),
    });
  }

  clear() {
    if (!confirm(`Xoá toàn bộ cuộc trò chuyện với ${this.activeBot()?.name}?`)) return;
    this.api.clearChat(this.bot()).subscribe(() => { this.messages.set([]); this.pinned.set(new Set()); });
  }

  /** Markdown tối giản: escape HTML, **đậm**, *nghiêng*, gạch đầu dòng, xuống dòng. */
  render(text: string): string {
    const esc = text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
    const inline = (s: string) => s.replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/(^|[^*])\*([^*\n]+)\*/g, '$1<i>$2</i>');
    const out: string[] = [];
    let list: string[] = [];
    const flush = () => { if (list.length) { out.push('<ul>' + list.map(l => `<li>${inline(l)}</li>`).join('') + '</ul>'); list = []; } };
    for (const line of esc.split('\n')) {
      const m = line.match(/^\s*(?:[-*•]|\d+\.)\s+(.*)$/);
      if (m) { list.push(m[1]); continue; }
      flush();
      if (line.trim()) out.push(`<p>${inline(line.replace(/^#+\s*/, ''))}</p>`);
    }
    flush();
    return out.join('');
  }

  private showInfo(msg: string, err: boolean) { this.info.set(msg); this.infoErr.set(err); }

  private scrollDown() {
    setTimeout(() => { const el = this.scroller()?.nativeElement; if (el) el.scrollTop = el.scrollHeight; });
  }
}
