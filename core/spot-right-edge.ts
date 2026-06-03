/**
 * Spot Right Edge — a horizontal dotted line across the chart at the live
 * spot price + a yellow right-edge badge showing the numeric value.
 *
 * Updates automatically whenever the spot in the snapshot changes (= every
 * 30s during live, every tick when an IB/CBOE bridge is connected).
 *
 * Author: TLADe Core Team
 * License: MIT
 */

import type { TLADeIndicator, ChartContext, DrawTarget } from '../sdk/types';

const COLOR = '#fbbf24';  // amber-400

const indicator: TLADeIndicator = {
  id: 'tlade-spot-right-edge',
  name: 'Spot Right Edge',
  description: 'Dotted horizontal line + right-edge badge showing the live spot price.',
  version: '1.0.0',
  author: 'TLADe Core Team',

  init() {},

  draw(target: DrawTarget, ctx: ChartContext) {
    const spot = ctx.snapshot.spot;
    if (spot == null || !Number.isFinite(spot) || spot <= 0) return;

    target.useMediaCoordinateSpace(({ context: g, mediaSize }) => {
      const y = ctx.priceToY(spot);
      if (y == null) return;
      const W = mediaSize.width;

      g.save();

      // Dotted horizontal line across the chart
      g.strokeStyle = COLOR;
      g.lineWidth = 1.5;
      g.setLineDash([3, 3]);
      g.beginPath();
      g.moveTo(0, y);
      g.lineTo(W, y);
      g.stroke();
      g.setLineDash([]);

      // Right-edge badge
      const priceText = ctx.ticker === 'SPY' ? spot.toFixed(2) : spot.toFixed(0);
      const text = `SPOT  ${priceText}`;
      g.font = 'bold 10px monospace';
      const textW = g.measureText(text).width;
      const padX = 6;
      const badgeW = textW + padX * 2;
      const badgeH = 16;
      const x = W - badgeW - 4;

      g.fillStyle = COLOR;
      g.fillRect(x, y - badgeH / 2, badgeW, badgeH);
      g.fillStyle = '#0b1120';
      g.textAlign = 'center';
      g.textBaseline = 'middle';
      g.fillText(text, x + badgeW / 2, y);
      g.restore();
    });
  },

  destroy() {},
};

export default indicator;
