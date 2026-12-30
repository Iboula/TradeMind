# ADR-0034: Reserved Final Period, Trial Ledger and Rolling Walk-Forward

## Status

The sequential significance formula below is superseded by ADR-0035 (proposed in spec 019). Historical decisions are retained for audit.

Proposed for TradeMind AI Lab, spec 011 (research protocol awaiting Ibrahima's review).

## Context

After the first candidates failed (ADR-0033), the search continues with more strategy families on BTC. Each extra family tested raises the chance that one passes by luck. A single in-sample/out-of-sample split reused many times stops being out of sample.

## Decision

- The period from 2026-09-01 (server time) is reserved. Every command except `holdout` removes it from the data.
- Research uses a rolling walk-forward on January 2025 to August 2026: tune on 6 calendar months, test the chosen variant on the next 2, roll by 2. Each month restarts from the same capital (ADR-0033 revision). Only test months are judged.
- A candidate goes to the reserved period only after passing the walk-forward, with its variant frozen. Each use is appended to `research/holdout-ledger.jsonl`, committed to the repository. Trial n on an instrument needs p < 0.05 / n against random entries (Bonferroni), with at least 10 / threshold random runs; a variant may use the reserved period once.
- Four new families: Bollinger squeeze breakout, 2-period RSI pullback in trend, time-of-day momentum, and the RSI pullback filtered to calm volatility regimes.

## Consequences

- The cost of trying many ideas is explicit and cumulative; the reserved period cannot be silently reused.
- Bonferroni is conservative; with few trials it is acceptable and simple to audit.
- The three families of spec 010 have seen the reserved period; the ledger refuses them (`HoldoutLedger.SeenReservedPeriod`). The period is only new for later families.
- First run: none of the seven families passed the walk-forward, so the ledger is still empty. Random entries lose about 0.08R per trade, the spread cost on the small stops a 300 EUR account allows.

## Alternatives considered

- White's reality check or Hansen's SPA: stronger but heavier; can replace Bonferroni if many trials accumulate.
- Waiting for new live data as the holdout: slower; paper trading (G3) will provide it anyway.
