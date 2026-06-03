/**
 * Level Rays — horizontal rays anchored at the bar of origin, projecting to
 * the right edge of the chart. Three sources combined into one renderer:
 *
 *   • POC / VAH / VAL          → ctx.snapshot.indicatorLevels (VP-derived)
 *   • PDH / PDL / PWH / PWL    → ctx.snapshot.technicalLevels (PA-derived)
 *   • BO H1 / H4 / D markers   → ctx.snapshot.bosMarkers (BOS engine output)
 *
 * Each ray draws its label at the right edge with a semi-opaque background
 * pill for readability over candles. When the anchor scrolls past the right
 * edge, the ray hides entirely. When it scrolls past the left edge, it
 * clamps to x=0 (= visually a full-width line).
 *
 * Author: TLADe Core Team
 * License: MIT
 */

import type { TLADeIndicator, ChartContext, DrawTarget } from '../sdk/types';

interface RayItem {
  price: number;
  label: string;
  color: string;
  lineWidth: number;
  lineStyle: 0 | 2 | 4;  // 0=solid, 2=dashed, 4=dotted
  anchorTime: number;
}

function tfTriangles(tf: string, dir: 'bull' | 'bear'): string {
  const t = dir === 'bull' ? '▲' : '▼';
  return tf === 'D' ? `${t}${t}${t}` : tf === 'H4' ? `${t}${t}` : t;
}

function buildItems(ctx: ChartContext): RayItem[] {
  const items: RayItem[] = [];

  // VP-derived levels (POC / VAH / VAL)
  for (const lvl of ctx.snapshot.indicatorLevels) {
    if (lvl.label !== 'POC' && lvl.label !== 'VAH' && lvl.label !== 'VAL') continue;
    if (typeof lvl.anchorTime !== 'number' || lvl.anchorTime <= 0) continue;
    items.push({
      price: lvl.strike,
      label: lvl.label,
      color: lvl.label === 'POC' ? '#fcd34d' : '#f59e0b',
      lineStyle: lvl.label === 'POC' ? 0 : 2,
      lineWidth: lvl.label === 'POC' ? 2 : 1,
      anchorTime: lvl.anchorTime,
    });
  }

  // PA-derived levels (PDH / PDL / PWH / PWL)
  for (const lvl of ctx.snapshot.technicalLevels) {
    if (!['PDH', 'PDL', 'PWH', 'PWL'].includes(lvl.label)) continue;
    if (typeof lvl.anchorTime !== 'number' || lvl.anchorTime <= 0) continue;
    items.push({
      price: lvl.strike,
      label: `${lvl.label} ${lvl.strike.toFixed(2)}`,
      color: '#9ca3af',
      lineStyle: 0,
      lineWidth: 1,
      anchorTime: lvl.anchorTime,
    });
  }

  // BO markers
  const bos = ctx.snapshot.bosMarkers ?? [];
  for (const b of bos) {
    const dir = b.direction === 'bull' ? 'L' : 'S';
    const tri = tfTriangles(b.tf, b.direction);
    const fvg = b.hasFVG ? ' +FVG' : '';
    items.push({
      price: b.price,
      label: `${tri} BO ${dir} ${b.tf}${fvg} ${b.price.toFixed(2)}`,
      color: b.direction === 'bull' ? '#22c55e' : '#ef4444',
      lineStyle: 0,
      lineWidth: 1,
      anchorTime: b.time,
    });
  }

  return items;
}

const indicator: TLADeIndicator = {
  id: 'tlade-level-rays',
  name: 'Level Rays',
  description: 'POC/VAH/VAL + Session levels (PDH/PDL/PWH/PWL) + BO H1/H4/D rays anchored at origin.',
  version: '1.0.0',
  author: 'TLADe Core Team',

  init() {},

  draw(target: DrawTarget, ctx: ChartContext) {
    const items = buildItems(ctx);
    if (!items.length) return;

    target.useMediaCoordinateSpace(({ context: g, mediaSize }) => {
      const chartWidth = mediaSize.width;
      const chartHeight = mediaSize.height;

      g.save();
      g.font = 'bold 10px monospace';
      g.textBaseline = 'middle';

      for (const item of items) {
        const y = ctx.priceToY(item.price);
        if (y == null) continue;
        if (y < 0 || y > chartHeight) continue;

        let anchorX = ctx.timeToX(item.anchorTime);
        if (anchorX == null || anchorX < 0) anchorX = 0;
        if (anchorX >= chartWidth - 4) continue;

        if (item.lineStyle === 2) g.setLineDash([6, 3]);
        else if (item.lineStyle === 4) g.setLineDash([2, 4]);
        else g.setLineDash([]);

        g.strokeStyle = item.color;
        g.lineWidth = item.lineWidth || 1;
        g.globalAlpha = 0.9;

        const labelWidth = g.measureText(item.label).width;
        const labelPad = 6;
        const lineEnd = chartWidth - labelWidth - labelPad * 2;
        if (lineEnd <= anchorX) continue;

        g.beginPath();
        g.moveTo(anchorX, y);
        g.lineTo(lineEnd, y);
        g.stroke();

        // Background pill for the label
        g.setLineDash([]);
        g.globalAlpha = 1.0;
        g.fillStyle = 'rgba(13, 17, 23, 0.85)';
        g.fillRect(lineEnd + labelPad / 2, y - 8, labelWidth + labelPad, 16);

        g.fillStyle = item.color;
        g.fillText(item.label, lineEnd + labelPad, y);
      }

      g.restore();
    });
  },

  destroy() {},
};

export default indicator;
