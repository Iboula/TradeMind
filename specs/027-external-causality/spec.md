# 027 — External input and ICT causality (Sprint 2B.1)

## Findings from main at cb26be23
- `research/kronos/forecast.py`: raw gzip without manifest, hardcoded point, resample admitted partial buckets, history could span gaps, forecast origin assumed immediate availability, mutable model names.
- `ExternalData/TimedSeries.cs` (KronosForecasts) and `Strategies/DataStrategies.cs` (KronosForecastStrategy): origin is treated as availability; the primary bar lookahead check cannot prove upstream causality or model training cutoff.
- `Strategies/DataStrategies.cs` (SmtDivergenceStrategy): incomplete reference buckets were treated as complete; missing minutes can conceal matching sweeps.
- Same file (IctLiquiditySweepStrategy.Side.Step): checked only the lower Fibonacci boundary after injection; required order-block overlap at setup but not entry.
- `Validation/StrategyValidator.cs` exposes a Trials setting; `Backtesting.Cli/Program.cs` does not set it for the baseline batch. Family-level correction and independent confirmation remain necessary.

## Acceptance
Refuse incomplete/duplicate SMT reference buckets; do not use subsequent candle data. Require ICT entry touch within the overlap of the Fibonacci zone and order block; retain symmetric rules for buys/sells. Require a research-only hashed BTC demo manifest, actual point and contiguous complete M15 input windows for Kronos. Tests must use synthetic data, not protected or broker history. No promotion, real trades or claims of profitability.
