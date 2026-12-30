# Spec 019 — Backtest integrity (Sprint 1, lot A)

Status: proposed for review; no live trading, no historical performance claim.

## Problem and scope

The existing bar replay moves structural stops/targets with the next open, and sizes using the configured spread rather than the spread used by the simulated fill. The reserved-data protocol also has an unbounded sequence of per-instrument significance thresholds.

## Acceptance criteria

- AC1: existing relative signals retain their entry-relative levels. Absolute levels are optional, in bid-chart points; short trigger levels use the entry spread to convert to ask.
- AC2: a gap that places an absolute stop/target on the wrong side of the entry is rejected instead of moving the level.
- AC3: SMT and ICT preserve their structural levels from the decision, while the existing distance fields remain available. For fixed-R signals the target is frozen at decision time; realized R can change with the fill.
- AC4: sizing uses the simulated entry spread and commission; the existing risk policy and quantity flooring remain authoritative. Later gaps/spread changes can still exceed the budget.
- AC5: the shared holdout ledger allocates alpha globally across instruments as 0.05/(n*(n+1)). Legacy incompatible ledgers fail closed; do not delete or rewrite prior records.
- AC6: the existing reserved boundary cannot be overridden via CLI; p-values retain their calculation precision.
- AC7: regression tests use synthetic bars only. No reserved data, real orders, or historical profitability claims.

## Out of scope for lot A

Matched random benchmarks, block bootstrap, stronger anti-lookahead checks, immutable experiment manifests, ledger locking/path enforcement and full reserved-data isolation, continuous portfolio reports, tick-level replay, margin/mark-to-market, and full ICT retracement fidelity remain pending. The current benchmark is not yet a definitive test of directional edge. Do not promote any strategy based on this lot.
