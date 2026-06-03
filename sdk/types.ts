/**
 * TLADe Indicator SDK — public types.
 *
 * Every indicator default-exports an object that implements `TLADeIndicator`.
 * The terminal loads the module at runtime, calls `init` once, then drives
 * the lifecycle (onCandles / onSnapshot / draw / destroy) as the user
 * interacts with the chart.
 *
 * See ./README.md for the full author guide.
 */

// ─── Core data shapes ──────────────────────────────────────────────────────

/** One OHLCV bar. `time` is Unix seconds (matches LightweightCharts). */
export interface Candle {
  time: number;
  open: number;
  high: number;
  low: number;
  close: number;
  volume: number;
}

/**
 * A simplified projection of the TLADe snapshot — only the fields safe to
 * expose to indicator authors. The full snapshot stays private to the
 * terminal core.
 */
export interface Snapshot {
  ticker: 'ES' | 'NQ' | 'SPX' | 'NDX' | 'SPY' | 'QQQ';
  spot: number;
  dateId: string;
  sessionId: string;
  zeroGamma: number | null;
  maxPain: number | null;
  expectedRange: number | null;
  gexLevels: GexLevel[];
  technicalLevels: TechnicalLevel[];
  indicatorLevels: IndicatorLevel[];

  // Optional rich data — populated only when the relevant engine has run.
  vpProfile?: VPProfile | null;
  charmMagnet?: { strike: number; tipo?: string } | null;
  bosMarkers?: BOSMarker[];
  fvgBoxes?: FVGBox[];
  worldlines?: Worldline[];
  quantumNodes?: QuantumNode[];
}

export interface VPProfile {
  bins: Array<{ price: number; volume: number }>;
  maxVolume: number;
  poc: number;
  vah: number;
  val: number;
  vpTick: number;
  anchorTime: number;
}

export interface BOSMarker {
  time: number;
  price: number;
  direction: 'bull' | 'bear';
  tf: 'H1' | 'H4' | 'D' | 'W';
  hasFVG?: boolean;
}

export interface FVGBox {
  startTime: number;   // unix seconds
  endTime: number;     // unix seconds (extended to right edge if open)
  top: number;
  bottom: number;
  direction: 'bull' | 'bear';
  mitigated: boolean;
  tf: 'H1' | 'H4' | 'D';
}

export interface Worldline {
  id: string;
  direction: 'bull' | 'bear';
  intensity: 'STRONG' | 'REGULAR' | 'WEAK';
  isAlive: boolean;
  avwapSeries: Array<{ ts: number; value: number }>;
  deathTs: number | null;
}

export interface QuantumNode {
  strike: number;
  mass: number;
  role: 'ATTRACTOR' | 'REPULSOR' | 'NEUTRAL';
  lagrangeUp?: number;
  lagrangeDown?: number;
}

export interface GexLevel {
  strike: number;
  label: 'Call Wall' | 'Put Wall' | 'EM High' | 'EM Low' | 'Vol Band High' | 'Vol Band Low';
  score?: number;
}

export interface TechnicalLevel {
  strike: number;
  label: 'PDH' | 'PDL' | 'PWH' | 'PWL';
  anchorTime?: number;
}

export interface IndicatorLevel {
  strike: number;
  label: 'POC' | 'VAH' | 'VAL' | 'HVN1' | 'HVN2' | 'LVN1' | 'LVN2';
  anchorTime?: number;
}

// ─── Chart context (passed to every lifecycle callback) ────────────────────

export interface ChartContext {
  candles: Candle[];
  snapshot: Snapshot;
  timeframeMinutes: 5 | 15 | 30 | 60 | 240;
  ticker: Snapshot['ticker'];

  // Coordinate helpers. Return null when the price/time is outside the
  // visible range — render code should bail out in that case.
  priceToY(price: number): number | null;
  timeToX(unixSec: number): number | null;
  xToTime(pixelX: number): number | null;
  yToPrice(pixelY: number): number | null;

  // Persistent indicator state — survives page reload via localStorage.
  // Scope the key to your indicator's id so it doesn't collide with others.
  getState<T>(key: string, fallback: T): T;
  setState<T>(key: string, value: T): void;

  // Read the live value of any toggle this indicator declared.
  toggleValue(key: string): boolean;
}

// ─── Draw target ───────────────────────────────────────────────────────────

/**
 * A subset of the LightweightCharts v5 primitive draw API. The host hands
 * one of these to your `draw` method on every repaint. Coordinates are in
 * CSS pixels (DPR scaling is handled for you).
 */
export interface DrawTarget {
  useMediaCoordinateSpace(
    callback: (args: {
      context: CanvasRenderingContext2D;
      mediaSize: { width: number; height: number };
    }) => void,
  ): void;
}

// ─── Toggle spec ───────────────────────────────────────────────────────────

export interface ToggleSpec {
  key: string;          // unique within the indicator
  label: string;        // shown in the modal
  default: boolean;     // initial value if user has no saved preference
  description?: string; // optional tooltip
}

// ─── The indicator contract ────────────────────────────────────────────────

export interface TLADeIndicator {
  // Identity
  id: string;
  name: string;
  description: string;
  version: string;
  author: string;

  // Lifecycle
  init(ctx: ChartContext): void | Promise<void>;
  onCandles?(candles: Candle[], ctx: ChartContext): void;
  onSnapshot?(snapshot: Snapshot, ctx: ChartContext): void;
  draw(target: DrawTarget, ctx: ChartContext): void;
  destroy(): void;

  // Optional user-facing toggles
  toggles?: ToggleSpec[];
}
