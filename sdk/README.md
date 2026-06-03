# TLADe Indicator SDK

Everything an indicator needs to talk to the TLADe terminal chart lives here. Two files only:

- [`types.ts`](./types.ts) — interfaces and data shapes you import.
- [`api.ts`](./api.ts) — runtime helpers (drawing primitives, math utilities) injected by the host at load time.

## The `TLADeIndicator` interface

Every indicator default-exports an object that implements `TLADeIndicator`:

```ts
interface TLADeIndicator {
  // ─── Identity ───────────────────────────────────────────────
  id: string;            // unique slug, kebab-case (used as DOM/localStorage key)
  name: string;          // human-readable label shown in the Indicators modal
  description: string;   // one-line summary shown under the toggle
  version: string;       // semver — bump on breaking change so users can rollback
  author: string;        // GitHub handle / display name

  // ─── Lifecycle ──────────────────────────────────────────────
  init(ctx: ChartContext): void | Promise<void>;
  onCandles?(candles: Candle[], ctx: ChartContext): void;
  onSnapshot?(snapshot: Snapshot, ctx: ChartContext): void;
  draw(target: DrawTarget, ctx: ChartContext): void;
  destroy(): void;

  // ─── Optional: user-facing toggles ──────────────────────────
  toggles?: ToggleSpec[];
}
```

### Lifecycle order

```
load module
  │
  ▼
init(ctx)                ← one-shot setup: refs, helpers, default state
  │
  ▼
onCandles(c, ctx)        ← fires every time the candle dataset changes
onSnapshot(s, ctx)       ← fires every time a new snapshot arrives
  │
  ▼
draw(target, ctx)        ← fires whenever the chart needs to repaint
                           (pan / zoom / new data / window resize)
  │
  ▼
destroy()                ← cleanup when user disables the indicator
```

`init` runs once. `onCandles` / `onSnapshot` run on data changes (typically every 30s during live). `draw` runs at the chart's repaint cadence — keep it cheap, do heavy math in the `on*` callbacks instead.

## The `ChartContext`

Everything you need to read about the chart's current state and draw on it:

```ts
interface ChartContext {
  candles: Candle[];        // current candle dataset, sorted ascending by time
  snapshot: Snapshot;       // latest TLADe snapshot (GEX levels, technicals, etc.)
  timeframeMinutes: number; // 5 / 15 / 30 / 60 / 240
  ticker: string;           // 'ES' | 'NQ' | 'SPX' | 'NDX' | 'SPY' | 'QQQ'

  // Coordinate helpers — convert between price/time and pixel coords
  priceToY(price: number): number | null;
  timeToX(unixSec: number): number | null;
  xToTime(pixelX: number): number | null;
  yToPrice(pixelY: number): number | null;

  // State helpers — persistent across reloads
  getState<T>(key: string, fallback: T): T;
  setState<T>(key: string, value: T): void;

  // Toggle current values (if you declared any)
  toggleValue(key: string): boolean;
}
```

## Drawing

`draw(target, ctx)` is called with a `DrawTarget` that exposes a canvas-like API. The terminal handles DPR scaling for you — coordinates are in CSS pixels.

```ts
draw(target, ctx) {
  target.useMediaCoordinateSpace(({ context: g, mediaSize }) => {
    g.save();
    g.strokeStyle = '#22c55e';
    g.lineWidth = 1;
    g.beginPath();
    g.moveTo(0, ctx.priceToY(5950) ?? 0);
    g.lineTo(mediaSize.width, ctx.priceToY(5950) ?? 0);
    g.stroke();
    g.restore();
  });
}
```

## Toggles

If you want the user to be able to flip parts of your indicator on/off (e.g. show/hide labels, switch between two color schemes), declare them in the `toggles` field and read them via `ctx.toggleValue('key')`:

```ts
const ind: TLADeIndicator = {
  id: 'ma-ribbon',
  toggles: [
    { key: 'showLabels',   label: 'Show labels',   default: true },
    { key: 'colorByTrend', label: 'Color by trend', default: false },
  ],
  draw(target, ctx) {
    if (ctx.toggleValue('showLabels')) { /* ... */ }
  },
  // ...
};
```

Toggles automatically appear in the Indicators modal under your indicator's row.

## Safety rules for the community/ folder

Indicators submitted to `community/` are reviewed before merge. Rules:

1. **No network calls to unknown hosts.** If you need external data, fetch from a public, documented endpoint and declare it in the PR.
2. **No DOM access outside the canvas.** The `ChartContext` is your interface — don't poke at `document` or `window`.
3. **No infinite loops or runaway memory.** Use `requestAnimationFrame` or the chart's repaint cycle, not `setInterval` with sub-second cadences.
4. **No eval / dynamic code execution.**
5. **Each indicator in its own folder** under `community/<your-handle>/<indicator-name>.ts`. Author credit goes in the file header and in the `author` field.

PRs that pass review get merged with attribution. The terminal then lists them in the "Community indicators" section of the Indicators modal.

## Versioning

The SDK follows semver:

- Patch (1.0.x) — bug fixes, no API change.
- Minor (1.x.0) — additive (new helpers, new optional fields). Existing indicators keep working.
- Major (x.0.0) — breaking. We bump only when there is a clear migration path and we document it in the changelog.

Indicators should pin to a minor version in their PR description so a future SDK major release doesn't silently break them.
