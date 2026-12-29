# Research records

`holdout-ledger.jsonl` is created by `trademind-backtest holdout` the first time a candidate is tested on the reserved final period (from 2026-09-01). It is append-only and must be committed: every line is a trial, and trial n on an instrument must reach p < 0.05 / n. Never edit or delete lines. See specs/011-strategy-research and ADR-0034.

The reserved period is only new for families introduced from spec 011 on: donchian, opening-range and ema-pullback were tuned and judged on September to December 2026 in spec 010, and the ledger refuses them.

Diagnostics (`diagnostics-*.md`) are explorations outside the protocol: they never read the reserved period and add no ledger line.

Forward tests (`forward-plan-*.json`, spec 016) are pre-registered before their first bar exists; `trademind-backtest forward` reads only bars from the plan's start and gives a verdict only at the plan's trade count or decision date.

On 2026-12-29, `rsi2-calm` on NAS100 read the reserved period once by mistake (a test plan starting in 2025, at a simulated 3,000 EUR: NOEDGE, +0.02R). The reserved period is no longer new for that pair. See specs/016-forward-test.
