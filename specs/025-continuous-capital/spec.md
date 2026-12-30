# Sprint 1D.3 — Continuous capital and drawdown

## Acceptance
- Run each frozen robustness case over one complete research interval with a single starting capital, strategy instance, position state and risk history. No monthly refill or forced monthly close. Each distinct stress case remains independent.
- Reports explicitly identify capital mode. Legacy monthly confirm/validate and walk-forward remain available for diagnostic research, but cannot return a positive Edge verdict. Their pooled statistics are not portfolio performance.
- Require continuous capital mode for evidence registration; reject legacy/reset reports and inconsistent starting/final capital. Regenerate evidence created under prior monthly semantics.
- Report maximum realized drawdown and mark-to-market (estimated liquidation at observed bar closes, after modeled spread, commission and swap). Track absolute and percentage maxima separately.
- Synthetic regressions demonstrate continuity across month boundaries, rejection of monthly evidence, and unrealized drawdown not captured by realized balance.

## Limits
The mark-to-market measure uses observed bar closes, not intrabar extrema or tick replay; risk engine eligibility still uses realized account state. A continuous frozen strategy is single-instrument, not a combined GOLD/BTC portfolio. Existing adaptive walk-forward is still independently restarted: a causal strategy-switching engine with continuous positions/account is separate work. In-sample and out-of-sample start separate accounts deliberately. The monthly diagnostic's pooled net/nominal return and max per-window drawdown must not be read as one account. No holdout/forward, live orders, or claim of edge. Research datasets are not available in this development environment; run verified pre-reserved research exports only after CI.
