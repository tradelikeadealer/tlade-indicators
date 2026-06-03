/**
 * Volume Profile — previous-day VP histogram anchored at the X position of
 * the previous day's open, drawn IN SCALE with the candle dataset.
 *
 * Bars extend rightward from the anchor X for (volume / maxVolume) × MAX_BAR_WIDTH
 * pixels. POC bin is highlighted (stronger alpha). Bars inside the Value Area
 * (VAL..VAH) get a moderately stronger alpha than the surrounding tail.
 *
 * When the anchor (= prev-day open) scrolls off the LEFT edge, the histogram
 * clamps to x=0 so it stays visible alongside its POC/VAH/VAL rays. When the
 * anchor scrolls off the RIGHT edge, the histogram is hidden.
 *
 * Author: TLADe Core Team
 * License: MIT
 */

import type { TLADeIndicator, ChartContext, DrawTarget } from '../sdk/types';

const MAX_BAR_WIDTH_PX = 90;
const BAR_ALPHA = 0.22;
const POC_ALPHA = 0.55;

const indicator: TLADeIndicator = {
  id: 'tlade-volume-profile',
  name: 'Previous Day Volume Profile',
  description: 'Histogram of previous-day volume distribution anchored at PD open, with POC/VAH/VAL emphasis.',
  version: '1.0.0',
  author: 'TLADe Core Team',

  init() {},

  draw(target: DrawTarget, ctx: ChartContext) {
    const profile = ctx.snapshot.vpProfile;
    if (!profile || !profile.bins.length || profile.maxVolume <= 0 || profile.anchorTime <= 0) return;

    target.useMediaCoordinateSpace(({ context: g, mediaSize }) => {
      const chartWidth = mediaSize.width;
      const chartHeight = mediaSize.height;

      let anchorX = ctx.timeToX(profile.anchorTime);
      if (anchorX == null || anchorX < 0) anchorX = 0;
      if (anchorX > chartWidth - 4) return;

      // Bar height: derived from inter-bin pixel spacing at the chart's mid range.
      let barHeight = 4;
      if (profile.bins.length >= 2) {
        const mid = Math.floor(profile.bins.length / 2);
        const y1 = ctx.priceToY(profile.bins[mid].price);
        const y2 = ctx.priceToY(profile.bins[mid - 1].price);
        if (y1 != null && y2 != null) barHeight = Math.max(1, Math.abs(y2 - y1));
      }

      g.save();
      for (const bin of profile.bins) {
        const y = ctx.priceToY(bin.price);
        if (y == null) continue;
        if (y < 0 || y > chartHeight) continue;

        const w = (bin.volume / profile.maxVolume) * MAX_BAR_WIDTH_PX;
        if (w <= 0) continue;

        const isPoc = Math.abs(bin.price - profile.poc) < 1e-6;
        const inValueArea = bin.price >= profile.val && bin.price <= profile.vah;
        const alpha = isPoc ? POC_ALPHA : (inValueArea ? BAR_ALPHA * 1.35 : BAR_ALPHA);
        g.fillStyle = `rgba(245, 158, 11, ${alpha})`;  // amber-500

        g.fillRect(anchorX, y - barHeight / 2, w, barHeight);
      }
      g.restore();
    });
  },

  destroy() {},
};

export default indicator;
