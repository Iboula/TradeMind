# ADR-0033: Out-of-Sample Validation Against a Random-Entry Benchmark

## Status

Accepted for TradeMind AI Lab, spec 010 (part 1).

## Context

Gate G2 requires a statistically demonstrated edge after costs. Tuning parameters on the same data used to judge them overstates performance, and a small positive backtest can easily be luck. Only four months of M1 data are available today (September to December 2026), so a rolling walk-forward is not yet meaningful.

## Decision

- Split the period by time: the first 60% is in-sample, the rest out-of-sample; no bar is in both.
- Each strategy has a small fixed parameter grid. Every variant runs on the in-sample part; the variant with the best expectancy in R among those with at least 10 trades is selected. Only that variant runs, once, on the out-of-sample part.
- Out of sample, compute a bootstrap 95% interval (10,000 resamples) of the mean R per trade, and run 200 random-entry backtests at the same signal frequency, with the same costs and the production risk engine. The one-sided p-value is the share of random runs at least as good as the strategy, with the +1 correction.
- Verdict: `Edge` needs at least 30 out-of-sample trades, a positive net result after costs, a lower bound above zero and p < 0.05. `NoEdge` lists the failed conditions. `Inconclusive` means fewer than 30 trades.
- Every variant must pass the lookahead check (ADR-0032) before validation runs.

## Consequences

- A strategy cannot be promoted on in-sample results; the report always shows all variants tried, so the amount of searching is visible.
- No correction for multiple strategies yet: with about 80 variants tried across strategies and timeframes, a single `Edge` on four months of data must be confirmed on the longer export before it counts. Part 2 adds a rolling walk-forward and a multiple-testing correction.
- On the first export, no strategy reached `Edge`. The EMA pullback on BTC (15-minute bars) was closest: 80 out-of-sample trades, +0.26R, interval [-0.05R; 0.57R], better than 98.5% of random runs.

## Revision (part 2, long export)

- `confirm` judges one variant frozen in advance on fresh data, with the same criteria and no tuning.
- A 10% drawdown stop early in a 20-month test ended it after 14 trades. With `--restart monthly`, each calendar month restarts from the same capital with an empty risk history, and trades (and random benchmark runs) are pooled. The risk engine itself is unchanged; this only makes long periods measurable.
- Result: the EMA pullback candidate, frozen, lost on January 2025 to August 2026 (778 trades, -0.07R, random entries as good in 47% of runs) and is rejected. No strategy shows an edge on BTC over 2025–2026; gold cannot be traded at 300 EUR with 1% risk.

## Alternatives considered

- Judging on the full period: rejected, it rewards overfitting.
- Rolling walk-forward now: deferred until more data, each window would hold too few trades.
- Permutation of returns instead of random entries: random entries through the same engine keep the real costs, sizing and risk rejections, which matter at 300 EUR.
