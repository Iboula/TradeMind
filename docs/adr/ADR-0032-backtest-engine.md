# ADR-0032: Bar Backtest Engine Sized by the Live Risk Engine

## Status

Accepted for TradeMind AI Lab, spec 009 (part 1).

## Context

Gate G2 requires a statistically significant edge after real costs before any automation. A backtest that sizes trades differently from live trading, ignores spread or swap, or lets a strategy see future bars would produce a false edge. The data available is MT5 M1 bid bars with the minimum spread per bar, plus tick-measured spreads.

## Decision

- Strategies implement `IBarStrategy` and decide at the close of a decision bar built from M1 bars; they only receive completed bars. Orders fill at the open of the next M1 bar.
- Execution models bid and ask: longs buy at bid + spread and close on the bid; shorts sell on the bid and close on bid + spread. The spread is the larger of the bar spread and a configured spread measured from ticks.
- Stop and target distances are given from the chart (bid) price, so the loss at the stop is the stop distance plus the spread, which is what the risk engine's sizing formula assumes.
- Exits are checked on each M1 bar; if a bar touches both levels the stop is assumed first; a gap through the stop fills at the open. Swap is charged per night at the server day change, tripled on Wednesday; commission per lot round trip.
- Every signal goes through the production `IRiskEngine` with the simulated account (equity, daily and weekly loss, drawdown from peak) and discipline history (consecutive losses today, last losing trade). Rejections are kept with their codes.
- No entry on the first bar after a data gap, and no data is filled in.
- `LookaheadCheck` replays the strategy with every bar after a cut shifted by 5%; any change in decisions made before the cut rejects the backtest. Strategy factories receive the replayed series, so precomputed features are covered by the check.
- Two reference strategies: a Donchian breakout and a seeded random entry used as a null benchmark.

## Consequences

Backtest results are directly comparable with what the live chain would allow. The first run shows that, with 300 EUR and 1% risk, gold signals with ATR-based stops are all refused at the minimum lot. It also showed that capping the risk amount after a loss blocked half of the BTCUSD signals; the operator then chose to cap the quantity instead (ADR-0027 revision), after which the reference breakout made 80 BTCUSD trades with a profit factor of 0.87. Statistical validation (E7) builds on this engine.

## Rejected alternatives

- Simulating on the decision timeframe only: hides intrabar stop hits; M1 execution is cheap enough.
- Optimistic same-bar ordering (target first): inflates results.
- A separate simplified sizing formula for backtests: would drift from the live rules.
