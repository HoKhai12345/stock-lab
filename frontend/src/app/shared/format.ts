import { Pipe, PipeTransform } from '@angular/core';

const vnd = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 0 });
const pct = new Intl.NumberFormat('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** Giá hiển thị kiểu bảng điện: 118000 -> 118,00 (nghìn đồng) */
@Pipe({ name: 'price', standalone: true })
export class PricePipe implements PipeTransform {
  transform(v: number | null | undefined): string {
    return v == null ? '' : pct.format(v / 1000);
  }
}

@Pipe({ name: 'money', standalone: true })
export class MoneyPipe implements PipeTransform {
  transform(v: number | null | undefined): string { return v == null ? '' : vnd.format(v); }
}

@Pipe({ name: 'pct', standalone: true })
export class PctPipe implements PipeTransform {
  transform(v: number | null | undefined, sign = true): string {
    if (v == null) return '';
    return (sign && v > 0 ? '+' : '') + pct.format(v) + '%';
  }
}

@Pipe({ name: 'vol', standalone: true })
export class VolumePipe implements PipeTransform {
  transform(v: number | null | undefined): string { return v == null ? '' : vnd.format(v); }
}

/** Màu theo quy ước bảng điện VN: tím trần, xanh lơ sàn, vàng tham chiếu, xanh tăng, đỏ giảm */
export function priceClass(price: number, ref: number, ceiling?: number, floor?: number): string {
  if (ceiling != null && price >= ceiling) return 'c-ceil';
  if (floor != null && price <= floor) return 'c-floor';
  if (price > ref) return 'c-up';
  if (price < ref) return 'c-down';
  return 'c-ref';
}

export function signClass(v: number): string {
  return v > 0 ? 'c-up' : v < 0 ? 'c-down' : 'c-ref';
}

export const SHARED_PIPES = [PricePipe, MoneyPipe, PctPipe, VolumePipe] as const;
