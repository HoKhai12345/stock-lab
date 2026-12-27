import { AfterViewInit, Component, ElementRef, OnDestroy, effect, input, viewChild } from '@angular/core';
import {
  ColorType, CrosshairMode, IChartApi, IPriceLine, ISeriesApi, LineStyle, Time, UTCTimestamp, createChart,
} from 'lightweight-charts';
import { Candle, ChartData, ChartTrade, EquityPoint, EquitySeries } from '../core/models';

const BASE_OPTIONS = {
  layout: { background: { type: ColorType.Solid, color: 'transparent' }, textColor: '#8b949e' },
  grid: { vertLines: { color: '#1f2630' }, horzLines: { color: '#1f2630' } },
  rightPriceScale: { borderColor: '#2a3240' },
  timeScale: { borderColor: '#2a3240' },
  autoSize: true,
};

/** Biểu đồ nến + khối lượng */
@Component({
  selector: 'app-candle-chart',
  standalone: true,
  template: `<div #host class="chart"></div>`,
  styles: [`.chart { width: 100%; height: 420px; }`],
})
export class CandleChartComponent implements AfterViewInit, OnDestroy {
  candles = input<Candle[]>([]);
  private host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private chart?: IChartApi;
  private series?: ISeriesApi<'Candlestick'>;
  private volume?: ISeriesApi<'Histogram'>;
  private fitted = false;

  constructor() {
    effect(() => this.render(this.candles()));
  }

  ngAfterViewInit() {
    this.chart = createChart(this.host().nativeElement, BASE_OPTIONS);
    this.series = this.chart.addCandlestickSeries({
      upColor: '#22c55e', downColor: '#ef4444', borderVisible: false,
      wickUpColor: '#22c55e', wickDownColor: '#ef4444',
    });
    this.volume = this.chart.addHistogramSeries({ priceScaleId: 'vol', priceFormat: { type: 'volume' } });
    this.chart.priceScale('vol').applyOptions({ scaleMargins: { top: 0.8, bottom: 0 } });
    this.render(this.candles());
  }

  private render(data: Candle[]) {
    if (!this.series || !this.volume || data.length === 0) return;
    this.series.setData(data.map(c => ({
      time: c.date as Time, open: c.open / 1000, high: c.high / 1000, low: c.low / 1000, close: c.close / 1000,
    })));
    this.volume.setData(data.map(c => ({
      time: c.date as Time, value: c.volume, color: c.close >= c.open ? '#22c55e55' : '#ef444455',
    })));
    if (!this.fitted) {
      this.chart?.timeScale().setVisibleLogicalRange({ from: Math.max(0, data.length - 90), to: data.length + 2 });
      this.fitted = true;
    }
  }

  ngOnDestroy() { this.chart?.remove(); }
}

/** Lệch giờ VN (UTC+7) — lightweight-charts hiển thị theo UTC, nên dịch mốc thời gian để trục giờ luôn là giờ VN. */
const VN_OFFSET = 7 * 3600;

/**
 * Biểu đồ đường giá theo khoảng (1D, 5D, 1M, 1Y, 5Y): vùng màu xanh/đỏ theo tăng/giảm so với mốc,
 * đường nét đứt tại mốc so sánh (giá tham chiếu / giá đầu kỳ), khối lượng ở đáy.
 */
@Component({
  selector: 'app-price-line-chart',
  standalone: true,
  template: `<div #host class="chart"></div>`,
  styles: [`.chart { width: 100%; height: 380px; }`],
})
export class PriceLineChartComponent implements AfterViewInit, OnDestroy {
  data = input<ChartData | null>(null);
  /** Lệnh đã khớp (bạn + AI) để đánh dấu điểm mua/bán. */
  trades = input<ChartTrade[]>([]);
  /** Các đường trung bình động cần vẽ, vd [20, 50]. */
  ma = input<number[]>([]);
  private maLines = new Map<number, ISeriesApi<'Line'>>();
  private host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private chart?: IChartApi;
  private area?: ISeriesApi<'Area'>;
  private volume?: ISeriesApi<'Histogram'>;
  private baseLine?: IPriceLine;
  private lastKey = '';

  constructor() {
    effect(() => { this.trades(); this.ma(); this.render(this.data()); });
  }

  ngAfterViewInit() {
    this.chart = createChart(this.host().nativeElement, {
      ...BASE_OPTIONS,
      crosshair: { mode: CrosshairMode.Magnet },
      localization: { priceFormatter: (p: number) => p.toLocaleString('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) },
    });
    this.area = this.chart.addAreaSeries({ lineWidth: 2, priceLineVisible: false });
    this.volume = this.chart.addHistogramSeries({ priceScaleId: 'vol', priceFormat: { type: 'volume' }, lastValueVisible: false, priceLineVisible: false });
    this.chart.priceScale('vol').applyOptions({ scaleMargins: { top: 0.85, bottom: 0 } });
    this.chart.priceScale('right').applyOptions({ scaleMargins: { top: 0.08, bottom: 0.2 } });
    this.render(this.data());
  }

  private render(d: ChartData | null) {
    if (!this.chart || !this.area || !this.volume) return;
    if (!d || d.points.length === 0) {
      this.area.setData([]); this.volume.setData([]); this.area.setMarkers([]);
      for (const l of this.maLines.values()) l.setData([]);
      return;
    }

    const up = d.change >= 0;
    const color = up ? '#22c55e' : '#ef4444';
    this.area.applyOptions({ lineColor: color, topColor: color + '55', bottomColor: color + '05' });
    this.chart.applyOptions({
      timeScale: { ...BASE_OPTIONS.timeScale, timeVisible: d.intraday, secondsVisible: false },
    });

    const seen = new Set<number>();
    const pts = d.points
      .map(p => ({ ...p, t: (Math.floor(new Date(p.time).getTime() / 1000) + VN_OFFSET) as UTCTimestamp }))
      .filter(p => (seen.has(p.t) ? false : (seen.add(p.t), true)))
      .sort((a, b) => a.t - b.t);
    this.area.setData(pts.map(p => ({ time: p.t, value: p.close / 1000 })));
    this.volume.setData(pts.map(p => ({ time: p.t, value: p.volume, color: p.close >= p.open ? '#22c55e44' : '#ef444444' })));

    // Trung bình động (theo số nến của khung đang xem)
    const want = new Set(this.ma());
    for (const [n, line] of this.maLines) if (!want.has(n)) { this.chart.removeSeries(line); this.maLines.delete(n); }
    for (const n of want) {
      let line = this.maLines.get(n);
      if (!line) {
        line = this.chart.addLineSeries({ color: MA_COLORS[n] ?? '#f59e0b', lineWidth: 1, priceLineVisible: false, lastValueVisible: false, crosshairMarkerVisible: false, title: 'MA' + n });
        this.maLines.set(n, line);
      }
      const data: { time: UTCTimestamp; value: number }[] = [];
      let sum = 0;
      pts.forEach((p, i) => {
        sum += p.close;
        if (i >= n) sum -= pts[i - n].close;
        if (i >= n - 1) data.push({ time: p.t, value: sum / n / 1000 });
      });
      line.setData(data);
    }

    // Điểm mua/bán: gắn vào nến gần nhất không sau thời điểm khớp
    const first = pts[0].t, last = pts[pts.length - 1].t;
    const markers = this.trades()
      .map(tr => ({ tr, t: Math.floor(new Date(tr.time).getTime() / 1000) + VN_OFFSET }))
      .filter(x => x.t >= first - 86400 && x.t <= last + 86400 * 7)
      .map(x => {
        let snap = pts[0].t;
        for (const p of pts) { if (p.t <= x.t) snap = p.t; else break; }
        const buy = x.tr.side === 'Buy';
        return {
          time: snap, position: buy ? 'belowBar' as const : 'aboveBar' as const, color: x.tr.color,
          shape: buy ? 'arrowUp' as const : 'arrowDown' as const,
          text: (buy ? 'M ' : 'B ') + x.tr.whoName + ' ' + x.tr.quantity.toLocaleString('vi-VN'),
        };
      })
      .sort((a, b) => a.time - b.time);
    this.area.setMarkers(markers);

    if (this.baseLine) this.area.removePriceLine(this.baseLine);
    this.baseLine = this.area.createPriceLine({
      price: d.basePrice / 1000, color: '#8b949e', lineStyle: LineStyle.Dashed, lineWidth: 1,
      axisLabelVisible: true, title: d.range === '1D' ? 'Tham chiếu' : 'Đầu kỳ',
    });

    // Chỉ căn lại khung khi đổi mã/khoảng (cập nhật định kỳ không làm nhảy khung người dùng đang xem)
    const key = d.symbol + d.range;
    if (key !== this.lastKey) { this.chart.timeScale().fitContent(); this.lastKey = key; }
  }

  ngOnDestroy() { this.chart?.remove(); }
}

const MA_COLORS: Record<number, string> = { 20: '#f59e0b', 50: '#a371f7' };

/** Đường lợi nhuận (%) của nhiều người chơi: bạn + từng AI */
@Component({
  selector: 'app-equity-chart',
  standalone: true,
  template: `<div #host class="chart"></div>`,
  styles: [`.chart { width: 100%; height: 320px; }`],
})
export class EquityChartComponent implements AfterViewInit, OnDestroy {
  series = input<EquitySeries[]>([]);
  initial = input<number>(100_000_000);
  private host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private chart?: IChartApi;
  private lines = new Map<string, ISeriesApi<'Line'>>();
  private fitted = false;

  constructor() {
    effect(() => this.render(this.series()));
  }

  ngAfterViewInit() {
    this.chart = createChart(this.host().nativeElement, {
      ...BASE_OPTIONS,
      timeScale: { ...BASE_OPTIONS.timeScale, timeVisible: true, secondsVisible: false },
    });
    this.render(this.series());
  }

  private render(all: EquitySeries[]) {
    if (!this.chart) return;
    const base = this.initial();
    const toLine = (pts: EquityPoint[]) => {
      const seen = new Set<number>();
      return pts
        .map(p => ({ time: Math.floor(new Date(p.time).getTime() / 1000) as UTCTimestamp, value: +((p.equity - base) / base * 100).toFixed(3) }))
        .filter(p => (seen.has(p.time) ? false : (seen.add(p.time), true)))
        .sort((x, y) => x.time - y.time);
    };
    const names = new Set(all.map(s => s.name));
    for (const [name, line] of this.lines) {
      if (!names.has(name)) { this.chart.removeSeries(line); this.lines.delete(name); }
    }
    for (const s of all) {
      let line = this.lines.get(s.name);
      if (!line) {
        line = this.chart.addLineSeries({ color: s.color, lineWidth: 2, title: s.name });
        if (this.lines.size === 0) {
          line.createPriceLine({ price: 0, color: '#8b949e', lineStyle: LineStyle.Dashed, lineWidth: 1, axisLabelVisible: false, title: 'Vốn' });
        }
        this.lines.set(s.name, line);
      }
      line.setData(toLine(s.points));
    }
    if (!this.fitted && all.some(s => s.points.length > 0)) {
      this.chart.timeScale().fitContent();
      this.fitted = true;
    }
  }

  ngOnDestroy() { this.chart?.remove(); }
}

export interface ValueSeries { name: string; color: string; points: { date: string; value: number }[]; area?: boolean; }

/** Đường giá trị theo ngày (VND) — dùng cho danh mục thật: giá trị thị trường, giá vốn, lãi/lỗ luỹ kế. */
@Component({
  selector: 'app-value-chart',
  standalone: true,
  template: `<div #host class="chart" [style.height.px]="height()"></div>`,
  styles: [`.chart { width: 100%; }`],
})
export class ValueChartComponent implements AfterViewInit, OnDestroy {
  series = input<ValueSeries[]>([]);
  height = input(280);
  private host = viewChild.required<ElementRef<HTMLDivElement>>('host');
  private chart?: IChartApi;
  private lines: ISeriesApi<'Line' | 'Area'>[] = [];

  constructor() { effect(() => this.render(this.series())); }

  ngAfterViewInit() {
    this.chart = createChart(this.host().nativeElement, {
      ...BASE_OPTIONS,
      localization: { priceFormatter: (v: number) => new Intl.NumberFormat('vi-VN', { notation: 'compact', maximumFractionDigits: 2 }).format(v) },
    });
    this.render(this.series());
  }

  private render(all: ValueSeries[]) {
    if (!this.chart) return;
    for (const l of this.lines) this.chart.removeSeries(l);
    this.lines = all.map(s => {
      const line = s.area
        ? this.chart!.addAreaSeries({ lineColor: s.color, topColor: s.color + '55', bottomColor: s.color + '05', lineWidth: 2, title: s.name })
        : this.chart!.addLineSeries({ color: s.color, lineWidth: 2, title: s.name });
      line.setData(s.points.map(p => ({ time: p.date as Time, value: p.value })));
      return line;
    });
    this.chart.timeScale().fitContent();
  }

  ngOnDestroy() { this.chart?.remove(); }
}
