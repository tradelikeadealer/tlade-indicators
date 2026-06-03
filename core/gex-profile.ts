/**
 * GEX Profile — horizontal bars at each strike showing Net Gamma Exposure
 * (call − put). Positive net (= dealers long gamma → suppressive) bars
 * point right in bear color; negative net (= dealers short gamma →
 * accelerative) bars point left in bull color.
 *
 * This file ships the Net panel only — the terminal additionally renders
 * a C/P split panel and a Convexity panel behind two extra toggles. Those
 * are intentionally left out of this core reference to keep the indicator
 * readable; copy them from `terminal/components/LWChart.tsx :: GexProfilePrimitive`
 * if you need to reproduce them in your own host.
 *
 * Active-strike filter: when a Set of "top-N by mass" strikes is provided
 * via `ctx.snapshot.activeStrikes`, bars at those strikes render full color;
 * bars OUTSIDE the set render desaturated. Pass null/undefined to color
 * everything normally.
 *
 * Author: TLADe Core Team
 * License: MIT
 */

import type { TLADeIndicator, ChartContext, DrawTarget } from '../sdk/types';

interface ProfileBar {
  strike: number;
  netGex: number;
}

const BULL_RGB = '34, 211, 238';   // cyan-400 — dealers short gamma → accelerative
const BEAR_RGB = '244, 114, 182';  // pink-400 — dealers long gamma → suppressive
const INACTIVE_RGB = '148, 163, 184'; // slate-400 — desaturated for non-active strikes

const indicator: TLADeIndicator = {
  id: 'tlade-gex-profile',
  name: 'GEX Profile',
  description: 'Per-strike Net Gamma Exposure histogram. Positive (bear) right, negative (bull) left.',
  version: '1.0.0',
  author: 'TLADe Core Team',

  toggles: [
    { key: 'opacityPct', label: 'Opacity %', default: true, description: 'Render at 35% opacity (off = 70%).' },
  ],

  init() {},

  draw(target: DrawTarget, ctx: ChartContext) {
    const data = (ctx.snapshot as any).gexProfile as ProfileBar[] | undefined;
    if (!data || !data.length) return;
    const activeStrikes = (ctx.snapshot as any).activeStrikes as Set<number> | null | undefined;
    const opacity = ctx.toggleValue('opacityPct') ? 0.35 : 0.70;

    const isActive = (strike: number): boolean =>
      !activeStrikes ? true : activeStrikes.has(Math.round(strike * 100) / 100);

    target.useMediaCoordinateSpace(({ context: g, mediaSize }) => {
      const chartWidth = mediaSize.width;
      const chartHeight = mediaSize.height;
      const zeroX = chartWidth * 0.5;
      const halfWidth = chartWidth * 0.30;

      // Auto-size bar height based on visible-strike density
      const visible = data.filter(d => {
        const y = ctx.priceToY(d.strike);
        return y != null && y >= -20 && y <= chartHeight + 20;
      });
      const barHeight = visible.length > 50 ? 4 : visible.length > 25 ? 7 : 11;

      let max = 0;
      data.forEach(d => { if (Math.abs(d.netGex) > max) max = Math.abs(d.netGex); });
      if (max <= 0) return;

      g.save();

      // Zero line
      g.strokeStyle = 'rgba(255,255,255,0.08)';
      g.lineWidth = 1;
      g.setLineDash([4, 4]);
      g.beginPath(); g.moveTo(zeroX, 0); g.lineTo(zeroX, chartHeight); g.stroke();
      g.setLineDash([]);

      // Bars
      for (const item of data) {
        const y = ctx.priceToY(item.strike);
        if (y == null || y < -20 || y > chartHeight + 20) continue;
        if (item.netGex === 0) continue;

        const barW = Math.max(2, (Math.abs(item.netGex) / max) * halfWidth);
        const a = 0.4 + (Math.abs(item.netGex) / max) * 0.45;
        const isPos = item.netGex > 0;
        const active = isActive(item.strike);
        const rgb = active ? (isPos ? BEAR_RGB : BULL_RGB) : INACTIVE_RGB;
        const aMul = active ? 1 : 0.4;
        const barX = isPos ? zeroX : zeroX - barW;

        g.fillStyle = `rgba(${rgb}, ${a * opacity * aMul})`;
        g.fillRect(barX, y - barHeight / 2, barW, barHeight);
        g.strokeStyle = `rgba(${rgb}, ${opacity * 0.8 * aMul})`;
        g.lineWidth = 1;
        g.strokeRect(barX, y - barHeight / 2, barW, barHeight);
      }

      g.restore();
    });
  },

  destroy() {},
};

export default indicator;
