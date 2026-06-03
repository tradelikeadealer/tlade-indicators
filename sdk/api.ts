/**
 * TLADe Indicator SDK — runtime helpers.
 *
 * These are convenience functions you can import from your indicator. They
 * have no side effects on the chart; everything goes through the `ctx` and
 * `target` passed to your lifecycle methods.
 *
 * If a helper isn't in this file but you find yourself writing it for the
 * third time, open an issue — it probably belongs here.
 */

import type { Candle, ChartContext } from './types';

// ─── Math ──────────────────────────────────────────────────────────────────

/** Clamp `v` to the inclusive range [lo, hi]. */
export const clamp = (v: number, lo: number, hi: number): number =>
  Math.max(lo, Math.min(hi, v));

/** Linear interpolation between `a` and `b` at parameter `t` ∈ [0, 1]. */
export const lerp = (a: number, b: number, t: number): number => a + (b - a) * t;

/** Simple moving average over the last `n` closes. Returns NaN if data is short. */
export function sma(candles: Candle[], n: number): number {
  if (candles.length < n) return NaN;
  let sum = 0;
  for (let i = candles.length - n; i < candles.length; i++) sum += candles[i].close;
  return sum / n;
}

/** Exponential moving average over the last `n` closes. */
export function ema(candles: Candle[], n: number): number {
  if (candles.length < n) return NaN;
  const k = 2 / (n + 1);
  let e = candles[candles.length - n].close;
  for (let i = candles.length - n + 1; i < candles.length; i++) {
    e = candles[i].close * k + e * (1 - k);
  }
  return e;
}

/** Wilder's ATR over the last `n` candles. */
export function atr(candles: Candle[], n: number): number {
  if (candles.length < n + 1) return NaN;
  let atrVal = 0;
  for (let i = candles.length - n; i < candles.length; i++) {
    const prev = candles[i - 1];
    const cur = candles[i];
    const tr = Math.max(
      cur.high - cur.low,
      Math.abs(cur.high - prev.close),
      Math.abs(cur.low - prev.close),
    );
    atrVal = i === candles.length - n ? tr : (atrVal * (n - 1) + tr) / n;
  }
  return atrVal;
}

// ─── Bar aggregation ───────────────────────────────────────────────────────

/**
 * Aggregate `candles` into buckets of `targetMinutes`. Anchor is 18:00 ET
 * (Globex futures open) so H4 buckets land on 18/22/02/06/10/14 ET — same
 * convention as the terminal's chart aggregation. For TF ≤ 60min the anchor
 * is a no-op (clock-aligned bucketing).
 */
export function aggregate(candles: Candle[], targetMinutes: number): Candle[] {
  if (!candles.length || targetMinutes <= 5) return candles;
  const stepSec = targetMinutes * 60;
  const isEDT = new Date().getUTCMonth() > 2 && new Date().getUTCMonth() < 10;
  const anchorUtcSec = (isEDT ? 22 : 23) * 3600;
  const anchorOffset = anchorUtcSec % stepSec;

  const out: Candle[] = [];
  let bucket: Candle | null = null;
  let bucketStart = 0;

  for (const c of candles) {
    const slot = Math.floor((c.time - anchorOffset) / stepSec) * stepSec + anchorOffset;
    if (!bucket || slot !== bucketStart) {
      if (bucket) out.push(bucket);
      bucket = { time: slot, open: c.open, high: c.high, low: c.low, close: c.close, volume: c.volume };
      bucketStart = slot;
    } else {
      bucket.high = Math.max(bucket.high, c.high);
      bucket.low = Math.min(bucket.low, c.low);
      bucket.close = c.close;
      bucket.volume += c.volume;
    }
  }
  if (bucket) out.push(bucket);
  return out;
}

// ─── Drawing helpers ───────────────────────────────────────────────────────

/**
 * Draw a horizontal line across the visible chart at `price`, in the given
 * color. Returns `false` if the price is outside the visible Y range.
 */
export function drawHLine(
  g: CanvasRenderingContext2D,
  ctx: ChartContext,
  price: number,
  width: number,
  color: string,
  dash: number[] = [],
): boolean {
  const y = ctx.priceToY(price);
  if (y == null) return false;
  g.save();
  g.strokeStyle = color;
  g.lineWidth = 1;
  g.setLineDash(dash);
  g.beginPath();
  g.moveTo(0, y);
  g.lineTo(width, y);
  g.stroke();
  g.restore();
  return true;
}

/**
 * Draw a horizontal ray from `anchorTime` to the right edge at `price`.
 * Useful for "level born at this candle, projected forward" style markers.
 * Returns `false` if anchor or price is outside the viewport.
 */
export function drawRay(
  g: CanvasRenderingContext2D,
  ctx: ChartContext,
  anchorTime: number,
  price: number,
  chartWidth: number,
  color: string,
  lineWidth = 1,
  dash: number[] = [],
): boolean {
  const y = ctx.priceToY(price);
  if (y == null) return false;
  let x = ctx.timeToX(anchorTime);
  if (x == null) return false;
  if (x < 0) x = 0;
  if (x >= chartWidth - 4) return false;
  g.save();
  g.strokeStyle = color;
  g.lineWidth = lineWidth;
  g.setLineDash(dash);
  g.beginPath();
  g.moveTo(x, y);
  g.lineTo(chartWidth, y);
  g.stroke();
  g.restore();
  return true;
}

/**
 * Draw a filled rectangle from (time1, priceTop) to (time2, priceBottom).
 * Returns `false` if any corner is unrenderable.
 */
export function drawBox(
  g: CanvasRenderingContext2D,
  ctx: ChartContext,
  time1: number,
  time2: number,
  priceTop: number,
  priceBottom: number,
  fill: string,
  stroke?: string,
): boolean {
  const x1 = ctx.timeToX(time1);
  const x2 = ctx.timeToX(time2);
  const y1 = ctx.priceToY(priceTop);
  const y2 = ctx.priceToY(priceBottom);
  if (x1 == null || x2 == null || y1 == null || y2 == null) return false;
  const left = Math.min(x1, x2);
  const top = Math.min(y1, y2);
  const w = Math.abs(x2 - x1);
  const h = Math.abs(y2 - y1);
  g.save();
  g.fillStyle = fill;
  g.fillRect(left, top, w, h);
  if (stroke) {
    g.strokeStyle = stroke;
    g.lineWidth = 1;
    g.strokeRect(left, top, w, h);
  }
  g.restore();
  return true;
}
