/** Ô chữ nhật theo % khung chứa (0–100). */
export interface Rect { x: number; y: number; w: number; h: number; }

/**
 * Bố cục treemap "squarified" (Bruls et al.): chia khung thành các ô có diện tích tỷ lệ với giá trị,
 * cố giữ ô gần vuông để dễ đọc. Trả về ô theo đúng thứ tự đầu vào.
 */
export function squarify(values: number[], box: Rect = { x: 0, y: 0, w: 100, h: 100 }): Rect[] {
  const out: Rect[] = new Array(values.length);
  const total = values.reduce((a, b) => a + Math.max(b, 0), 0);
  if (values.length === 0 || total <= 0) return values.map(() => ({ ...box, w: 0, h: 0 }));

  // Diện tích theo đơn vị của khung, xử lý từ lớn → nhỏ
  const scale = (box.w * box.h) / total;
  const items = values.map((v, i) => ({ i, a: Math.max(v, 0) * scale })).sort((p, q) => q.a - p.a);
  let { x, y, w, h } = box;
  let row: { i: number; a: number }[] = [];

  const worst = (r: { a: number }[], side: number) => {
    if (r.length === 0) return Infinity;
    const s = r.reduce((t, it) => t + it.a, 0);
    const max = Math.max(...r.map(it => it.a)), min = Math.min(...r.map(it => it.a));
    return Math.max((side * side * max) / (s * s), (s * s) / (side * side * Math.max(min, 1e-9)));
  };

  const layoutRow = (r: { i: number; a: number }[]) => {
    const s = r.reduce((t, it) => t + it.a, 0);
    if (w >= h) {
      // cột dọc bên trái
      const cw = h > 0 ? s / h : 0;
      let cy = y;
      for (const it of r) { const ch = cw > 0 ? it.a / cw : 0; out[it.i] = { x, y: cy, w: cw, h: ch }; cy += ch; }
      x += cw; w -= cw;
    } else {
      // hàng ngang bên trên
      const rh = w > 0 ? s / w : 0;
      let cx = x;
      for (const it of r) { const rw = rh > 0 ? it.a / rh : 0; out[it.i] = { x: cx, y, w: rw, h: rh }; cx += rw; }
      y += rh; h -= rh;
    }
  };

  for (const it of items) {
    const side = Math.min(w, h);
    if (row.length === 0 || worst([...row, it], side) <= worst(row, side)) row.push(it);
    else { layoutRow(row); row = [it]; }
  }
  if (row.length) layoutRow(row);
  return out;
}

/** Màu ô theo % thay đổi: đỏ ← xám → xanh; độ đậm bão hoà ở ±maxPct. Trần tím, sàn xanh lơ. */
export function heatColor(pct: number, maxPct: number, status: string = ''): string {
  if (status === 'ceiling') return '#a21caf';
  if (status === 'floor') return '#0e7490';
  if (Math.abs(pct) < 0.05) return '#4b5563';
  const t = Math.min(Math.abs(pct) / maxPct, 1);
  const k = 0.25 + 0.75 * t;
  // nội suy từ xám (#4b5563) tới xanh (#16a34a) / đỏ (#dc2626)
  const [r0, g0, b0] = [0x4b, 0x55, 0x63];
  const [r1, g1, b1] = pct > 0 ? [0x16, 0xa3, 0x4a] : [0xdc, 0x26, 0x26];
  const mix = (a: number, b: number) => Math.round(a + (b - a) * k);
  return `rgb(${mix(r0, r1)},${mix(g0, g1)},${mix(b0, b1)})`;
}

/** Bảng màu cho biểu đồ tròn phân bổ. */
export const SLICE_COLORS = ['#4f8cff', '#22c55e', '#f59e0b', '#a371f7', '#ef4444', '#22d3ee', '#ec4899', '#84cc16', '#f97316', '#14b8a6', '#eab308', '#8b5cf6'];

/** Đường SVG cho một lát của biểu đồ vòng (góc tính theo phần [0,1)). */
export function arcPath(start: number, end: number, r = 50, inner = 30, cx = 60, cy = 60): string {
  if (end - start >= 0.9999) end = start + 0.9999;
  const p = (f: number, rad: number) => {
    const a = f * 2 * Math.PI - Math.PI / 2;
    return `${(cx + rad * Math.cos(a)).toFixed(2)} ${(cy + rad * Math.sin(a)).toFixed(2)}`;
  };
  const large = end - start > 0.5 ? 1 : 0;
  return `M ${p(start, r)} A ${r} ${r} 0 ${large} 1 ${p(end, r)} L ${p(end, inner)} A ${inner} ${inner} 0 ${large} 0 ${p(start, inner)} Z`;
}
