# TLADe indicators — FINAL

**This folder is the only source of truth for every TLADe chart indicator, on every platform.**
Nothing that lives anywhere else in the repositories (`bridge/bridges/*`, `terminal/deploy/*`,
zips, `original/` folders, `_archive_*`) is authoritative once a file exists here. Those copies are
history and will be cleaned up.

## The rule (Stefano, 13 September 2026)

1. Every indicator is brought to the **canonical feature set** — the set of the TradingView ES Pine
   as published on TradingView (`tradingview/gex_es_spx_spy.pine`). One list, identical on every
   platform. What a platform is missing gets added; what it has in excess stays but is not touched.
2. Once an indicator reaches the set it is **frozen**: bug fixes only, no new features, forever.
   From that point on, development of indicators happens only in the community repository and
   through XTFlow.
3. A frozen file carries its version in the header and in `VERSION.md` here. Two builds with the
   same version number are the same file.

## Status

| platform | file | status |
|---|---|---|
| TradingView ES/SPX/SPY | `tradingview/gex_es_spx_spy.pine` | **FROZEN 3.5.0** — the base. Published on TradingView 13/9/2026 |
| TradingView NQ/NDX/QQQ | `tradingview/gex_nq_ndx_qqq.pine` | **FROZEN 3.5.0** — rebuilt from the ES file; differs only in ticker handling and seed |
| NinjaTrader 8 | `ninjatrader/TLADeGexDashboardNT.cs` | **FROZEN 3.5.0** — at the canonical set; compiled against NT8 8.1; published on the `latest` release |
| TradingView Quantum Field Ladder | `tradingview/quantum_field_ladder.pine` | candidate |
| ATAS | `atas/TLAdeGexDashboardATAS.cs` (+ `TLAdeBridgeATAS.dll`) | **FROZEN 3.5.0** — canonical set; the DLL is the full build (bridge + Dashboard + Quantum Field Ladder) against ATAS 8.0.14.399, shipped in `TLADe-ATAS-Bundle.zip` on the `latest` release |
| MotiveWave | `motivewave/TLADeGexDashboard.java` (+ `.jar`) | **FROZEN 3.5.0** — compiled with JDK 26 against mwave_sdk; release `motivewave-v3.5.0` |

Previous versions (before 3.5): `tlade-bridges` release `indicators-pre-3.5` and `bridges/_archive_2026-09-13/`.

"Candidate" = copied from `bridge/bridges` at commit `3326fb1` (6 Sep 2026) as the starting point.
Not frozen. Not yet at the canonical set.

## What is not in this folder on purpose

- Data bridges (IB, Rithmic, NT8/ATAS local feeds): they are not indicators. They stay in
  `bridge/bridges/*` and follow their own rules.
- Build artefacts (zip, dll, jar): produced from these sources at release time, never edited.
