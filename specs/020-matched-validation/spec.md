# Spec 020 — Matched direction and temporal bootstrap (Sprint 1 lot B)

Status: proposed, conditional research diagnostics only.

## Acceptance criteria
- Record valid original opportunities before risk sizing, using resolved chart distances and holding limit.
- Replay the same decision schedule with original, inverted or seeded random directions using the same market data, fill engine, costs and risk policy.
- Original-direction replay reproduces geometry and time exit for an eligible synthetic opportunity; inversion preserves distance magnitude. Risk rejection is not bypassed.
- Publish the number of offered opportunities, runs with trades, median realized trade count, net profit, mean R and descriptive tail fraction. No-trade runs are counted separately.
- Use a temporal bootstrap of fixed non-overlapping seven-day broker-time blocks of entry times, resampling active blocks with replacement and calculating trade-weighted means. Seeded and reproducible.
- A positive historical result with fewer than eight active blocks is inconclusive. A candidate must beat the median matched net profit and mean R in addition to existing research gates.
- Keep the old IID bootstrap helper for historical comparison; current report uses temporal interval, not IID.
- Synthetic tests only; no holdout or real orders.

## Limitations and pending work
The matched schedule is conditional on the original strategy's flat state, and does not include original signals invalidated by gaps or levels. Replay positions may overlap the schedule and skip entries. Risk can reject trades, and short/long costs may differ. Thus the descriptive fraction is not a calibrated permutation p-value. The legacy random-entry benchmark is unchanged and its p-value is not a proof of edge; a separately pre-registered null model and independent data are required before any promotion.

Blocks preserve within-block trade dependence, not dependence across blocks; active-only blocks condition on trading activity. Eight blocks is a conservative engineering screen, not a statistical guarantee. Further work: block-length sensitivity, regime-matched timing null, stronger anti-lookahead and holdout isolation, immutable manifests, continuous portfolio reporting and real historical development-period replay.
