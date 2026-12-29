# TradeMind MT5 data service

Read-only export of MetaTrader 5 market data for TradeMind AI Lab (spec 007, [ADR-0029](../../docs/adr/ADR-0029-python-mt5-data-export.md)). The service reads:

- the real contract specification of a symbol (tick size, tick value, contract size, minimum lot, lot step, maximum lot, stops level, filling modes, currencies, swaps);
- M1 and M5 bars, with the spread the broker recorded on each bar;
- every tick (bid, ask, last, volume, flags), with its spread.

It **never** sends, changes or closes an order; a test fails if order functions appear in the package. It stops with exit code 2 when the terminal is connected to anything other than a **demo** account.

## Requirements

- Windows with the MT5 terminal installed and logged in to the demo account (the `MetaTrader5` Python package only exists for Windows).
- Python 3.11 or later.

```powershell
cd python/mt5-data
python -m venv .venv
.venv\Scripts\Activate.ps1
pip install -e .
```

## Credentials

The terminal session is used as is. To log in from the script instead, set environment variables in your session; they are never written to disk by the service:

| Variable | Meaning |
| --- | --- |
| `MT5_LOGIN` | Demo account number (optional) |
| `MT5_PASSWORD` | Demo account password (optional) |
| `MT5_SERVER` | Broker server name (optional) |
| `MT5_TERMINAL_PATH` | Path to `terminal64.exe` when several terminals are installed (optional) |

## Usage

```powershell
trademind-mt5 specs --symbol XAUUSD-VIP --instrument XAUUSD
trademind-mt5 bars  --symbol XAUUSD-VIP --instrument XAUUSD --timeframe M1 --from 2025-01-01 --to 2026-01-01
trademind-mt5 bars  --symbol BTCUSD --timeframe M5 --from 2025-01-01 --to 2026-01-01
trademind-mt5 ticks --symbol XAUUSD-VIP --instrument XAUUSD --from 2026-12-01 --to 2026-12-02
trademind-mt5 verify data/mt5/XAUUSD_M1_20250101_20260101.manifest.json
```

`--to` is exclusive. Files go to `data/mt5/` by default (ignored by git).

`bars` stops with exit code 4 when the terminal returns history that starts or ends more than 4 days away from the requested range (longer than a weekend plus a holiday). This is usually the MT5 limit **Tools > Options > Charts > Max bars in chart**: set it to Unlimited, restart the terminal and export again. `--allow-partial` writes the shorter file anyway, with a warning.

## Output

Each dataset is a gzip CSV plus a manifest:

- prices are **integer points** (`price / point`), so no float rounding reaches the backtests; the manifest gives `point`;
- times are **broker server time** as MT5 returns it (epoch seconds for bars, milliseconds for ticks). The offset to real UTC is resolved by the data quality step;
- the manifest records the requested range, first and last time, row count, columns and the SHA-256 of the data file. `verify` checks that the file still matches;
- identical data produces byte-identical files.

`<INSTRUMENT>_spec.json` holds the contract specification. MT5 does not expose the commission: take it from the broker's account conditions and record it with the specification.

## Loading into PostgreSQL

The .NET tool `trademind-market-history` (module `TradeMind.MarketHistory`, ADR-0030) checks the files again and loads the bars into PostgreSQL:

```powershell
$env:TRADEMIND_MARKET_HISTORY_CONNECTION = "Host=localhost;Database=trademind;Username=trademind;Password=..."
dotnet run --project src/TradeMind.MarketHistory.Cli -- check   data/mt5/XAUUSD_M1_20250101_20260101.manifest.json
dotnet run --project src/TradeMind.MarketHistory.Cli -- migrate
dotnet run --project src/TradeMind.MarketHistory.Cli -- import  data/mt5/XAUUSD_M1_20250101_20260101.manifest.json
dotnet run --project src/TradeMind.MarketHistory.Cli -- spec    data/mt5/XAUUSD_spec.json 7.00
```

`check` needs no database. `import` refuses an altered or non-demo file (exit code 2), skips a file already imported, adds only new bars when exports overlap, and refuses the whole file if a stored bar differs (exit code 3). `spec` shows the risk engine specification built from the contract and the round-trip commission per lot you give. MT5 reports a spread of 0 when the market is closed, and a zero spread is refused: give the spread in points, or a bar manifest of the same instrument to use the 95th percentile of the observed spreads (`spec data/mt5/XAUUSD_spec.json 7.00 data/mt5/XAUUSD_M1_....manifest.json`). The tick value and the commission are in the **account currency**; the risk profile must use the same currency or the risk engine refuses the trade. The connection string is read only from the environment variable.

## Data quality

```powershell
dotnet run --project src/TradeMind.MarketHistory.Cli -- quality data/mt5/XAUUSD_M1_20260901_20261229.manifest.json
```

The report converts server time to UTC (`new-york+7`: New York time plus 7 hours), classifies every gap (daily break, weekend, closure, unexpected), lists price anomalies and spread statistics, and gives a verdict: `pass` (exit 0), `review` (exit 4) or `fail` (exit 5). It is written next to the manifest as `<name>.quality.json` and never changes the data. See ADR-0031.

## Backtest

```powershell
dotnet run --project src/TradeMind.Backtesting.Cli -- --bars data/mt5/XAUUSD_M1_20260901_20261229.manifest.json --spec data/mt5/XAUUSD_spec.json --strategy donchian --spread 33 --out xau-donchian.json
```

Defaults: 300 in the account currency, 1% risk per trade through the risk engine, decisions on 15-minute bars. The run is refused (exit 6) if the strategy changes past decisions when future bars change. See ADR-0032.

## Tests

```powershell
pip install -e ".[dev]"
python -m pytest
```

The tests use a fake terminal, so they run on Linux and in CI without MT5.
