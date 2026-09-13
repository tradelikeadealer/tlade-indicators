# TLADe GEX Levels — TradingView — changelog

## 3.5.0 — 13 September 2026 (ES/SPX/SPY)

Labels
- One name per level: "7466 Put Wall", "7688 Zero Gamma", "7646 EM High Globex". No more code + name.
- Structure levels read "Previous Day High", not "Prior".
- Session AVWAP labels moved next to the other labels (Label Side setting) and read "7650.25 AVWAP Asia". They used to hide under the price axis.
- Breakout labels now carry direction and timeframe: "▲ BO L H1 7650.25", "▼▼ BO S H4", "▲▲▲ BO L D" (▲▲▲▲ W, ▲▲▲▲▲ M).

Behaviour
- "Current day" is the last futures day on the chart (18:00 to 17:00 ET), not the last 30 hours. AVWAPs and session boxes no longer disappear on weekends and holidays.
- Breakouts are detected and invalidated on closed bars of their own timeframe. A long BO H1 stays alive until a bearish H1 bar closes below it. The previous version tested the developing bar in realtime and killed a daily breakout on any 1-minute close.
- PDH/PDL/PWH/PWL come from the same closed-bar series: always yesterday's, on history too.
- Confluence band is a percentage of the EM range (default 7% = ±3.5%) instead of a fixed 5 points. No EM in the data, no zones.
- Breakout Structure has a group switch and a "Keep last N per timeframe" setting (default 2).
- Nothing is drawn on timeframes above 1H unless "Draw on timeframes above 1H" is on.
- New level codes EHR / ELR = EM High / Low RTH (the expected move re-anchored at the 09:30 open), drawn when the data carries them. EM High/Low are now labelled "Globex".
- Alerts on GEX and system levels: a close crossing a Call/Put Wall, Zero Gamma, Max Pain, EM or Vol Band fires once per bar close. Breakout alerts unchanged. Each family has its own switch. Create the alert with "Any alert() function call".

Defaults
- On: Call/Put Walls, System (ZG, Max Pain, EM, Vol Bands), Delta Flip, GEX Profile Bars, Session AVWAPs.
- Off: Structure, Charm Magnet, Session Boxes, Confluence Zones, Breakout Structure (1H/4H/D preselected when you turn the group on), Alerts.
- Weekly seed data updated to 13 September 2026.

Unchanged
- Wall flip: two consecutive 5-minute closes beyond the strike, colour = nature, "↺" suffix.

## 3.5.0 — 13 September 2026 (NQ/NDX/QQQ)

Same changes as the ES/SPX/SPY file (rebuilt from it — the two differ only in ticker handling and seed), plus:
- NQ to NDX spread: no built-in default any more. If the data string has no S: value, strikes stay in NQ points instead of being shifted by a stale number. The QQQ ratio still comes from R: and, when missing, levels stay hidden with a warning.
- Weekly seed data updated to 13 September 2026 (S:29.86, R:41.074).
