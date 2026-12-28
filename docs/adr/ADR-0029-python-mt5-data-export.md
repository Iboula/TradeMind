# ADR-0029: Read-Only Python Export of MT5 Market Data

## Status

Accepted for TradeMind AI Lab, spec 007 (part 1).

## Context

Gate G2 needs real XAUUSD and BTCUSD history with the observed spread and the real contract specification. On 21 December 2026 the operator chose a Python service using the official `MetaTrader5` package for MT5 access, keeping the MQL5 Expert Advisor as fallback. That package only runs on Windows next to a terminal, while CI and the rest of the platform run on Linux.

## Decision

- A standalone Python package, `python/mt5-data` (`trademind-mt5`), reads specifications, M1 and M5 bars and ticks. It contains no order call; a test fails if `order_send`, `order_check` or `positions_get` appear.
- Every command checks that the terminal is connected to a demo account and stops otherwise (exit code 2).
- The terminal is behind a small `Terminal` protocol; tests use a fake terminal, so the logic is tested in CI on Linux.
- Prices are stored as integer points (`price / point`) and times as the broker server time MT5 returns, labelled as such in the manifest. Conversion to UTC belongs to the data quality step.
- Output is gzip CSV plus a JSON manifest with range, row count, columns and SHA-256. The gzip header has no timestamp, so identical data gives identical files and hashes. Files go to `data/`, which git ignores.
- Credentials come only from environment variables or the logged-in terminal and are never written.

## Consequences

The operator can export real demo data today, and every file can be verified before a backtest uses it. Loading into PostgreSQL, quality checks and feeding the risk engine's instrument specification are later parts. Commission is not available from MT5 symbol data and must be recorded from the broker's conditions.

## Rejected alternatives

- Writing straight to PostgreSQL in part 1: couples the export to the database schema before the quality rules exist, and makes the first export harder to run on the operator's machine.
- Parquet: smaller, but adds a heavy dependency for part 1; CSV gzip is readable by every tool and by .NET without extra packages.
- Float prices: they introduce rounding drift that the backtests would inherit (NFR-02).
