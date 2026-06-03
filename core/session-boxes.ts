/**
 * Session Boxes — Asia / Europe / Pre-EU / Pre-US / US session range rectangles
 * rendered behind the candles, color-coded per session.
 *
 * One of the official TLADe indicators shipped with the terminal. Extracted
 * verbatim from `terminal/components/LWChart.tsx` so the reference always
 * matches what users see in production.
 *
 * Author: TLADe Core Team
 * License: MIT
 */

import type { TLADeIndicator, Candle, ChartContext, DrawTarget } from '../sdk/types';

// ─── Session schedule (ET minutes, 0 = midnight ET) ────────────────────────

const ASIA_START = 18 * 60;      // 18:00 ET
const ASIA_END   = 3 * 60;       // 03:00 ET next day (wraps midnight)
const PRE_EU_START = 3 * 60;     // 03:00 ET
const PRE_EU_END   = 4 * 60;     // 04:00 ET
const EU_START     = 4 * 60;     // 04:00 ET
const PRE_START    = 8 * 60;     // 08:00 ET (Pre-US start)
const USA_START    = 9 * 60 + 30; // 09:30 ET (RTH open)
const USA_END      = 17 * 60;     // 17:00 ET

const SESSION_DEFS = [
  { session: 'Asia',  start: ASIA_START,   end: ASIA_END,    color: '#FF9800' },
  { session: 'PreEU', start: PRE_EU_START, end: PRE_EU_END,  color: '#fbbf24' },
  { session: 'EU',    start: EU_START,     end: PRE_START,   color: '#26A69A' },
  { session: 'Pre',   start: PRE_START,    end: USA_START,   color: '#a855f7' },
  { session: 'US',    start: USA_START,    end: USA_END,     color: '#2962FF' },
] as const;

// ─── ET minutes from a unix-sec timestamp ─────────────────────────────────

function etMinutes(unixSec: number): number {
  const d = new Date(unixSec * 1000);
  // Use Intl to get ET wall-clock minutes (DST-aware).
  const fmt = new Intl.DateTimeFormat('en-US', {
    timeZone: 'America/New_York', hour: 'numeric', minute: 'numeric', hour12: false,
  });
  const parts = fmt.formatToParts(d);
  let h = 0, m = 0;
  for (const p of parts) {
    if (p.type === 'hour') h = parseInt(p.value, 10) || 0;
    if (p.type === 'minute') m = parseInt(p.value, 10) || 0;
  }
  if (h === 24) h = 0;
  return h * 60 + m;
}

// ─── Compute session range boxes from a candle stream ─────────────────────

interface SessionBox {
  startTime: number;
  endTime: number;
  high: number;
  low: number;
  session: string;
  color: string;
}

function computeBoxes(candles: Candle[]): SessionBox[] {
  if (!candles.length) return [];

  const boxMap = new Map<string, SessionBox>();
  let futuresDay = 0;

  for (let i = 0; i < candles.length; i++) {
    const c = candles[i];
    const m = etMinutes(c.time);

    // Futures day boundary: 18:00 ET crossing or > 6h gap.
    if (i > 0) {
      const prevM = etMinutes(candles[i - 1].time);
      const gapHours = (c.time - candles[i - 1].time) / 3600;
      if ((m >= ASIA_START && prevM < ASIA_START) || (gapHours > 6 && m >= ASIA_START)) {
        futuresDay++;
      }
    }

    for (const def of SESSION_DEFS) {
      const inSession = def.start > def.end
        ? (m >= def.start || m < def.end)   // wraps midnight (Asia)
        : (m >= def.start && m < def.end);
      if (!inSession) continue;

      const key = `${def.session}-${futuresDay}`;
      const existing = boxMap.get(key);
      if (existing) {
        existing.high = Math.max(existing.high, c.high);
        existing.low = Math.min(existing.low, c.low);
        existing.startTime = Math.min(existing.startTime, c.time);
        existing.endTime = Math.max(existing.endTime, c.time);
      } else {
        boxMap.set(key, {
          startTime: c.time,
          endTime: c.time,
          high: c.high,
          low: c.low,
          session: def.session,
          color: def.color,
        });
      }
    }
  }

  return [...boxMap.values()].filter(b => b.endTime > b.startTime);
}

// ─── Indicator implementation ──────────────────────────────────────────────

let boxes: SessionBox[] = [];

const indicator: TLADeIndicator = {
  id: 'tlade-session-boxes',
  name: 'Session Boxes',
  description: 'Asia / EU / Pre-EU / Pre-US / US session range rectangles, color-coded behind candles.',
  version: '1.0.0',
  author: 'TLADe Core Team',

  init(_ctx) {
    boxes = [];
  },

  onCandles(candles, _ctx) {
    boxes = computeBoxes(candles);
  },

  draw(target: DrawTarget, ctx: ChartContext) {
    if (!boxes.length) return;
    target.useMediaCoordinateSpace(({ context: g, mediaSize }) => {
      g.save();
      for (const b of boxes) {
        const x1 = ctx.timeToX(b.startTime);
        const x2 = ctx.timeToX(b.endTime);
        const y1 = ctx.priceToY(b.high);
        const y2 = ctx.priceToY(b.low);
        if (x1 == null || x2 == null || y1 == null || y2 == null) continue;
        const left = Math.min(x1, x2);
        const right = Math.max(x1, x2);
        const top = Math.min(y1, y2);
        const bottom = Math.max(y1, y2);
        const w = right - left;
        const h = bottom - top;

        // Fill — soft tint
        g.globalAlpha = 0.10;
        g.fillStyle = b.color;
        g.fillRect(left, top, w, h);

        // Border — dashed
        g.globalAlpha = 0.6;
        g.strokeStyle = b.color;
        g.lineWidth = 1;
        g.setLineDash([3, 3]);
        g.strokeRect(left, top, w, h);
        g.setLineDash([]);

        // Label — top-right corner of each box
        g.globalAlpha = 0.8;
        g.font = 'bold 9px monospace';
        g.textAlign = 'right';
        g.fillStyle = b.color;
        g.fillText(b.session, right - 4, top + 11);
      }
      g.restore();
    });
  },

  destroy() {
    boxes = [];
  },
};

export default indicator;
