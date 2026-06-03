/**
 * AVWAP Labels — text-only label on the right edge of the chart for each
 * session AVWAP polyline (Asia / EU / US / US PD), preceded by a dotted ray
 * from the line's last point to the label.
 *
 * This indicator assumes a session-AVWAP engine has already published the
 * last (time, price) pair of each line into `ctx.snapshot` via a convention
 * field. In the TLADe terminal this happens inside the session AVWAP effect
 * — when porting to your own host you'll need an equivalent producer.
 *
 * Label style mirrors the PA-level labels: no background fill, color matches
 * the polyline.
 *
 * Author: TLADe Core Team
 * License: MIT
 */

import type { TLADeIndicator, ChartContext, DrawTarget } from '../sdk/types';

interface LabelItem {
  anchorTime: number;
  price: number;
  color: string;
  label: string;
}

// The producer drops these onto the snapshot under a stable key.
// In the terminal this is wired by the session-AVWAP effect.
interface AvwapTip {
  ts: number;        // unix-sec
  value: number;
  session: 'asia' | 'eu' | 'usa' | 'prevUsa';
}

const SESSION_STYLE: Record<AvwapTip['session'], { color: string; label: string }> = {
  asia:    { color: '#FF9800', label: 'Asia' },
  eu:      { color: '#26A69A', label: 'EU' },
  usa:     { color: '#2962FF', label: 'US' },
  prevUsa: { color: '#2962FF', label: 'US PD' },
};

const indicator: TLADeIndicator = {
  id: 'tlade-avwap-labels',
  name: 'Session AVWAP Labels',
  description: 'Text label + dotted ray on the right edge for each session AVWAP polyline (Asia / EU / US / US PD).',
  version: '1.0.0',
  author: 'TLADe Core Team',

  init() {},

  draw(target: DrawTarget, ctx: ChartContext) {
    const tips = (ctx.snapshot as any).avwapTips as AvwapTip[] | undefined;
    if (!tips || !tips.length) return;

    const items: LabelItem[] = tips.map(t => ({
      anchorTime: t.ts,
      price: t.value,
      color: SESSION_STYLE[t.session].color,
      label: SESSION_STYLE[t.session].label,
    }));

    target.useMediaCoordinateSpace(({ context: g, mediaSize }) => {
      const chartWidth = mediaSize.width;
      const chartHeight = mediaSize.height;

      g.save();
      g.font = 'bold 10px monospace';
      g.textBaseline = 'middle';
      g.textAlign = 'left';

      for (const item of items) {
        const y = ctx.priceToY(item.price);
        if (y == null) continue;
        if (y < 0 || y > chartHeight) continue;

        let anchorX = ctx.timeToX(item.anchorTime);
        if (anchorX == null) continue;
        if (anchorX < 0) anchorX = 0;

        const labelWidth = g.measureText(item.label).width;
        const labelPad = 6;
        const lineEnd = chartWidth - labelWidth - labelPad * 2;
        if (lineEnd <= anchorX) continue;

        // Dotted ray
        g.setLineDash([2, 3]);
        g.strokeStyle = item.color;
        g.lineWidth = 1;
        g.globalAlpha = 0.7;
        g.beginPath();
        g.moveTo(anchorX, y);
        g.lineTo(lineEnd, y);
        g.stroke();

        // Text-only label
        g.setLineDash([]);
        g.globalAlpha = 1.0;
        g.fillStyle = item.color;
        g.fillText(item.label, lineEnd + labelPad, y);
      }
      g.restore();
    });
  },

  destroy() {},
};

export default indicator;
