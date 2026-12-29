# ADR-0030: Verified Market History Store in PostgreSQL

## Status

Accepted for TradeMind AI Lab, spec 007 (part 2).

## Context

Spec 007 part 1 exports MT5 demo data as gzip CSV files with a JSON manifest (ADR-0029). Backtests (E6) and statistical validation (E7) need that history in one place, readable from .NET, and they must never run on a file that was altered, truncated, exported from a real account or that silently rewrites bars already stored. The risk engine also needs the real contract specification instead of hand-typed values.

## Decision

- A new module, `TradeMind.MarketHistory` (Domain, Application, Infrastructure, Cli), separate from `MarketConnectors`, which handles live provider snapshots.
- `Mt5DatasetReader` refuses a dataset unless all of these hold: schema version 1, bar dataset, M1 or M5, demo source, integer points with a positive point size, broker server time, a plain file name next to the manifest, matching SHA-256, expected columns, matching row count, consistent bars (`0 < low <= open, close <= high`, spread and volumes not negative), times aligned to the timeframe and strictly increasing. Gaps such as weekends are allowed; judging them is the data quality step (FR-03).
- Bars are stored as integer points and server-time epoch seconds in `market_history_bars`, keyed by instrument, timeframe and time. Each import is recorded in `market_history_datasets`, keyed by the file SHA-256, and every bar points to the dataset that first wrote it. Check constraints repeat the bar rules in the database.
- An import is one transaction under a per-series advisory lock: the bars are bulk-copied into a staging table and compared with the stored bars. The same file twice is `AlreadyImported`. Overlapping exports add only the new bars. If any stored bar differs from the file, the result is `Conflict` and nothing is written; resolving it is a deliberate operator decision, not an overwrite.
- `ContractSpecifications.ToRiskSpecification` maps the exported specification to `InstrumentRiskSpecification`: tick size and tick value as read from the account (tick value is in the account currency), volumes, the spread converted from points to ticks, and the round-trip commission per lot, which MT5 does not expose and must be given. A spread of 0 is refused, because MT5 reports 0 when the market is closed (seen on the first real export); the operator gives a spread, or the 95th percentile of the spreads in the exported bars is used.
- The `trademind-market-history` console (`check`, `spec`, `migrate`, `import`) reads the connection string only from `TRADEMIND_MARKET_HISTORY_CONNECTION`.

## Consequences

Backtests can read verified bars from PostgreSQL with `IMarketHistoryStore.GetBarsAsync`, and every stored bar can be traced to a file hash. Times are still broker server time; UTC conversion and gap or outlier rules belong to FR-03. Ticks are not loaded yet; they stay in files until a backtest needs them.

## Rejected alternatives

- Overwriting bars on conflict ("last export wins"): a broker revising history would change past backtest results silently.
- Reading CSV files directly in each backtest: every consumer would have to repeat the checks, and overlapping exports would be merged differently each time.
- Extending `MarketConnectors`: its model is live snapshots with provider metadata; mixing in bulk history would blur both.
