# ADR-0031: Market Data Quality Report and Broker Server Clock

## Status

Accepted for TradeMind AI Lab, spec 008 (part 1).

## Context

MT5 stores bars in broker server time and leaves gaps for daily breaks, weekends, holidays and outages. Backtests (E6) need real UTC times and must not silently trade through missing or bad data. The first real export (VT Markets demo, September to December 2026) showed a fixed daily break at server midnight for gold all year, US 08:30 releases at 15:30 server time in both September and December, and gaps of up to 22 hours on BTCUSD.

## Decision

- Server time is converted with a named clock. `new-york+7` is New York time plus 7 hours (UTC+2 in winter, UTC+3 during US summer time). In the repeated hour of the autumn change the later offset is used; inside the skipped hour, the earlier one.
- Sessions are described in New York time, which stays fixed for CME-style hours through daylight saving changes: `cme-metals` for gold and silver, `around-the-clock` for crypto.
- `DataQualityAnalyzer` reports, and never changes data: gaps classified as short, daily break, weekend, closure or unexpected; the share of break-like gaps that fall on the expected break (clock agreement); price anomalies using a robust sigma (1.4826 × median absolute one-bar return): reverting spikes above 30 sigma, held moves above 30 sigma (informational), runs of 15 or more frozen bars, spreads above 3 times the median.
- Verdict: `fail` when the clock agreement is below 90% (with at least 5 candidates), `review` for unexpected gaps, spikes, frozen prices or spread spikes, `pass` otherwise. Closures and held moves are informational.
- MT5 bar spread is the minimum during the bar; the report always says so, and costs for backtests come from ticks (gold 33 points, BTCUSD 1,712 points on the demo, 21 to 22 December 2026).

## Consequences

The operator sees in one report whether a dataset can feed a backtest and why. Thresholds are constants calibrated on the first real export and can be revisited with more data. Storing reports and blocking backtests on the verdict is part 2.

## Rejected alternatives

- A fixed UTC+2 or UTC+3 offset: wrong for half of the year.
- Inferring the offset from each file: fragile on short files and on crypto, which has no daily break; a named rule checked against the data is simpler and auditable.
- Removing or patching bad bars automatically: hides problems and changes backtest results without a decision.
