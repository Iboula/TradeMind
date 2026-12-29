# TradeMind AI Lab

TradeMind AI Lab is a research and validation platform for systematic trading on **XAUUSD** and **BTCUSD**. It collects market data, backtests strategies with real costs, validates them statistically, lets AI agents analyse and explain, and only then runs them in paper trading and on a demo account.

**Statistically proven profitability comes before autonomy.** Live trading is not a goal in itself; it is a decision taken at gate G4, on evidence.

## Non-negotiable rules

These rules are enforced in code and covered by tests. No configuration, agent or prompt can lift them.

- **The AI never sends orders.** Agents propose; a deterministic risk engine decides; only the broker module talks to the broker, and only with a stored, single-use risk approval.
- **Every order has a stop loss**, checked from the API down to the MT5 Expert Advisor ([ADR-0023](docs/adr/ADR-0023-mandatory-stop-loss.md)).
- **An order can never exceed what the risk engine approved**: quantity, stop, side and instrument are re-checked against the stored approval ([ADR-0024](docs/adr/ADR-0024-order-matches-risk-approval.md)).
- **No martingale.** One position per instrument, a pause after a losing streak, and after a loss the next trade cannot use a larger quantity ([ADR-0027](docs/adr/ADR-0027-trading-discipline-and-order-kill-switch.md)).
- **Risk is never raised to reach a broker's minimum volume.** If the capital cannot afford the minimum lot, including spread and commission, the trade is refused ([ADR-0026](docs/adr/ADR-0026-trading-costs-in-risk.md)).
- **The kill switch stops every new order**, demo and live; an emergency stop needs an audited reactivation.
- **Secrets never live in the code**: API keys and tokens come from environment variables or a secret store.

The full chain, with every rejection code, is described in [Order safety chain](docs/safety/README.md).

## Small capital as a design constraint

The reference account is 300 EUR on a VT Markets MT5 demo account in EUR (decided on 29 December 2026; it replaces the original 100 USD). `RiskProfile.FromCapital` turns it into fixed limits: 3 EUR per trade (1%), 9 EUR per day (3%) and 30 EUR of drawdown (10%), with trading costs required and the discipline rules on. The risk profile, the account and the tick value must share one currency, so the profile is in EUR. At the minimum volume of 0.01 lot, 3 EUR allows a stop of about 3.20 USD of price movement on XAUUSD and about 320 USD on BTCUSD, before spread and commission. Many XAUUSD setups will be refused at this size; that is the intended behaviour, not a bug.

## Where we are (December 2026)

| Gate | Scope | Status |
| --- | --- | --- |
| G1 | Repository stabilised, risk engine hardened, execution chain secured (epics E1 to E3) | Done (specs 001 to 006) |
| G2 | Market data from MT5 (Python), data quality, backtests with real costs, walk-forward and statistical validation (E4 to E7) | Spec 007 part 1 done (read-only MT5 export, [python/mt5-data](python/mt5-data/README.md)); part 2 done (verified load into PostgreSQL, [ADR-0030](docs/adr/ADR-0030-market-history-store.md)); spec 008 data quality done ([ADR-0031](docs/adr/ADR-0031-market-data-quality.md)); spec 009 backtest engine ([ADR-0032](docs/adr/ADR-0032-backtest-engine.md)) in review |
| G3 | Advisory AI agents (OpenAI and Claude through Microsoft Agent Framework), Blazor dashboard, real-time paper trading (E8 to E10) | Not started |
| G4 | Compare simulated and observed results on the demo account, then decide on live trading (E11) | Not started |

What exists today: a .NET 9 modular monolith with a deterministic risk engine, trading plans, paper trading, a provider-neutral broker layer, a demo-only MT5 bridge (MQL5 Expert Advisor 2.1), the live safety gate and kill switch, identity, observability and an AI orchestration layer. What is missing: a real market data source, the backtester, the Python quant engine, concrete agents and the Blazor UI. See [the roadmap](docs/product/ROADMAP.md).

Each feature is specified with Spec Kit in [`specs/`](specs/), decided in an [ADR](docs/adr/), developed and tested on its own, and merged through its own pull request.

## Stack

- .NET 9 modular monolith with Clean Architecture, DDD and CQRS boundaries; `TreatWarningsAsErrors`, central package versions.
- PostgreSQL with EF Core and pgvector; Testcontainers for integration tests.
- MetaTrader 5: today through the TradeMind Terminal Bridge and its MQL5 Expert Advisor (demo only); next through a Python service using the `MetaTrader5` package for data and orders, with the Expert Advisor kept as fallback.
- Provider-neutral AI contracts (OpenAI and Claude planned behind them), OpenTelemetry, Docker Compose, GitHub Actions.

## Getting Started
The architecture and engineering baseline is documented in [docs/architecture](docs/architecture/README.md).
Start with [the dependency rules](docs/architecture/DEPENDENCY_RULES.md),
[the engineering guide](docs/engineering/ARCHITECTURE.md), and
[the development guide](docs/engineering/DEVELOPMENT.md).

Durable analytical correlation is documented in [Persistence and Execution
Sessions](docs/persistence/README.md), including PostgreSQL migrations,
optimistic concurrency, audit, outbox, durable idempotency and replay manifests.

### Run the API

```powershell
dotnet run --project src/TradeMind.Api/TradeMind.Api.csproj
```

To run it alone on your machine, without JWT or tenant set-up, use [single-user mode](docs/identity/single-user.md): set `TRADEMIND_LOCAL_API_KEY` and start with `ASPNETCORE_ENVIRONMENT=SingleUser`.

The versioned analytical routes are documented in [docs/api](docs/api/README.md). OpenAPI is served at `/openapi/v1.json` outside Production when enabled and declares JWT bearer plus `X-TradeMind-Api-Key` schemes. Process liveness is available at `/health/live`; configured dependency readiness is available at `/health/ready`. Identity operations and their security boundaries are documented in [docs/identity](docs/identity/README.md). Test authentication is available only in the Test environment and is disabled by default.

Observability conventions, exporters, health probes and local dashboards are documented in [docs/observability](docs/observability/README.md). Prometheus metrics are exposed at `/metrics` when enabled; OTLP export remains optional and disabled by default.

Broker contracts, execution safety, idempotency and adapter boundaries are documented in [docs/brokers](docs/brokers/README.md). The MT5 path is demo-only: live execution stays blocked until gate G4.

## License
MIT
