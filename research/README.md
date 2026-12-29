# Research records

`holdout-ledger.jsonl` is created by `trademind-backtest holdout` the first time a candidate is tested on the reserved final period (from 2026-09-01). It is append-only and must be committed: every line is a trial, and trial n on an instrument must reach p < 0.05 / n. Never edit or delete lines. See specs/011-strategy-research and ADR-0034.
