#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.IO;
using System.Xml.Serialization;
using System.Windows.Media;

using NinjaTrader.Data;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
#endregion

namespace NinjaTrader.NinjaScript.Indicators
{
    public enum ChartTimeZoneMode
    {
        MachineLocal,        // bar timestamps are in this PC's Windows time zone (old behavior)
        AlreadyExchangeTime, // chart is already displaying/aligned to America/New_York — no conversion needed
        Utc,                 // bar timestamps are UTC
        CustomOffsetHours    // manual fallback: fixed hour shift from ET
    }

    public class TLADeGexDashboardNT : Indicator
    {
        private class LevelEntry
        {
            public double EsStrike;
            public string Type;
            public string Label;
            public string Tooltip;
            public double Magnitude;
            public bool IsChartSpace;
        }

        private class ProfileEntry
        {
            public double EsStrike;
            public double Value;   // 2nd column
            public double Sign;    // 3rd column (-1 put, +1 call) - used for color only
        }

        // ── Pixel-space render items, built in DrawAll() from the logical data above,
        // consumed every frame by OnRender(). Separating "what to show" (built on new
        // bar/input/settings change) from "where on screen" (computed fresh every render
        // pass from live pixel coordinates) is what makes this zoom-stable: OnRender never
        // depends on a cached bar-count, so there is nothing to go stale when you zoom.
        private class LineRenderItem
        {
            public double PriceY;               // chart-native display price
            public Brush Brush;
            public DashStyleHelper Dash;
            public int WidthPx;
            public string Label;                // null = no label drawn
        }

        private class ProfileRenderItem
        {
            public double PriceY;
            public double HalfHeightPrice;      // half the bar's vertical thickness, in price units
            public double LenFraction;           // signed fraction of ProfileWidthPixels (can be negative for puts)
            public Brush Fill;
        }

        private readonly CultureInfo inv = CultureInfo.InvariantCulture;

        private string _prevInput = "";
        private string _prevSettingsSig = "";
        private readonly List<LevelEntry> _levels = new List<LevelEntry>();
        private readonly List<ProfileEntry> _profile = new List<ProfileEntry>();
        private readonly HashSet<string> _tags = new HashSet<string>();

        // volatile + whole-reference-swap publishing (see DrawAll/OnRender): OnBarUpdate
        // (calculation thread) and OnRender (UI/render thread) run concurrently. Mutating
        // these lists in place (Clear()/Add()) while OnRender enumerates them on the other
        // thread throws "Collection was modified; enumeration operation may not execute."
        // Instead, DrawAll builds a brand-new list privately and publishes it with a single
        // atomic reference assignment; OnRender captures a local reference before iterating,
        // so it always sees either the complete old list or the complete new one, never a
        // partially-mutated one.
        private volatile List<LineRenderItem> _renderLines = new List<LineRenderItem>();
        private volatile List<ProfileRenderItem> _renderProfile = new List<ProfileRenderItem>();

        private Color _posColor;
        private Color _negColor;
        private Brush _posBrush = Brushes.LimeGreen;
        private Brush _negBrush = Brushes.Red;
        private Brush _profCallBrush = Brushes.Red;
        private Brush _profPutBrush = Brushes.LimeGreen;

        private int _prevFontSize = -1;
        private SimpleFont _labelFont;

        private int _lastDrawnBar = -1;
        private bool _isDelayedMode = false;

        // ── v1.1: Session AVWAP local compute (mirrors the TV Pine indicator) ──
        private double _aSumPV, _aSumV, _eSumPV, _eSumV, _uSumPV, _uSumV, _pdSumPV, _pdSumV;
        private bool _asiaActive, _euActive, _usActive, _inCurrentDay;
        private bool _prevInAsia, _prevInEU, _prevInUS;
        private double _sASumPV, _sASumV, _sESumPV, _sESumV, _sUSumPV, _sUSumV, _sPdSumPV, _sPdSumV;
        private bool _sAsiaActive, _sEuActive, _sUsActive, _sInCurrentDay;
        private bool _sPrevInAsia, _sPrevInEU, _sPrevInUS;
        private int _avwapLastComputedBar = -1;
        private TimeZoneInfo _etTz;

        // ── v1.1: local multi-TF BOS (H4/H1) ──
        private readonly List<LevelEntry> _localBos = new List<LevelEntry>();
        private readonly List<LevelEntry> _localPA = new List<LevelEntry>();
        private int _paLastComputedBar = -1;
        private int _bosLastComputedBar = -1;
        private struct DBar { public double H, L, C; }

        // ── Auto-fetch from TLADe API ──
        private static readonly string API_URL = "https://europe-west1-omggex.cloudfunctions.net/indicatorData";
        private static readonly int[] FETCH_MINUTES_ET = { 1085, 125, 485, 575, 635, 785 };
        private int _lastFetchMinuteET = -1;
        private DateTime _lastFetchTime = DateTime.MinValue;

        private void TryAutoFetch()
        {
            if (!AutoFetchEnabled) return;

            DateTime utcNow = DateTime.UtcNow;
            TimeZoneInfo et;
            try { et = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); }
            catch { try { et = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); } catch { return; } }
            DateTime etNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, et);
            int etMins = etNow.Hour * 60 + etNow.Minute;

            int matchedSlot = -1;
            for (int i = 0; i < FETCH_MINUTES_ET.Length; i++)
            {
                int diff = etMins - FETCH_MINUTES_ET[i];
                if (diff >= 0 && diff < 5)
                {
                    matchedSlot = FETCH_MINUTES_ET[i];
                    break;
                }
            }

            if (matchedSlot < 0) return;
            if (matchedSlot == _lastFetchMinuteET) return;
            if ((DateTime.UtcNow - _lastFetchTime).TotalMinutes < 4) return;

            _lastFetchMinuteET = matchedSlot;
            _lastFetchTime = DateTime.UtcNow;

            if (string.IsNullOrEmpty(ApiKey)) return;
            _isDelayedMode = false;

            try
            {
                string ticker = IsNqFamily() ? "NDX" : "SPX";
                string url = $"{API_URL}?ticker={ticker}";
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "GET";
                request.Timeout = 8000;
                request.UserAgent = "TLADe-NT8/1.0";
                request.Headers.Add("X-API-Key", ApiKey);

                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream()))
                {
                    string data = reader.ReadToEnd();
                    if (!string.IsNullOrEmpty(data) && data.Contains("L:"))
                    {
                        GexDataInput = data;
                        ParseIfChanged(force: true);
                        _lastDrawnBar = -1; // force redraw
                    }
                }
            }
            catch
            {
                // Silent fail — fallback to manual GexDataInput
            }
        }

        public override string ToString()
        {
            return "TLADe GEX";
        }

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name = "TLADe GEX";
                Description = "TLADe GEX Dashboard v1.1 — GEX levels + profile, Session AVWAP, Session Boxes, local BOS (family parity with TV/ATAS/MW)";
                Calculate = Calculate.OnPriceChange;
                IsOverlay = true;
                DisplayInDataBox = false;
                IsChartOnly = true;
                PaintPriceMarkers = false;
                IsSuspendedWhileInactive = true;

                DisplayTicker = "ES"; // ES / SPX / SPY / NQ / NDX / QQQ
                AutoDetectTicker = true;
                EsSpxSpread = 26.6;
                NqNdxSpread = 40.0;

                ChartTimeZoneMode = ChartTimeZoneMode.AlreadyExchangeTime;
                CustomOffsetFromEtHours = 0.0;

                GexDataInput = "";

                ShowGexLevels = true;
                ShowSystemLevels = true;
                ShowStructureLevels = true;
                ShowZeroGamma = true;

                MaxGexLevels = 20;
                ShowOnlyNear = false;
                NearPct = 3.0;

                EnableThreshold = true;
                GexThreshold = 100.0;

                Theme = "Wall Street Classic";
                BarColorStyle = "Theme Colors";
                CustomBarCallColor = System.Windows.Media.Color.FromRgb(0xef, 0x44, 0x44);
                CustomBarPutColor  = System.Windows.Media.Color.FromRgb(0x22, 0xc5, 0x5e);

                // Layout — all pixel-based now (zoom-stable). Defaults chosen to roughly
                // match the old bar-based defaults at a typical ~6px bar width.
                RightOffsetPixels    = 180;  // base "future" anchor
                LabelPaddingPixels   = 48;   // pulls labels/line-anchor left so they don't collide with the profile
                ProfileOffsetPixels  = 150;  // pushes profile further right so it doesn't overwrite labels/lines

                ShowLabels = true;
                LabelFontSize = 16;

                LineLeftPixels       = 480;  // line extends this many pixels left of the label anchor
                LineRightPixels      = 0;
                LabelToLineGapPixels = 36;   // gap between the line's right end and the label text
                LevelLineWidth = 3;          // stroke width in pixels (unaffected by zoom either way)

                ShowProfileBars = true;
                ProfileWidthPixels = 420;
                ProfileBarHeightTicks = 8;
                ProfileScaleMax = 10.0;
                AutoScaleProfileMax = false;
                MaxProfileRows = 1500;
                ProfileOutlineWidthPx = 1;

                ProfileAllToRight = true;

                ShowStatusText = true;
                AutoFetchEnabled = true;
                ApiKey = "";

                ShowBreakoutLevels = true;
                ShowAvwapAsia = true;
                ShowAvwapEU = true;
                ShowAvwapUS = true;
                ShowAvwapPD = true;
                ShowHistoricalAvwap = true;
                AvwapLineWidth = 2;
                AvwapLookbackHours = 30;
                ShowSessionBoxes = true;
                ShowBoxAsia = true;
                ShowBoxEU = true;
                ShowBoxPre = true;
                ShowBoxUS = true;
                ShowHistoricalSessions = true;
                SessionBoxLookbackHours = 30;

                AddPlot(new Stroke(new SolidColorBrush(Color.FromRgb(0xf5, 0x9e, 0x0b)), 2), PlotStyle.Line, "AVWAP Asia");
                AddPlot(new Stroke(new SolidColorBrush(Color.FromRgb(0x3b, 0x82, 0xf6)), 2), PlotStyle.Line, "AVWAP EU");
                AddPlot(new Stroke(new SolidColorBrush(Color.FromRgb(0x22, 0xc5, 0x5e)), 2), PlotStyle.Line, "AVWAP US");
                AddPlot(new Stroke(new SolidColorBrush(Color.FromRgb(0x6e, 0xe7, 0xb7)), 2), PlotStyle.Line, "AVWAP US Prev");
            }
            else if (State == State.DataLoaded)
            {
                int w = Math.Max(1, Math.Min(8, AvwapLineWidth));
                for (int i = 0; i < 4 && i < Plots.Length; i++)
                    Plots[i].Width = w;

                UpdateThemeBrushes();
                UpdateLabelFont();
                bool hasKeyEntry = !string.IsNullOrEmpty(ApiKey);
                bool inputEmpty = string.IsNullOrEmpty(GexDataInput);
                bool shouldFetch = hasKeyEntry || inputEmpty;
                Print($"[TLADe] DataLoaded: autoFetch={AutoFetchEnabled}, hasKey={hasKeyEntry}, inputEmpty={inputEmpty}, willFetch={AutoFetchEnabled && shouldFetch}");
                if (AutoFetchEnabled && shouldFetch)
                {
                    if (hasKeyEntry && !inputEmpty && _isDelayedMode)
                    {
                        GexDataInput = "";
                        _isDelayedMode = false;
                    }
                    _lastFetchMinuteET = -1;
                    bool hasKey = hasKeyEntry;
                    try
                    {
                        System.Net.ServicePointManager.SecurityProtocol =
                            System.Net.SecurityProtocolType.Tls12 | System.Net.SecurityProtocolType.Tls11 | System.Net.SecurityProtocolType.Tls;

                        string ticker = IsNqFamily() ? "NDX" : "SPX";
                        string url = hasKey
                            ? $"{API_URL}?ticker={ticker}"
                            : $"{API_URL}?ticker={ticker}&mode=free";
                        HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                        request.Method = "GET";
                        request.Timeout = 8000;
                        request.UserAgent = "TLADe-NT8/1.0";
                        if (hasKey)
                            request.Headers.Add("X-API-Key", ApiKey);
                        using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                        using (StreamReader reader = new StreamReader(response.GetResponseStream()))
                        {
                            string data = reader.ReadToEnd();
                            Print($"[TLADe] fetch {ticker} ({(hasKey ? "live" : "free")}): HTTP {(int)response.StatusCode}, bytes={data.Length}, hasL={data.Contains("L:")}");
                            if (!string.IsNullOrEmpty(data) && data.Contains("L:"))
                            {
                                GexDataInput = data;
                                if (!hasKey)
                                    _isDelayedMode = true;
                            }
                            else
                            {
                                Print($"[TLADe] body preview: {data.Substring(0, Math.Min(200, data.Length))}");
                            }
                        }
                    }
                    catch (WebException wex)
                    {
                        var http = wex.Response as HttpWebResponse;
                        string body = "";
                        if (http != null)
                        {
                            try { using (var r = new StreamReader(http.GetResponseStream())) body = r.ReadToEnd(); } catch { }
                        }
                        Print($"[TLADe] WebException: {wex.Status} HTTP {(int?)http?.StatusCode} body={body}");
                    }
                    catch (Exception ex)
                    {
                        Print($"[TLADe] Exception: {ex.GetType().Name} {ex.Message}");
                    }
                }
                ParseIfChanged(force: true);
                _prevSettingsSig = BuildSettingsSig();
            }
        }

        protected override void OnBarUpdate()
        {
            if (BarsInProgress != 0)
                return;
            if (CurrentBar < 1)
                return;

            ComputeAvwapCurrentBar();

            if (State == State.Historical && CurrentBar < Bars.Count - 1)
                return;

            TryAutoFetch();

            UpdateThemeBrushes();
            UpdateLabelFont();

            bool inputChanged = ParseIfChanged(force: false);

            string sig = BuildSettingsSig();
            bool settingsChanged = !string.Equals(sig, _prevSettingsSig, StringComparison.Ordinal);
            if (settingsChanged)
                _prevSettingsSig = sig;

            if (!inputChanged && !settingsChanged && _lastDrawnBar == CurrentBar)
                return;

            _lastDrawnBar = CurrentBar;

            if (ShowStatusText)
                DrawStatus();

            if (_isDelayedMode)
            {
                Draw.TextFixed(this, "TLADeDelayed",
                    "DELAYED DATA (3 days) — Subscribe at tradelikeadealer.com for live levels",
                    TextPosition.TopRight,
                    Brushes.Orange,
                    new SimpleFont("Arial", 10),
                    Brushes.Transparent,
                    Brushes.Transparent,
                    0);
            }

            DrawAll();
        }

        // Note: layout (RightOffsetPixels, LabelPaddingPixels, etc.) is intentionally NOT part
        // of this signature — OnRender reads those properties live every frame, so changing them
        // takes effect immediately without needing to invalidate/rebuild the render-item lists.
        private string BuildSettingsSig()
        {
            return string.Join("|", new[]
            {
                DisplayTicker ?? "",
                EsSpxSpread.ToString("0.########", inv),
                ShowGexLevels.ToString(),
                ShowSystemLevels.ToString(),
                ShowStructureLevels.ToString(),
                MaxGexLevels.ToString(inv),
                ShowOnlyNear.ToString(),
                NearPct.ToString("0.########", inv),
                EnableThreshold.ToString(),
                GexThreshold.ToString("0.########", inv),
                Theme ?? "",
                BarColorStyle ?? "",
                CustomBarCallColor.ToString(),
                CustomBarPutColor.ToString(),
                ShowLabels.ToString(),
                LabelFontSize.ToString(inv),
                ShowZeroGamma.ToString(),
                LevelLineWidth.ToString(inv),
                ShowProfileBars.ToString(),
                ProfileAllToRight.ToString(),
                ProfileBarHeightTicks.ToString(inv),
                ProfileScaleMax.ToString("0.########", inv),
                AutoScaleProfileMax.ToString(),
                MaxProfileRows.ToString(inv),
                ShowBreakoutLevels.ToString(),
                ShowSessionBoxes.ToString(),
                ShowBoxAsia.ToString(),
                ShowBoxEU.ToString(),
                ShowBoxPre.ToString(),
                ShowBoxUS.ToString(),
                ShowHistoricalSessions.ToString(),
                SessionBoxLookbackHours.ToString(inv),
                ShowAvwapAsia.ToString(),
                ShowAvwapEU.ToString(),
                ShowAvwapUS.ToString(),
                ShowAvwapPD.ToString(),
                ShowHistoricalAvwap.ToString(),
                AvwapLineWidth.ToString(inv),
                AvwapLookbackHours.ToString(inv),
                ChartTimeZoneMode.ToString(),
                CustomOffsetFromEtHours.ToString("0.########", inv),
            });
        }

        // ──────────────────────────────────────────────────────────────────────
        //  v1.1 — SESSION AVWAP (local compute, semantics = TV Pine indicator)
        // ──────────────────────────────────────────────────────────────────────

        private DateTime ToEt(DateTime local)
        {
            switch (ChartTimeZoneMode)
            {
                case ChartTimeZoneMode.AlreadyExchangeTime:
                    return DateTime.SpecifyKind(local, DateTimeKind.Unspecified);

                case ChartTimeZoneMode.Utc:
                {
                    if (_etTz == null)
                    {
                        try { _etTz = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); }
                        catch { try { _etTz = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); } catch { } }
                    }
                    if (_etTz == null) return local;
                    var utc = DateTime.SpecifyKind(local, DateTimeKind.Utc);
                    return TimeZoneInfo.ConvertTimeFromUtc(utc, _etTz);
                }

                case ChartTimeZoneMode.CustomOffsetHours:
                    return local.AddHours(-CustomOffsetFromEtHours);

                default: // MachineLocal
                    if (_etTz == null)
                    {
                        try { _etTz = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); }
                        catch { try { _etTz = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); } catch { } }
                    }
                    if (_etTz == null) return local;
                    return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local, _etTz);
            }
        }

        private DateTime BarOpenEt(DateTime barCloseTime)
        {
            DateTime t = barCloseTime;
            if (BarsPeriod.BarsPeriodType == BarsPeriodType.Minute)
                t = t.AddMinutes(-BarsPeriod.Value);
            else if (BarsPeriod.BarsPeriodType == BarsPeriodType.Second)
                t = t.AddSeconds(-BarsPeriod.Value);
            return ToEt(t);
        }

        private void ComputeAvwapCurrentBar()
        {
            if (CurrentBar > _avwapLastComputedBar)
            {
                _sASumPV = _aSumPV; _sASumV = _aSumV;
                _sESumPV = _eSumPV; _sESumV = _eSumV;
                _sUSumPV = _uSumPV; _sUSumV = _uSumV;
                _sPdSumPV = _pdSumPV; _sPdSumV = _pdSumV;
                _sAsiaActive = _asiaActive; _sEuActive = _euActive; _sUsActive = _usActive;
                _sInCurrentDay = _inCurrentDay;
                _sPrevInAsia = _prevInAsia; _sPrevInEU = _prevInEU; _sPrevInUS = _prevInUS;
                _avwapLastComputedBar = CurrentBar;
            }
            else if (CurrentBar == _avwapLastComputedBar)
            {
                _aSumPV = _sASumPV; _aSumV = _sASumV;
                _eSumPV = _sESumPV; _eSumV = _sESumV;
                _uSumPV = _sUSumPV; _uSumV = _sUSumV;
                _pdSumPV = _sPdSumPV; _pdSumV = _sPdSumV;
                _asiaActive = _sAsiaActive; _euActive = _sEuActive; _usActive = _sUsActive;
                _inCurrentDay = _sInCurrentDay;
                _prevInAsia = _sPrevInAsia; _prevInEU = _sPrevInEU; _prevInUS = _sPrevInUS;
            }
            else
            {
                return;
            }

            DateTime et = BarOpenEt(Time[0]);
            int mins = et.Hour * 60 + et.Minute;
            bool inAsia = mins >= 1080 || mins < 180;
            bool inEU   = mins >= 180 && mins < 480;
            bool inUS   = mins >= 570 && mins < 960;
            bool inGap  = mins >= 960 && mins < 1080;

            bool asiaStart = inAsia && !_prevInAsia;
            bool euStart   = inEU && !_prevInEU;
            bool usStart   = inUS && !_prevInUS;
            _prevInAsia = inAsia; _prevInEU = inEU; _prevInUS = inUS;

            if (asiaStart) _inCurrentDay = true;
            if (inGap) _inCurrentDay = false;

            double src = (High[0] + Low[0] + Close[0]) / 3.0;
            double vol = Volume[0] > 0 ? Volume[0] : 1.0;

            if (asiaStart)
            {
                if (_uSumV > 0) { _pdSumPV = _uSumPV; _pdSumV = _uSumV; }
                _aSumPV = src * vol; _aSumV = vol; _asiaActive = true;
                _euActive = false; _usActive = false;
            }
            else if (_asiaActive && _inCurrentDay) { _aSumPV += src * vol; _aSumV += vol; }

            if (euStart) { _eSumPV = src * vol; _eSumV = vol; _euActive = true; }
            else if (_euActive && _inCurrentDay) { _eSumPV += src * vol; _eSumV += vol; }

            if (usStart) { _uSumPV = src * vol; _uSumV = vol; _usActive = true; }
            else if (_usActive && inUS) { _uSumPV += src * vol; _uSumV += vol; }

            if (!asiaStart && _pdSumV > 0 && _inCurrentDay) { _pdSumPV += src * vol; _pdSumV += vol; }

            bool recent = ShowHistoricalAvwap || Time[0] >= Bars.GetTime(Bars.Count - 1).AddHours(-Math.Max(1, AvwapLookbackHours));

            SetAvwapPlot(0, ShowAvwapAsia && _asiaActive && _inCurrentDay && recent && _aSumV > 0 ? _aSumPV / _aSumV : double.NaN);
            SetAvwapPlot(1, ShowAvwapEU && _euActive && _inCurrentDay && recent && _eSumV > 0 ? _eSumPV / _eSumV : double.NaN);
            SetAvwapPlot(2, ShowAvwapUS && _usActive && inUS && recent && _uSumV > 0 ? _uSumPV / _uSumV : double.NaN);
            SetAvwapPlot(3, ShowAvwapPD && _pdSumV > 0 && _inCurrentDay && recent ? _pdSumPV / _pdSumV : double.NaN);
        }

        private void SetAvwapPlot(int i, double v)
        {
            if (i >= Values.Length) return;
            if (double.IsNaN(v)) Values[i].Reset();
            else Values[i][0] = v;
        }

        // ──────────────────────────────────────────────────────────────────────
        //  v1.1 — LOCAL BOS (H4/H1)
        // ──────────────────────────────────────────────────────────────────────

        private static bool IsQualityBreakout(DBar curr, DBar prev, bool bull)
        {
            if (bull)
            {
                if (curr.C <= prev.H) return false;
                double bodyAbove = curr.C - prev.H;
                double upperShadow = curr.H - curr.C;
                return bodyAbove > upperShadow && bodyAbove > 0;
            }
            else
            {
                if (curr.C >= prev.L) return false;
                double bodyBelow = prev.L - curr.C;
                double lowerShadow = curr.C - curr.L;
                return bodyBelow > lowerShadow && bodyBelow > 0;
            }
        }

        private static long FloorDiv(long a, long b) { long q = a / b; if ((a % b != 0) && ((a < 0) != (b < 0))) q--; return q; }

        private List<DBar> AggregateByEtPeriod(int periodMinutes)
        {
            var outl = new List<DBar>();
            bool has = false; long curSlot = long.MinValue; DBar cur = default(DBar);
            var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
            const long anchor = 18 * 60;
            int count = Bars.Count;
            for (int i = 0; i < count; i++)
            {
                DateTime et = BarOpenEt(Bars.GetTime(i));
                long etMin = (long)Math.Floor((et - epoch).TotalMinutes);
                long slot = FloorDiv(etMin - anchor, periodMinutes) * periodMinutes + anchor;
                double h = Bars.GetHigh(i), l = Bars.GetLow(i), c = Bars.GetClose(i);
                if (!has || slot != curSlot)
                {
                    if (has) outl.Add(cur);
                    has = true; curSlot = slot;
                    cur = new DBar { H = h, L = l, C = c };
                }
                else
                {
                    if (h > cur.H) cur.H = h;
                    if (l < cur.L) cur.L = l;
                    cur.C = c;
                }
            }
            if (has) outl.Add(cur);
            return outl;
        }

        private void DetectBosInto(List<DBar> c, string tf)
        {
            if (c.Count < 3) return;
            bool foundBull = false, foundBear = false;
            for (int i = c.Count - 2; i >= 2 && (!foundBull || !foundBear); i--)
            {
                var curr = c[i]; var prev = c[i - 1];
                if (!foundBull && IsQualityBreakout(curr, prev, true))
                {
                    bool valid = true;
                    for (int j = i + 1; j < c.Count; j++) if (c[j].C < prev.H) { valid = false; break; }
                    if (valid) { _localBos.Add(MakeBos(prev.H, true, tf)); foundBull = true; }
                }
                if (!foundBear && IsQualityBreakout(curr, prev, false))
                {
                    bool valid = true;
                    for (int j = i + 1; j < c.Count; j++) if (c[j].C > prev.L) { valid = false; break; }
                    if (valid) { _localBos.Add(MakeBos(prev.L, false, tf)); foundBear = true; }
                }
            }
        }

        private LevelEntry MakeBos(double chartPrice, bool bull, string tf)
        {
            return new LevelEntry
            {
                EsStrike = chartPrice,
                Type = bull ? "BL" : "BS",
                Label = "BOS " + tf + (bull ? " L" : " S"),
                Tooltip = "",
                Magnitude = 0,
                IsChartSpace = true
            };
        }

        private void ComputeLocalBos()
        {
            if (CurrentBar == _bosLastComputedBar) return;
            _bosLastComputedBar = CurrentBar;
            _localBos.Clear();
            DetectBosInto(AggregateByEtPeriod(240), "H4");
            DetectBosInto(AggregateByEtPeriod(60), "H1");
        }

        private LevelEntry MakePA(double price, string type)
        {
            return new LevelEntry { EsStrike = price, Type = type, Label = type, Tooltip = "", Magnitude = 0, IsChartSpace = true };
        }

        private void ComputeLocalPA()
        {
            if (CurrentBar == _paLastComputedBar) return;
            _paLastComputedBar = CurrentBar;
            _localPA.Clear();
            int count = Bars.Count;
            if (count < 2) return;

            var dayH = new SortedDictionary<DateTime, double>();
            var dayL = new SortedDictionary<DateTime, double>();
            for (int i = 0; i < count; i++)
            {
                DateTime et = BarOpenEt(Bars.GetTime(i));
                DateTime fd = (et.Hour >= 18 ? et.Date.AddDays(1) : et.Date);
                double h = Bars.GetHigh(i), l = Bars.GetLow(i);
                if (!dayH.ContainsKey(fd)) { dayH[fd] = h; dayL[fd] = l; }
                else { if (h > dayH[fd]) dayH[fd] = h; if (l < dayL[fd]) dayL[fd] = l; }
            }
            var days = new List<DateTime>(dayH.Keys);
            if (days.Count >= 2)
            {
                var pd = days[days.Count - 2];
                _localPA.Add(MakePA(dayH[pd], "PDH"));
                _localPA.Add(MakePA(dayL[pd], "PDL"));
            }

            var weekH = new SortedDictionary<DateTime, double>();
            var weekL = new SortedDictionary<DateTime, double>();
            foreach (var d in days)
            {
                int dow = (int)d.DayOfWeek;
                int back = (dow == 0 ? 6 : dow - 1);
                DateTime wk = d.AddDays(-back).Date;
                if (!weekH.ContainsKey(wk)) { weekH[wk] = dayH[d]; weekL[wk] = dayL[d]; }
                else { if (dayH[d] > weekH[wk]) weekH[wk] = dayH[d]; if (dayL[d] < weekL[wk]) weekL[wk] = dayL[d]; }
            }
            var weeks = new List<DateTime>(weekH.Keys);
            if (weeks.Count >= 2)
            {
                var pw = weeks[weeks.Count - 2];
                _localPA.Add(MakePA(weekH[pw], "PWH"));
                _localPA.Add(MakePA(weekL[pw], "PWL"));
            }
        }

        // ──────────────────────────────────────────────────────────────────────
        //  v1.1 — SESSION BOXES — unchanged: still bar-anchored Draw.Rectangle.
        //  These are big blocks, not fine text/lines, so zoom-squeeze was never an
        //  issue for them and they don't need the pixel-based treatment below.
        // ──────────────────────────────────────────────────────────────────────

        private static char SessionTypeOf(int mins)
        {
            if (mins >= 1080 || mins < 180) return 'A';
            if (mins >= 180 && mins < 480) return 'E';
            if (mins >= 480 && mins < 570) return 'P';
            if (mins >= 570 && mins < 960) return 'U';
            return ' ';
        }

        private void DrawSessionBoxes()
        {
            int hoursBack = Math.Max(1, SessionBoxLookbackHours);
            DateTime cutoff = Bars.GetTime(Bars.Count - 1).AddHours(-hoursBack);
            int maxScan = ShowHistoricalSessions ? Math.Min(CurrentBar, 20000) : CurrentBar;

            int oldest = 0;
            for (int b = 0; b <= maxScan; b++)
            {
                if (!ShowHistoricalSessions && Time[b] < cutoff) break;
                oldest = b;
            }
            if (oldest < 1) return;

            if (!ShowHistoricalSessions)
            {
                DateTime etOldest = BarOpenEt(Time[oldest]);
                char oldestType = SessionTypeOf(etOldest.Hour * 60 + etOldest.Minute);
                while (oldest < CurrentBar)
                {
                    int older = oldest + 1;
                    DateTime etOlder = BarOpenEt(Time[older]);
                    char olderType = SessionTypeOf(etOlder.Hour * 60 + etOlder.Minute);
                    if (olderType != oldestType) break;
                    oldest = older;
                }
            }

            char runType = ' ';
            int runStart = -1, runEnd = -1;
            double runHi = 0, runLo = 0;
            int boxIdx = 0;

            Action flush = () =>
            {
                if (runType == ' ' || runStart < 0) return;
                bool show =
                    (runType == 'A' && ShowBoxAsia) ||
                    (runType == 'E' && ShowBoxEU) ||
                    (runType == 'P' && ShowBoxPre) ||
                    (runType == 'U' && ShowBoxUS);
                if (!show) return;

                Color c;
                switch (runType)
                {
                    case 'A': c = Color.FromRgb(0xf5, 0x9e, 0x0b); break;
                    case 'E': c = Color.FromRgb(0x3b, 0x82, 0xf6); break;
                    case 'P': c = Color.FromRgb(0xa8, 0x55, 0xf7); break;
                    default:  c = Color.FromRgb(0x22, 0xc5, 0x5e); break;
                }
                string tag = $"TLADeSessBox_{runType}_{boxIdx}";
                Draw.Rectangle(this, tag, false,
                    runStart, runHi, runEnd, runLo,
                    MakeBrush(c, 77),
                    MakeBrush(c, 255), 8);
                _tags.Add(tag);
                boxIdx++;
            };

            for (int b = oldest; b >= 0; b--)
            {
                DateTime et = BarOpenEt(Time[b]);
                char t = SessionTypeOf(et.Hour * 60 + et.Minute);
                if (t != runType)
                {
                    flush();
                    runType = t; runStart = b; runEnd = b;
                    runHi = High[b]; runLo = Low[b];
                }
                else if (t != ' ')
                {
                    runEnd = b;
                    if (High[b] > runHi) runHi = High[b];
                    if (Low[b] < runLo) runLo = Low[b];
                }
            }
            flush();
        }

        private void DrawStatus()
        {
            var lines = _renderLines;
            var profileItems = _renderProfile;

            string txt =
                $"TLADeGexDashboardNT\n" +
                $"levels: {_levels.Count}\n" +
                $"profile: {_profile.Count}\n" +
                $"renderLines: {lines.Count}\n" +
                $"renderProfileBars: {profileItems.Count}\n" +
                $"bar: {CurrentBar}";

            Draw.TextFixed(this, "TLADeStatus", txt,
                TextPosition.TopLeft,
                Brushes.DimGray,
                _labelFont ?? new SimpleFont("Arial", 12),
                Brushes.Transparent,
                Brushes.Transparent,
                0);
        }

        private void UpdateLabelFont()
        {
            if (LabelFontSize < 6) LabelFontSize = 6;
            if (LabelFontSize > 50) LabelFontSize = 50;

            if (_labelFont == null || _prevFontSize != LabelFontSize)
            {
                _prevFontSize = LabelFontSize;
                _labelFont = new SimpleFont("Arial", LabelFontSize);
            }
        }

        private bool ParseIfChanged(bool force)
        {
            string raw = (GexDataInput ?? "").Replace("\r", "").Replace("\n", "").Trim();
            if (!force && string.Equals(raw, _prevInput, StringComparison.Ordinal))
                return false;

            _prevInput = raw;
            _levels.Clear();
            _profile.Clear();

            if (string.IsNullOrEmpty(raw))
                return true;

            if (raw.StartsWith("S:", StringComparison.Ordinal))
            {
                int sEnd = raw.IndexOf('|');
                if (sEnd > 2)
                {
                    string spreadStr = raw.Substring(2, sEnd - 2);
                    if (double.TryParse(spreadStr, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double parsedSpread)
                        && parsedSpread > 0)
                    {
                        EsSpxSpread = parsedSpread;
                    }
                    raw = raw.Substring(sEnd + 1);
                }
            }

            string levelsData = "";
            string profileData = "";

            int pipePos = raw.IndexOf("|P:", StringComparison.Ordinal);
            if (pipePos >= 0)
            {
                string beforePipe = raw.Substring(0, pipePos);
                if (beforePipe.StartsWith("L:", StringComparison.Ordinal))
                    levelsData = beforePipe.Substring(2);

                profileData = raw.Substring(pipePos + 3);
            }
            else
            {
                if (raw.StartsWith("L:", StringComparison.Ordinal))
                    levelsData = raw.Substring(2);
            }

            if (!string.IsNullOrEmpty(levelsData))
            {
                string[] pairs = levelsData.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var p in pairs)
                {
                    string[] parts = p.Split(',');
                    if (parts.Length < 3) continue;

                    if (!double.TryParse(parts[0], NumberStyles.Any, inv, out double strike))
                        continue;

                    string type = (parts[1] ?? "").Trim();
                    string label = (parts[2] ?? "").Trim();

                    string tooltip = parts.Length >= 4 ? (parts[3] ?? "") : "";
                    tooltip = tooltip.Replace("~", "\n");

                    double mag = 0.0;
                    if (parts.Length >= 5)
                        double.TryParse(parts[4], NumberStyles.Any, inv, out mag);

                    _levels.Add(new LevelEntry
                    {
                        EsStrike = strike,
                        Type = type,
                        Label = label,
                        Tooltip = tooltip,
                        Magnitude = Math.Abs(mag)
                    });
                }
            }

            if (!string.IsNullOrEmpty(profileData))
            {
                string[] rows = profileData.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                int n = 0;

                foreach (var r in rows)
                {
                    if (n >= MaxProfileRows)
                        break;

                    string[] parts = r.Split(',');
                    if (parts.Length != 3)
                        continue;

                    if (!double.TryParse(parts[0], NumberStyles.Any, inv, out double strike)) continue;
                    if (!double.TryParse(parts[1], NumberStyles.Any, inv, out double value)) continue;
                    if (!double.TryParse(parts[2], NumberStyles.Any, inv, out double sign)) continue;

                    _profile.Add(new ProfileEntry { EsStrike = strike, Value = value, Sign = sign });
                    n++;
                }
            }

            return true;
        }

        // ──────────────────────────────────────────────────────────────────────
        //  DrawAll(): builds the LOGICAL render-item lists (which levels, what
        //  color/dash/label, which profile rows). Runs only on new bar / input
        //  change / settings change — same cadence as before. It does NOT touch
        //  pixels; OnRender() below does that, every frame, from these lists.
        //
        //  Builds into TEMP lists first and only publishes them (via a single
        //  atomic reference swap — NOT Clear()+Add() on the live lists) after a
        //  FULLY successful rebuild. This fixes two separate problems at once:
        //   1. If anything throws partway through the rebuild, the chart keeps
        //      showing its last good frame instead of going blank, and the
        //      actual exception gets logged so it's diagnosable.
        //   2. It eliminates the "Collection was modified; enumeration operation
        //      may not execute" crash: OnBarUpdate (calculation thread) and
        //      OnRender (UI/render thread) run concurrently, and mutating a list
        //      in place while the other thread enumerates it is exactly what
        //      threw that error. A single reference reassignment is atomic, so
        //      OnRender's snapshot reference is always either the complete old
        //      list or the complete new one — never a half-mutated one.
        // ──────────────────────────────────────────────────────────────────────

        private void DrawAll()
        {
            double spot = Close[0];
            var newLines = new List<LineRenderItem>();
            var newProfile = new List<ProfileRenderItem>();

            try
            {
                if (_levels.Count > 0)
                    BuildLevelRenderItems(spot, newLines);

                if (ShowBreakoutLevels)
                {
                    ComputeLocalBos();
                    BuildBosRenderItems(spot, newLines);
                }

                if (ShowStructureLevels)
                {
                    ComputeLocalPA();
                    BuildPaRenderItems(spot, newLines);
                }

                if (ShowProfileBars && _profile.Count > 0)
                    BuildProfileRenderItems(newProfile);

                // Everything above succeeded — publish with a single atomic reference
                // swap (NOT Clear()+AddRange() on the existing list), so OnRender on the
                // other thread never sees a partially-mutated list mid-enumeration.
                _renderLines = newLines;
                _renderProfile = newProfile;

                ClearAll();
                if (ShowSessionBoxes)
                    DrawSessionBoxes();
            }
            catch (Exception ex)
            {
                Print($"[TLADe] DrawAll error on bar {CurrentBar} — keeping last good frame: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private void BuildLevelRenderItems(double spot, List<LineRenderItem> target)
        {
            int maxVisible = MaxGexLevels <= 0 ? 10 : MaxGexLevels;
            int halfMax = (int)Math.Ceiling(maxVisible / 2.0);
            bool maxIsAll = maxVisible >= 999;

            double closestAboveEs = double.NaN, closestBelowEs = double.NaN;
            double closestAboveDist = double.MaxValue, closestBelowDist = double.MaxValue;

            foreach (var lvl in _levels)
            {
                if (!IsGex(lvl.Type)) continue;
                double y0 = ConvertPrice(lvl.EsStrike);
                double dist = Math.Abs(y0 - spot);

                if (y0 > spot && dist < closestAboveDist) { closestAboveDist = dist; closestAboveEs = lvl.EsStrike; }
                else if (y0 <= spot && dist < closestBelowDist) { closestBelowDist = dist; closestBelowEs = lvl.EsStrike; }
            }

            int gexAboveDrawn = 0, gexBelowDrawn = 0;

            foreach (var lvl in _levels)
            {
                double y = ConvertPrice(lvl.EsStrike);

                bool inRange = !ShowOnlyNear || (Math.Abs(spot - y) / Math.Max(1e-9, spot) * 100.0 <= NearPct);

                bool isGex = IsGex(lvl.Type);
                bool isSystem = IsSystem(lvl.Type);
                bool isStructure = IsStructure(lvl.Type);

                bool passesThreshold =
                    !EnableThreshold ||
                    !isGex ||
                    lvl.Magnitude == 0.0 ||
                    lvl.Magnitude >= GexThreshold;

                bool isProtected = isGex && (NearlyEqual(lvl.EsStrike, closestAboveEs) || NearlyEqual(lvl.EsStrike, closestBelowEs));
                bool isAbove = y > spot;

                bool shouldShow = false;

                if (isGex && ShowGexLevels && passesThreshold)
                {
                    if (maxIsAll) shouldShow = true;
                    else if (isProtected) shouldShow = true;
                    else if (isAbove && gexAboveDrawn < halfMax) shouldShow = true;
                    else if (!isAbove && gexBelowDrawn < halfMax) shouldShow = true;
                }
                else if (isSystem && (ShowSystemLevels || (lvl.Type == "ZG" && ShowZeroGamma))) shouldShow = true;
                else if (isStructure) shouldShow = false;

                if (!shouldShow || !inRange)
                    continue;

                Brush lvlBrush = Brushes.Gray;

                if (lvl.Type == "CW")
                {
                    bool flipped = y < spot;
                    lvlBrush = flipped ? _posBrush : _negBrush;
                    if (!maxIsAll && !isProtected) { if (isAbove) gexAboveDrawn++; else gexBelowDrawn++; }
                }
                else if (lvl.Type == "PW")
                {
                    bool flipped = y > spot;
                    lvlBrush = flipped ? _negBrush : _posBrush;
                    if (!maxIsAll && !isProtected) { if (isAbove) gexAboveDrawn++; else gexBelowDrawn++; }
                }
                else if (lvl.Type == "ZG") lvlBrush = Brushes.DarkGray;
                else if (lvl.Type == "MP") lvlBrush = Brushes.Red;
                else if (lvl.Type == "EH" || lvl.Type == "EL") lvlBrush = Brushes.DodgerBlue;
                else if (lvl.Type == "VH" || lvl.Type == "VL") lvlBrush = Brushes.Gray;
                else if (isStructure) lvlBrush = Brushes.DarkGray;

                DashStyleHelper lineStyle = isGex ? DashStyleHelper.Solid :
                                            isSystem ? DashStyleHelper.Dash : DashStyleHelper.Dot;
                int userW = Math.Max(1, Math.Min(10, LevelLineWidth));
                int lineWidth = (lvl.Type == "ZG" || lvl.Type == "MP") ? Math.Max(2, userW) : userW;

                string label = ShowLabels ? $"{FormatPrice(lvl.EsStrike)} {lvl.Label}" : null;

                target.Add(new LineRenderItem
                {
                    PriceY = y,
                    Brush = lvlBrush,
                    Dash = lineStyle,
                    WidthPx = lineWidth,
                    Label = label
                });
            }
        }

        private void BuildBosRenderItems(double spot, List<LineRenderItem> target)
        {
            Brush blBrush = MakeBrush(Color.FromRgb(0x10, 0xB9, 0x81), 255); // emerald — Breakout Long
            Brush bsBrush = MakeBrush(Color.FromRgb(0xF4, 0x3F, 0x5E), 255); // rose    — Breakout Short

            foreach (var lvl in _localBos)
            {
                double y = lvl.EsStrike; // chart-native price, no ConvertPrice
                bool inRange = !ShowOnlyNear || (Math.Abs(spot - y) / Math.Max(1e-9, spot) * 100.0 <= NearPct);
                if (!inRange) continue;

                Brush lvlBrush = lvl.Type == "BL" ? blBrush : bsBrush;
                string display = $"{(EffectiveDisplayTicker() == "SPY" || EffectiveDisplayTicker() == "QQQ" ? y.ToString("0.##", inv) : Math.Round(y).ToString("0", inv))} {lvl.Label}";

                target.Add(new LineRenderItem
                {
                    PriceY = y,
                    Brush = lvlBrush,
                    Dash = DashStyleHelper.Dash,
                    WidthPx = 1,
                    Label = ShowLabels ? display : null
                });
            }
        }

        private void BuildPaRenderItems(double spot, List<LineRenderItem> target)
        {
            Brush paBrush = MakeBrush(Color.FromRgb(0x94, 0xA3, 0xB8), 255); // slate — Structure

            foreach (var lvl in _localPA)
            {
                double y = lvl.EsStrike; // chart-native price
                bool inRange = !ShowOnlyNear || (Math.Abs(spot - y) / Math.Max(1e-9, spot) * 100.0 <= NearPct);
                if (!inRange) continue;

                int paW = Math.Max(1, Math.Min(10, LevelLineWidth));
                string display = $"{(EffectiveDisplayTicker() == "SPY" || EffectiveDisplayTicker() == "QQQ" ? y.ToString("0.##", inv) : Math.Round(y).ToString("0", inv))} {lvl.Label}";

                target.Add(new LineRenderItem
                {
                    PriceY = y,
                    Brush = paBrush,
                    Dash = DashStyleHelper.Dot,
                    WidthPx = paW,
                    Label = ShowLabels ? display : null
                });
            }
        }

        private void BuildProfileRenderItems(List<ProfileRenderItem> target)
        {
            double maxAbs = Math.Max(1e-9, ProfileScaleMax);
            if (AutoScaleProfileMax)
            {
                double dataMax = 0.0;
                for (int i = 0; i < _profile.Count; i++)
                    dataMax = Math.Max(dataMax, Math.Abs(_profile[i].Value));
                maxAbs = Math.Max(maxAbs, dataMax);
            }

            double halfHeightPrice = (Math.Max(1, ProfileBarHeightTicks) * TickSize) / 2.0;

            for (int i = 0; i < _profile.Count; i++)
            {
                var pr = _profile[i];
                double y = ConvertPrice(pr.EsStrike);

                // call=negColor, put=posColor (inverted from level colors, matching TV)
                double lenValue = ProfileAllToRight ? Math.Abs(pr.Value) : pr.Value;
                double lenFraction = lenValue / maxAbs;
                if (Math.Abs(lenFraction) < 1e-6)
                    continue;

                Brush baseBrush = (pr.Sign >= 0) ? _profCallBrush : _profPutBrush;
                Color baseC = ((SolidColorBrush)baseBrush).Color;

                double intensity = Math.Min(1.0, Math.Abs(pr.Value) / maxAbs);
                byte alpha = (byte)Math.Round(255.0 * (0.60 + intensity * 0.40));
                Brush fill = MakeBrush(baseC, alpha);

                target.Add(new ProfileRenderItem
                {
                    PriceY = y,
                    HalfHeightPrice = halfHeightPrice,
                    LenFraction = lenFraction,
                    Fill = fill
                });
            }
        }

        // ──────────────────────────────────────────────────────────────────────
        //  OnRender(): the zoom-stable pixel-based drawing pass. Runs every time
        //  the chart repaints (including live while dragging zoom/pan) — X
        //  positions come from real pixel offsets, never from a cached bar count,
        //  so there's nothing here that can go stale or "squeeze" on zoom.
        //
        //  Snapshots _renderLines/_renderProfile into locals ONCE at the top —
        //  see the comment on those fields for why (thread safety vs DrawAll,
        //  which runs on a different thread).
        // ──────────────────────────────────────────────────────────────────────

        protected override void OnRender(ChartControl chartControl, ChartScale chartScale)
        {
            base.OnRender(chartControl, chartScale);

            if (ChartBars == null || Bars == null || CurrentBar < 1)
                return;

            var lines = _renderLines;
            var profileItems = _renderProfile;

            if (lines.Count == 0 && profileItems.Count == 0)
                return;

            float lastBarX = chartControl.GetXByBarIndex(ChartBars, CurrentBar);

            float baseAnchorX    = lastBarX + Math.Max(0, RightOffsetPixels);
            float labelAnchorX   = baseAnchorX - Math.Max(0, LabelPaddingPixels);
            float profileAnchorX = baseAnchorX + Math.Max(0, ProfileOffsetPixels);
            float lineLeftX      = labelAnchorX - Math.Max(0, LineLeftPixels);
            float lineRightX     = LineRightPixels > 0 ? labelAnchorX + LineRightPixels : labelAnchorX;
            float labelTextX     = labelAnchorX + Math.Max(0, LabelToLineGapPixels);

            SimpleFont font = _labelFont ?? new SimpleFont("Arial", LabelFontSize);

            using (var textFormat = font.ToDirectWriteTextFormat())
            {
                foreach (var item in lines)
                {
                    float y = chartScale.GetYByValue(item.PriceY);

                    using (var lineBrushDx = item.Brush.ToDxBrush(RenderTarget))
                        DrawStrokedLine(lineLeftX, y, lineRightX, y, lineBrushDx, item.WidthPx, item.Dash);

                    if (!string.IsNullOrEmpty(item.Label))
                    {
                        using (var textBrushDx = item.Brush.ToDxBrush(RenderTarget))
                        using (var textLayout = new SharpDX.DirectWrite.TextLayout(
                            NinjaTrader.Core.Globals.DirectWriteFactory, item.Label, textFormat, 2000f, (float)textFormat.FontSize * 3f))
                        {
                            float ty = y - (float)(textLayout.Metrics.Height / 2.0);
                            RenderTarget.DrawTextLayout(new SharpDX.Vector2(labelTextX, ty), textLayout, textBrushDx,
                                SharpDX.Direct2D1.DrawTextOptions.NoSnap);
                        }
                    }
                }

                double profileWidthPixels = Math.Max(1, ProfileWidthPixels);
                foreach (var p in profileItems)
                {
                    float yTop = chartScale.GetYByValue(p.PriceY + p.HalfHeightPrice);
                    float yBot = chartScale.GetYByValue(p.PriceY - p.HalfHeightPrice);
                    float top = Math.Min(yTop, yBot);
                    float height = Math.Max(1f, Math.Abs(yBot - yTop));

                    float lenPixels = (float)(p.LenFraction * profileWidthPixels);
                    float xStart = profileAnchorX;
                    float xEnd = profileAnchorX + lenPixels;
                    float x1 = Math.Min(xStart, xEnd);
                    float width = Math.Max(1f, Math.Abs(xEnd - xStart));

                    using (var fillDx = p.Fill.ToDxBrush(RenderTarget))
                        RenderTarget.DrawRectangle(new SharpDX.RectangleF(x1, top, width, height), fillDx, (float)ProfileOutlineWidthPx);
                }
            }
        }

        // Manual dash/dot pattern via short segments — avoids needing a Direct2D1
        // StrokeStyle factory just to draw a dashed horizontal line.
        private void DrawStrokedLine(float x1, float y1, float x2, float y2, SharpDX.Direct2D1.Brush brush, float width, DashStyleHelper dash)
        {
            if (dash == DashStyleHelper.Solid)
            {
                RenderTarget.DrawLine(new SharpDX.Vector2(x1, y1), new SharpDX.Vector2(x2, y2), brush, width);
                return;
            }

            float dashLen = dash == DashStyleHelper.Dot ? 2f : 6f;
            const float gapLen = 4f;
            float total = dashLen + gapLen;

            float dx = x2 - x1, dy = y2 - y1;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < 0.5f) return;
            float ux = dx / length, uy = dy / length;

            float pos = 0f;
            while (pos < length)
            {
                float segEnd = Math.Min(pos + dashLen, length);
                RenderTarget.DrawLine(
                    new SharpDX.Vector2(x1 + ux * pos, y1 + uy * pos),
                    new SharpDX.Vector2(x1 + ux * segEnd, y1 + uy * segEnd),
                    brush, width);
                pos += total;
            }
        }

        private void ClearAll()
        {
            foreach (var t in _tags)
                RemoveDrawObject(t);
            _tags.Clear();
        }

        private bool IsGex(string t) => t == "CW" || t == "PW" || t == "GL";
        private bool IsSystem(string t) => t == "ZG" || t == "MP" || t == "EH" || t == "EL" || t == "VH" || t == "VL";
        private bool IsStructure(string t) => t == "PDH" || t == "PDL" || t == "PWH" || t == "PWL";

        private bool NearlyEqual(double a, double b)
        {
            if (double.IsNaN(a) || double.IsNaN(b)) return false;
            return Math.Abs(a - b) < 1e-9;
        }

        private string EffectiveDisplayTicker()
        {
            if (AutoDetectTicker && Instrument != null && Instrument.MasterInstrument != null)
            {
                string sym = (Instrument.MasterInstrument.Name ?? "").ToUpperInvariant();
                if (sym.StartsWith("MNQ") || sym.StartsWith("NQ") || sym == "NDX" || sym == "QQQ")
                    return "NQ";
                if (sym.StartsWith("MES") || sym.StartsWith("ES") || sym == "SPX" || sym == "SPY")
                    return "ES";
            }
            return DisplayTicker ?? "ES";
        }

        private bool IsNqFamily()
        {
            string t = EffectiveDisplayTicker().ToUpperInvariant();
            return t == "NQ" || t == "NDX" || t == "QQQ";
        }

        private double ConvertPrice(double esPrice)
        {
            string t = EffectiveDisplayTicker().ToUpperInvariant();
            switch (t)
            {
                case "SPX": return esPrice - EsSpxSpread;
                case "SPY": return (esPrice - EsSpxSpread) / 10.0;
                case "NQ":  return esPrice;
                case "NDX": return esPrice - NqNdxSpread;
                case "QQQ": return (esPrice - NqNdxSpread) / 40.0;
                default:    return esPrice;
            }
        }

        private string FormatPrice(double esPrice)
        {
            double converted = ConvertPrice(esPrice);
            string t = EffectiveDisplayTicker().ToUpperInvariant();
            if (t == "SPY" || t == "QQQ")
                return converted.ToString("0.##", inv);
            return Math.Round(converted).ToString("0", inv);
        }

        private Brush MakeBrush(Color c, byte alpha)
        {
            var bc = Color.FromArgb(alpha, c.R, c.G, c.B);
            var b = new SolidColorBrush(bc);
            if (b.CanFreeze) b.Freeze();
            return b;
        }

        private void UpdateThemeBrushes()
        {
            _posColor = (Color)ColorConverter.ConvertFromString("#22c55e");
            _negColor = (Color)ColorConverter.ConvertFromString("#ef4444");

            string theme = (Theme ?? "").Trim();

            if (theme.Equals("Boreal", StringComparison.OrdinalIgnoreCase))
            {
                _posColor = (Color)ColorConverter.ConvertFromString("#22d3ee");
                _negColor = (Color)ColorConverter.ConvertFromString("#f472b6");
            }
            else if (theme.Equals("Lady Trader", StringComparison.OrdinalIgnoreCase))
            {
                _posColor = (Color)ColorConverter.ConvertFromString("#2dd4bf");
                _negColor = (Color)ColorConverter.ConvertFromString("#c084fc");
            }

            var pb = new SolidColorBrush(_posColor);
            var nb = new SolidColorBrush(_negColor);
            if (pb.CanFreeze) pb.Freeze();
            if (nb.CanFreeze) nb.Freeze();
            _posBrush = pb;
            _negBrush = nb;

            string bcs = (BarColorStyle ?? "").Trim();
            if (bcs.Equals("Greyscale", StringComparison.OrdinalIgnoreCase))
            {
                _profCallBrush = new SolidColorBrush(Color.FromRgb(0xa0, 0xa0, 0xa0));
                _profPutBrush  = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50));
            }
            else if (bcs.Equals("Custom", StringComparison.OrdinalIgnoreCase))
            {
                _profCallBrush = new SolidColorBrush(CustomBarCallColor);
                _profPutBrush  = new SolidColorBrush(CustomBarPutColor);
            }
            else
            {
                _profCallBrush = _negBrush;
                _profPutBrush  = _posBrush;
            }
            if (((SolidColorBrush)_profCallBrush).CanFreeze) ((SolidColorBrush)_profCallBrush).Freeze();
            if (((SolidColorBrush)_profPutBrush).CanFreeze)  ((SolidColorBrush)_profPutBrush).Freeze();
        }

        // -------------------------
        // Inputs
        // -------------------------
        [Display(Name = "Auto-detect Ticker from chart symbol",
                 Description = "When on, MNQ/NQ/NDX/QQQ charts read NDX levels and MES/ES/SPX/SPY charts read SPX levels — regardless of the Display Ticker setting below. Uncheck to force the Display Ticker manually (e.g. plot SPX levels on an ES chart).",
                 GroupName = "Ticker Settings", Order = -1)]
        public bool AutoDetectTicker { get; set; }

        [Display(Name = "Display Ticker (ES/SPX/SPY/NQ/NDX/QQQ)",
                 Description = "Manual family selector. Only honoured when Auto-detect is off.",
                 GroupName = "Ticker Settings", Order = 0)]
        public string DisplayTicker { get; set; }

        [Display(Name = "ES-SPX Spread", GroupName = "Ticker Settings", Order = 1)]
        public double EsSpxSpread { get; set; }

        [Display(Name = "NQ-NDX Spread (default 40)", GroupName = "Ticker Settings", Order = 2)]
        public double NqNdxSpread { get; set; }

        [Display(Name = "Chart Time Zone Mode",
                 Description = "What time zone your chart's bar timestamps are actually in. Sessions, AVWAPs and BOS levels all key off this. If you run your charts on NY time regardless of where you live, pick 'AlreadyExchangeTime'. Leave 'MachineLocal' if your charts follow your Windows PC's local time zone (old default behavior).",
                 GroupName = "Ticker Settings", Order = 3)]
        public ChartTimeZoneMode ChartTimeZoneMode { get; set; }

        [Range(-14.0, 14.0)]
        [Display(Name = "  ↳ Custom Offset From ET (hours)",
                 Description = "Only used when Chart Time Zone Mode = CustomOffsetHours. Positive = your chart time is AHEAD of ET (subtracted to get ET); negative = behind. Note: a fixed offset does NOT auto-adjust for DST — prefer AlreadyExchangeTime when possible.",
                 GroupName = "Ticker Settings", Order = 4)]
        public double CustomOffsetFromEtHours { get; set; }

        [Display(Name = "GEX Data (paste from TLADe)", GroupName = "General Settings", Order = 0)]
        public string GexDataInput { get; set; }

        [Display(Name = "Show GEX Levels (CW/PW/GL)", GroupName = "Level Visibility", Order = 0)]
        public bool ShowGexLevels { get; set; }

        [Display(Name = "Show System Levels (ZG/MP/EH/EL/VH/VL)", GroupName = "Level Visibility", Order = 1)]
        public bool ShowSystemLevels { get; set; }

        [Display(Name = "Show Structure Levels (PDH/PDL/PWH/PWL)", GroupName = "Level Visibility", Order = 2)]
        public bool ShowStructureLevels { get; set; }

        [Display(Name = "Show Zero Gamma line (even when System off)", GroupName = "Level Visibility", Order = 8)]
        public bool ShowZeroGamma { get; set; }

        [Range(1, 999)]
        [Display(Name = "Max GEX Levels (999=All)", GroupName = "Level Visibility", Order = 3)]
        public int MaxGexLevels { get; set; }

        [Display(Name = "Show only levels near price", GroupName = "Level Visibility", Order = 4)]
        public bool ShowOnlyNear { get; set; }

        [Range(0.1, 25.0)]
        [Display(Name = "  ↳ Radius (%)", GroupName = "Level Visibility", Order = 5)]
        public double NearPct { get; set; }

        [Display(Name = "Enable GEX Threshold Filter", GroupName = "Level Visibility", Order = 6)]
        public bool EnableThreshold { get; set; }

        [Range(0.0, 5000.0)]
        [Display(Name = "  ↳ Min GEX Magnitude (M)", GroupName = "Level Visibility", Order = 7)]
        public double GexThreshold { get; set; }

        [Display(Name = "Theme (Wall Street Classic/Boreal/Lady Trader)", GroupName = "Colors", Order = 0)]
        public string Theme { get; set; }

        [Display(Name = "Bar Color Style (Theme Colors/Greyscale/Custom)", GroupName = "Colors", Order = 1)]
        public string BarColorStyle { get; set; }

        [XmlIgnore]
        [Display(Name = "  ↳ Custom Call Bar Color", GroupName = "Colors", Order = 2)]
        public System.Windows.Media.Color CustomBarCallColor { get; set; }

        [XmlIgnore]
        [Display(Name = "  ↳ Custom Put Bar Color", GroupName = "Colors", Order = 3)]
        public System.Windows.Media.Color CustomBarPutColor { get; set; }

        // ── Layout — all pixel-based (zoom-stable). See OnRender() for how these combine. ──

        [Range(0, 2000)]
        [Display(Name = "Right Offset (pixels)",
                 Description = "How far right of the last bar, in screen pixels, the whole level-line/label/profile layout starts.",
                 GroupName = "Layout", Order = 0)]
        public int RightOffsetPixels { get; set; }

        [Range(0, 2000)]
        [Display(Name = "Label Padding (pixels, pulls left)",
                 Description = "Moves the label/line anchor left (toward price) from the base offset, so the profile doesn't overwrite it.",
                 GroupName = "Layout", Order = 1)]
        public int LabelPaddingPixels { get; set; }

        [Range(0, 2000)]
        [Display(Name = "Profile Extra Offset (pixels, pushes right)",
                 Description = "Moves the profile further right of the base offset, past the labels.",
                 GroupName = "Layout", Order = 2)]
        public int ProfileOffsetPixels { get; set; }

        [Display(Name = "Show Labels", GroupName = "Price Levels Style", Order = 0)]
        public bool ShowLabels { get; set; }

        [Range(6, 50)]
        [Display(Name = "Label Font Size", GroupName = "Price Levels Style", Order = 1)]
        public int LabelFontSize { get; set; }

        [Range(0, 5000)]
        [Display(Name = "Line Left (pixels, from label)", GroupName = "Price Levels Style", Order = 2)]
        public int LineLeftPixels { get; set; }

        [Range(0, 2000)]
        [Display(Name = "Line Right (pixels, from label)", GroupName = "Price Levels Style", Order = 3)]
        public int LineRightPixels { get; set; }

        [Range(0, 300)]
        [Display(Name = "Label-To-Line Gap (pixels)",
                 Description = "Small gap between the line's right end and where the label text starts.",
                 GroupName = "Price Levels Style", Order = 4)]
        public int LabelToLineGapPixels { get; set; }

        [Range(1, 10)]
        [Display(Name = "Level Line Width (GEX/system, pixels)", GroupName = "Price Levels Style", Order = 5)]
        public int LevelLineWidth { get; set; }

        [Display(Name = "Show Profile Bars (P:)", GroupName = "Profile", Order = 0)]
        public bool ShowProfileBars { get; set; }

        [Display(Name = "Profile Bars All To Right (puts too)", GroupName = "Profile", Order = 1)]
        public bool ProfileAllToRight { get; set; }

        [Range(1, 2000)]
        [Display(Name = "Profile Width (pixels)", GroupName = "Profile", Order = 2)]
        public int ProfileWidthPixels { get; set; }

        [Range(1, 50)]
        [Display(Name = "Profile Bar Height (ticks)", GroupName = "Profile", Order = 3)]
        public int ProfileBarHeightTicks { get; set; }

        [Range(0.1, 1000.0)]
        [Display(Name = "Profile Scale Max", GroupName = "Profile", Order = 4)]
        public double ProfileScaleMax { get; set; }

        [Display(Name = "Auto Scale Profile Max", GroupName = "Profile", Order = 5)]
        public bool AutoScaleProfileMax { get; set; }

        [Range(10, 5000)]
        [Display(Name = "Max Profile Rows", GroupName = "Profile", Order = 6)]
        public int MaxProfileRows { get; set; }

        [Range(1, 10)]
        [Display(Name = "Profile Outline Width (pixels)",
                 Description = "Profile bars are drawn hollow (outline only), matching the original look.",
                 GroupName = "Profile", Order = 7)]
        public int ProfileOutlineWidthPx { get; set; }

        [Display(Name = "Auto-Fetch from TLADe API", GroupName = "General Settings", Order = 1)]
        public bool AutoFetchEnabled { get; set; }

        [Display(Name = "API Key (from TLADe Terminal)", GroupName = "General Settings", Order = 2)]
        public string ApiKey { get; set; }

        [Display(Name = "Show Status Text", GroupName = "Developer", Order = 0)]
        public bool ShowStatusText { get; set; }

        [Display(Name = "Show Breakout Levels (BOS H4/H1)",
                 Description = "Break-of-Structure levels computed locally from the chart's own bars — same strict rule as the TLADe terminal (body beyond the level > shadow, invalidated by any later close back through).",
                 GroupName = "Level Visibility", Order = 8)]
        public bool ShowBreakoutLevels { get; set; }

        [Display(Name = "Show Session AVWAP — Asia", GroupName = "Session AVWAP", Order = 0)]
        public bool ShowAvwapAsia { get; set; }

        [Display(Name = "Show Session AVWAP — EU", GroupName = "Session AVWAP", Order = 1)]
        public bool ShowAvwapEU { get; set; }

        [Display(Name = "Show Session AVWAP — US", GroupName = "Session AVWAP", Order = 2)]
        public bool ShowAvwapUS { get; set; }

        [Display(Name = "Show Session AVWAP — Prev Day US", GroupName = "Session AVWAP", Order = 3)]
        public bool ShowAvwapPD { get; set; }

        [Display(Name = "Show Historical AVWAP (beyond lookback)",
                 Description = "When off, AVWAP lines only stay visible within the AVWAP Lookback window below.",
                 GroupName = "Session AVWAP", Order = 4)]
        public bool ShowHistoricalAvwap { get; set; }

        [Range(1, 8)]
        [Display(Name = "AVWAP Line Width", GroupName = "Session AVWAP", Order = 5)]
        public int AvwapLineWidth { get; set; }

        [Range(1, 500)]
        [Display(Name = "AVWAP Lookback (Hours)",
                 Description = "How far back, in hours from the chart's last bar, AVWAP lines stay visible. Ignored when 'Show Historical AVWAP' is on.",
                 GroupName = "Session AVWAP", Order = 6)]
        public int AvwapLookbackHours { get; set; }

        [Display(Name = "Show Session Boxes", GroupName = "Session Boxes", Order = 0)]
        public bool ShowSessionBoxes { get; set; }

        [Display(Name = "  ↳ Asia (18:00–03:00 ET)", GroupName = "Session Boxes", Order = 1)]
        public bool ShowBoxAsia { get; set; }

        [Display(Name = "  ↳ EU (03:00–08:00 ET)", GroupName = "Session Boxes", Order = 2)]
        public bool ShowBoxEU { get; set; }

        [Display(Name = "  ↳ Pre (08:00–09:30 ET)", GroupName = "Session Boxes", Order = 3)]
        public bool ShowBoxPre { get; set; }

        [Display(Name = "  ↳ US (09:30–16:00 ET)", GroupName = "Session Boxes", Order = 4)]
        public bool ShowBoxUS { get; set; }

        [Display(Name = "Show Historical Sessions (beyond lookback)", GroupName = "Session Boxes", Order = 5)]
        public bool ShowHistoricalSessions { get; set; }

        [Range(1, 500)]
        [Display(Name = "Session Box Lookback (Hours)",
                 Description = "How far back, in hours from the chart's last bar, to draw session boxes. Ignored when 'Show Historical Sessions' is on.",
                 GroupName = "Session Boxes", Order = 6)]
        public int SessionBoxLookbackHours { get; set; }
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
	public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
	{
		private TLADeGexDashboardNT[] cacheTLADeGexDashboardNT;
		public TLADeGexDashboardNT TLADeGexDashboardNT()
		{
			return TLADeGexDashboardNT(Input);
		}

		public TLADeGexDashboardNT TLADeGexDashboardNT(ISeries<double> input)
		{
			if (cacheTLADeGexDashboardNT != null)
				for (int idx = 0; idx < cacheTLADeGexDashboardNT.Length; idx++)
					if (cacheTLADeGexDashboardNT[idx] != null &&  cacheTLADeGexDashboardNT[idx].EqualsInput(input))
						return cacheTLADeGexDashboardNT[idx];
			return CacheIndicator<TLADeGexDashboardNT>(new TLADeGexDashboardNT(), input, ref cacheTLADeGexDashboardNT);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.TLADeGexDashboardNT TLADeGexDashboardNT()
		{
			return indicator.TLADeGexDashboardNT(Input);
		}

		public Indicators.TLADeGexDashboardNT TLADeGexDashboardNT(ISeries<double> input )
		{
			return indicator.TLADeGexDashboardNT(input);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.TLADeGexDashboardNT TLADeGexDashboardNT()
		{
			return indicator.TLADeGexDashboardNT(Input);
		}

		public Indicators.TLADeGexDashboardNT TLADeGexDashboardNT(ISeries<double> input )
		{
			return indicator.TLADeGexDashboardNT(input);
		}
	}
}

#endregion
