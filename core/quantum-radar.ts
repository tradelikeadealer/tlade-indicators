/**
 * Quantum Radar — gradient force-field rendering of each level as a node
 * with a Lagrange band (= zone of dealer influence around the strike) and
 * a bright center-out spine on the strike line itself.
 *
 * Visually inspired by particle physics field maps: bull (attractor) nodes
 * draw in cyan, bear (repulsor / wall) nodes draw in pink. Mass modulates
 * line thickness + gradient peak alpha. Active (top-N by mass) nodes render
 * full color; inactive ones desaturate to slate grey so the chain context
 * stays visible.
 *
 * This is the simplified version: full radar in the terminal also draws
 * column header + extra metadata labels (strike, role, integrity). Port
 * those from `terminal/components/LWChart.tsx :: QuantumRadarPrimitive`
 * if you want feature parity.
 *
 * Author: TLADe Core Team
 * License: MIT
 */

import type { TLADeIndicator, ChartContext, DrawTarget } from '../sdk/types';

const BULL_RGB = '34, 211, 238';
const BEAR_RGB = '244, 114, 182';
const INACTIVE_RGB = '148, 163, 184';

const indicator: TLADeIndicator = {
  id: 'tlade-quantum-radar',
  name: 'Quantum Radar',
  description: 'Force-field rendering of quantum nodes — gradient Lagrange band + center-out spine per strike.',
  version: '1.0.0',
  author: 'TLADe Core Team',

  init() {},

  draw(target: DrawTarget, ctx: ChartContext) {
    const nodes = ctx.snapshot.quantumNodes ?? [];
    if (!nodes.length) return;
    const activeStrikes = (ctx.snapshot as any).activeStrikes as Set<number> | null | undefined;
    const isActive = (strike: number): boolean =>
      !activeStrikes ? true : activeStrikes.has(Math.round(strike * 100) / 100);

    target.useMediaCoordinateSpace(({ context: g, mediaSize }) => {
      const W = mediaSize.width;
      const H = mediaSize.height;
      const fieldW = W * 0.48;

      let maxMass = 0;
      for (const n of nodes) if (n.mass > maxMass) maxMass = n.mass;
      if (maxMass === 0) return;

      // Header
      g.font = 'bold 9px monospace';
      g.textAlign = 'center';
      g.fillStyle = 'rgba(251,191,36,0.18)';
      g.fillText('Psi QUANTUM', fieldW * 0.45, 14);

      // Vertical separator
      g.strokeStyle = 'rgba(255,255,255,0.06)';
      g.lineWidth = 1;
      g.setLineDash([3, 6]);
      g.beginPath(); g.moveTo(fieldW, 0); g.lineTo(fieldW, H); g.stroke();
      g.setLineDash([]);

      for (const node of nodes) {
        const yCtr = ctx.priceToY(node.strike);
        if (yCtr == null || yCtr < -40 || yCtr > H + 40) continue;

        const active = isActive(node.strike);
        const aMul = active ? 1 : 0.35;
        const isWall = node.role === 'REPULSOR';
        const rgb = active ? (isWall ? BEAR_RGB : BULL_RGB) : INACTIVE_RGB;
        const massRatio = node.mass / maxMass;

        // 1. Lagrange band (center-out gradient)
        const lUp = node.lagrangeUp ?? (node.strike + 8);
        const lDown = node.lagrangeDown ?? (node.strike - 8);
        const yTop = ctx.priceToY(lUp);
        const yBottom = ctx.priceToY(lDown);
        if (yTop != null && yBottom != null) {
          const yA = Math.min(yTop, yBottom);
          const bandH = Math.max(2, Math.abs(yBottom - yTop));
          const peakA = (0.08 + massRatio * 0.25) * aMul;
          const bandGrad = g.createLinearGradient(0, 0, fieldW, 0);
          bandGrad.addColorStop(0,    `rgba(${rgb}, 0)`);
          bandGrad.addColorStop(0.3,  `rgba(${rgb}, ${peakA * 0.4})`);
          bandGrad.addColorStop(0.5,  `rgba(${rgb}, ${peakA})`);
          bandGrad.addColorStop(0.7,  `rgba(${rgb}, ${peakA * 0.4})`);
          bandGrad.addColorStop(1,    `rgba(${rgb}, 0)`);
          g.fillStyle = bandGrad;
          g.fillRect(0, yA, fieldW, bandH);
        }

        // 2. Strike line (center-out glow)
        const lineA = (0.40 + massRatio * 0.55) * aMul;
        const lineH = Math.max(2, 3.5 * massRatio);
        const lineGrad = g.createLinearGradient(0, 0, fieldW, 0);
        lineGrad.addColorStop(0,    `rgba(${rgb}, 0)`);
        lineGrad.addColorStop(0.25, `rgba(${rgb}, ${lineA * 0.4})`);
        lineGrad.addColorStop(0.5,  `rgba(${rgb}, ${lineA})`);
        lineGrad.addColorStop(0.75, `rgba(${rgb}, ${lineA * 0.4})`);
        lineGrad.addColorStop(1,    `rgba(${rgb}, 0)`);
        g.fillStyle = lineGrad;
        g.fillRect(0, yCtr - lineH / 2, fieldW, lineH);

        // 3. White-hot spine (bright core at center)
        const spineA = (0.5 + massRatio * 0.5) * aMul;
        const spineGrad = g.createLinearGradient(0, 0, fieldW, 0);
        spineGrad.addColorStop(0,    'rgba(255,255,255, 0)');
        spineGrad.addColorStop(0.3,  `rgba(255,255,255, ${spineA * 0.3})`);
        spineGrad.addColorStop(0.5,  `rgba(255,255,255, ${spineA})`);
        spineGrad.addColorStop(0.7,  `rgba(255,255,255, ${spineA * 0.3})`);
        spineGrad.addColorStop(1,    'rgba(255,255,255, 0)');
        g.fillStyle = spineGrad;
        g.fillRect(0, yCtr - 0.5, fieldW, 1);
      }
    });
  },

  destroy() {},
};

export default indicator;
