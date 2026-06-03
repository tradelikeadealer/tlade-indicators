# Core indicators

The official TLADe indicator suite — the same modules that ship with the terminal out of the box. Open-sourced as reference: read them to learn the SDK in action, fork them to build your own variants.

## Catalog

| File | Name | Purpose |
|---|---|---|
| [`session-boxes.ts`](./session-boxes.ts) | Session Boxes | Asia / EU / Pre-EU / Pre-US / US session range rectangles |
| [`fvg-boxes.ts`](./fvg-boxes.ts) | FVG Boxes | Fair Value Gap rectangles from BO displacement (H1/H4/D), mitigated dim |
| [`volume-profile.ts`](./volume-profile.ts) | Previous Day Volume Profile | Histogram anchored at PD open, POC/VAH/VAL emphasis |
| [`level-rays.ts`](./level-rays.ts) | Level Rays | POC/VAH/VAL + PDH/PDL/PWH/PWL + BO H1/H4/D rays anchored at origin |
| [`avwap-labels.ts`](./avwap-labels.ts) | Session AVWAP Labels | Right-edge text labels + dotted ray for Asia / EU / US / US PD AVWAPs |
| [`gex-profile.ts`](./gex-profile.ts) | GEX Profile | Per-strike Net Gamma Exposure histogram, bull/bear sign-coded |
| [`quantum-radar.ts`](./quantum-radar.ts) | Quantum Radar | Force-field nodes: Lagrange band + center-out spine per strike |
| [`spot-right-edge.ts`](./spot-right-edge.ts) | Spot Right Edge | Dotted horizontal line + amber badge showing the live spot price |

Eight core indicators total — the full visual suite shipped with the TLADe terminal as of v2.6.4.

## Why is the SDK port incremental?

The terminal's chart was built before the indicator SDK existed. The 8 primitives currently inside `LWChart.tsx` work great but they read terminal-private state directly (refs, snapshot context, internal helpers). Porting them to the SDK means giving each one a clean `ChartContext` boundary — useful work, but no urgency until a community contributor needs a reference for a similar pattern.

Each port lands here as its own PR, with the original primitive in `LWChart.tsx` switched to import from this folder. End state: the terminal loads every indicator through the SDK, treating "ours" and "yours" the same way.

## Contributing to core

Core indicators have a higher bar than `community/`:

- Must be useful for **every** TLADe user, not just one trading style.
- Must match the visual language of the terminal (color palette, line weights, label conventions).
- Performance budget: < 5ms per `draw` on a 5-day 5m dataset.

If your indicator is more opinionated or experimental, submit it to [`community/`](../community/) instead — that's the right venue for personal-edge tools.
