# TLADe Indicators

Open-source indicator library and plugin SDK for the [TLADe terminal](https://tradelikeadealer.com/) — a GEX analytics terminal for ES/NQ futures and SPX/NDX options traders.

Every indicator in this repository is a self-contained TypeScript module that the terminal can load at runtime and render on the chart. The same SDK that powers the indicators TLADe ships out of the box is published here, so any trader can write their own overlay, level engine, or marker layer and load it into their own terminal session.

## Why open source

The indicator layer is where each trader's edge gets expressed — what to draw, when to flag it, how to weight it against other context. Locking that down inside the terminal would mean every user is stuck with our defaults. Opening it means:

- Traders who already have a working indicator in Pine / NinjaScript / C# can port it to TypeScript once and use it on TLADe charts forever.
- The community can iterate on the official set faster than a single team could.
- Bug fixes and edge-case handling get contributed back through PRs.
- The indicator suite becomes a discovery surface — a marketplace of trading ideas, not just a fixed feature list.

The terminal core (data engine, GEX pipeline, snapshot infrastructure) stays closed. The indicator layer is open.

## Repository layout

```
sdk/         TypeScript types + helper API that every indicator imports.
             Stable contract — semver-bound.

core/        The official indicators TLADe ships with the terminal.
             Extracted verbatim from the terminal source so the public
             reference always matches what users see in production.

community/   User-contributed indicators. Submitted via PR, reviewed for
             safety + correctness, merged with author credit.
```

## How users load an indicator into the terminal

Inside the terminal, open the Indicators modal → "Load custom indicator" → drop a `.js` file or paste a URL pointing to one of these modules. The terminal imports it, registers any toggles it exposes, and renders it on the active chart. The plugin persists across page reloads via `localStorage`.

The terminal currently runs custom indicators in the main JS realm with a trust-based warning — load only modules from authors you trust. A sandboxed Web Worker variant is on the roadmap.

## How to write an indicator

Read [`sdk/README.md`](./sdk/README.md) for the full author guide. The short version:

```ts
import type { TLADeIndicator, ChartContext } from '../sdk/types';

const myIndicator: TLADeIndicator = {
  id: 'my-rsi-divergence',
  name: 'RSI Divergence',
  description: 'Highlights bullish/bearish RSI divergences on closed bars.',
  version: '1.0.0',
  author: 'your-handle',

  init(ctx: ChartContext) {
    // Subscribe to candles, register toggles, set up state.
  },

  onCandles(candles, ctx) {
    // Recompute whatever needs the new bars.
  },

  draw(target, ctx) {
    // Canvas draw call — only fires when the chart needs a repaint.
  },

  destroy() {
    // Tear down listeners / refs.
  },
};

export default myIndicator;
```

## How to contribute

1. Fork the repo.
2. Add your indicator under `community/<your-handle>/<indicator-name>.ts`.
3. Open a PR describing what it does and how to verify it works.
4. We review for safety (no network calls to unknown hosts, no DOM access outside the chart canvas, no infinite loops) and merge.

## License

MIT. See [`LICENSE`](./LICENSE).

## Related repos

- [`TLADe`](https://github.com/tradelikeadealer/TLADe) — terminal source (private)
- [`tlade-bridges`](https://github.com/tradelikeadealer/tlade-bridges) — data bridges for ATAS, NinjaTrader 8, IB
