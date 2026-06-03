# Community indicators

User-contributed indicators for the TLADe terminal. Anything from "the moving average ribbon I always use" to "my Wyckoff phase detector" to "an experimental delta-divergence overlay" — if it's useful to you, it might be useful to someone else.

## How to contribute

1. Fork this repository.
2. Add your indicator under `community/<your-handle>/<indicator-name>.ts`. One folder per author keeps things tidy and makes attribution unambiguous.
3. Open a PR with a short description: what it does, what dataset / timeframe / ticker it was built for, anything a reviewer should test.
4. The TLADe team reviews for the [safety rules](../sdk/README.md#safety-rules-for-the-community-folder) and merges with your author credit intact.

## Layout

```
community/
└── your-handle/
    ├── README.md           ← optional — short bio + list of your indicators
    └── indicator-name.ts   ← the actual indicator (default export TLADeIndicator)
```

## Code style

No build step, no bundler — every indicator is a single self-contained `.ts` file that imports only from `../../sdk/`. The terminal compiles the module on load. Keep external dependencies at zero so the loader stays simple.

## Visibility in the terminal

Merged community indicators appear in the terminal's Indicators modal under a separate **"Community"** section, listed alphabetically by author handle. Users can enable / disable them like any other indicator.

## Authorship & license

By submitting a PR you agree your contribution is published under this repository's MIT license. Your handle appears in the indicator's `author` field, the PR commit history, and the modal credit line. Nothing about your code becomes "ours" — the open source license is symmetric.

## Quality bar

Community indicators don't have to be polished or universally useful — they have to be **safe** and **work**. A scrappy 50-line script that solves one trader's specific need is a fair PR. An indicator that calls an unknown remote endpoint or modifies the DOM is not.

Tip: before submitting, load your indicator into your own terminal session via "Load custom indicator" and use it for a few sessions. The PR is much smoother when the indicator is already battle-tested.
