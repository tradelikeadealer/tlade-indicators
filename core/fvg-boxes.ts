/**
 * FVG Boxes — Fair Value Gap rectangles emitted by Break-Of-Structure
 * displacements on H1 / H4 / Daily timeframes.
 *
 * Bullish FVG: gap between the H of bar `i-1` and the L of bar `i+1` on a
 * bullish displacement. Bearish FVG: mirror.
 *
 * Mitigated FVGs (price has wicked into the gap) render dimmed. Invalidated
 * FVGs (closed beyond on opposite body) are removed upstream by the engine
 * and never reach this indicator.
 *
 * Author: TLADe Core Team
 * License: MIT
 */

import type { TLADeIndicator, ChartContext, DrawTarget, FVGBox } from '../sdk/types';

const indicator: TLADeIndicator = {
  id: 'tlade-fvg-boxes',
  name: 'FVG Boxes',
  description: 'Fair Value Gap rectangles from BO displacement. Mitigated dim, invalidated auto-hidden.',
  version: '1.0.0',
  author: 'TLADe Core Team',

  init() {},

  draw(target: DrawTarget, ctx: ChartContext) {
    const boxes = ctx.snapshot.fvgBoxes ?? [];
    if (!boxes.length) return;
    target.useMediaCoordinateSpace(({ context: g }) => {
      g.save();
      for (const box of boxes) {
        const x1 = ctx.timeToX(box.startTime);
        const x2 = ctx.timeToX(box.endTime);
        const y1 = ctx.priceToY(box.top);
        const y2 = ctx.priceToY(box.bottom);
        if (x1 == null || x2 == null || y1 == null || y2 == null) continue;
        const left = Math.min(x1, x2);
        const right = Math.max(x1, x2);
        const top = Math.min(y1, y2);
        const bottom = Math.max(y1, y2);
        const w = right - left;
        const h = bottom - top;

        const color = box.direction === 'bull' ? '#22c55e' : '#ef4444';
        const fillAlpha = box.mitigated ? 0.08 : 0.22;
        const strokeAlpha = box.mitigated ? 0.25 : 0.55;

        g.globalAlpha = fillAlpha;
        g.fillStyle = color;
        g.fillRect(left, top, w, h);

        g.globalAlpha = strokeAlpha;
        g.strokeStyle = color;
        g.lineWidth = 1;
        g.setLineDash([2, 3]);
        g.strokeRect(left, top, w, h);
        g.setLineDash([]);

        g.globalAlpha = box.mitigated ? 0.4 : 0.75;
        g.font = 'bold 8px monospace';
        g.textAlign = 'right';
        g.fillStyle = color;
        g.fillText(`FVG ${box.tf}${box.mitigated ? '·m' : ''}`, right - 3, top + 9);
      }
      g.restore();
    });
  },

  destroy() {},
};

export default indicator;
