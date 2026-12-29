# Order safety chain

This page follows a trade idea from proposal to the MT5 terminal and lists every guard it must pass. Each guard is deterministic, independent of the AI, and fails closed: when a guard cannot check its rule, the order is refused.

```
Trade proposal (AI, strategy or operator)
  -> Risk engine            sizes or refuses; never sends anything
  -> Trading plan           executable or not
  -> Stored risk approval   hashed, valid 60 s, single use
  -> Broker validator       kill switch, approval match, stop loss, broker rules
  -> MT5 Bridge Host and Terminal Bridge   demo only, stop loss required
  -> MQL5 Expert Advisor 2.1               stop and target set in the same request
```

## 1. Trade proposal

`TradeProposal` is the neutral input of the risk engine: source (`AiDecision`, `Strategy`, `Manual`), instrument, timeframe, direction, entry, stop, targets. The risk engine references no AI module, and a test checks it ([ADR-0025](../adr/ADR-0025-neutral-trade-proposal.md)). An AI decision is translated by `ToTradeProposal()` in the trading decisions module.

## 2. Risk engine

Code: `src/TradeMind.AI.RiskEngine.*` ([README](../../src/TradeMind.AI.RiskEngine.Application/README.md)).

- **Eligibility.** Only a directional proposal with an explicit entry and stop on the right side is sized. Rejection codes include `DecisionNotDirectional`, `InvalidStop`, `InstrumentMismatch`, `CurrencyMismatch`.
- **Budget.** The smallest remaining limit wins: percent of equity per trade, amount per trade, daily loss, weekly loss, drawdown, portfolio, account and platform limits. A breached limit gives a zero budget and a refusal.
- **Costs.** Risk per lot = `((StopDistance / TickSize) + SpreadTicks) * TickValue + CommissionPerQuantity` ([ADR-0026](../adr/ADR-0026-trading-costs-in-risk.md)). Quantities are floored to the lot step.
- **Insufficient capital.** If the minimum lot would exceed the budget, the trade is refused (`QuantityBelowMinimum`, message "Insufficient capital for this instrument"). The risk is never raised to reach the minimum lot.
- **Discipline** ([ADR-0027](../adr/ADR-0027-trading-discipline-and-order-kill-switch.md)). `PositionAlreadyOpen` (no averaging down, no pyramiding), `ConsecutiveLossLimitReached` (pause until the next trading day), and after a loss the quantity is capped at the quantity of the losing trade (the 1% budget still bounds the amount; revised 29 December 2026). `TradingHistoryRequired` when the profile enables these rules and the caller gives no history.
- **Small-account profile.** `RiskProfile.FromCapital(id, 300 EUR)` gives 3 EUR per trade, 9 EUR per day, 30 EUR drawdown, costs required, one position per instrument, a pause after 3 losses, and no quantity increase after a loss.

## 3. Stored risk approval

When a plan is executable, `IRiskApprovalRegistrar` stores a snapshot of the approval (plan, side, instrument, quantity, entry, stop) with a SHA-256 content hash in `broker_risk_approvals` ([ADR-0024](../adr/ADR-0024-order-matches-risk-approval.md)). The broker reloads it by id; plan or risk objects sent by a caller are ignored. An approval is valid for `TradeMind:Brokers:RiskApprovalTtlSeconds` (60 s by default) and is consumed by exactly one order.

## 4. Broker validator

Code: `src/TradeMind.Brokers.Application/Execution/BrokerExecutionValidator.cs`. Checks run in this order; the first failure refuses the order and the connector is not called.

| Step | Codes |
| --- | --- |
| Caller, tenant, session, connector, mode | `BROKERS_DISABLED`, `TENANT_MISMATCH`, `EXECUTION_SESSION_MISMATCH`, `ACTOR_MISMATCH`, `CONNECTOR_NOT_ALLOWED`, `CONNECTOR_MISMATCH`, `MODE_MISMATCH` |
| Quantity cap, stop loss present, mode supported | `MAXIMUM_QUANTITY`, `STOP_LOSS_REQUIRED`, `LIVE_UNSUPPORTED`, `DEMO_UNSUPPORTED` |
| Kill switch, every mode, scopes global (`all`), tenant, broker, account, instrument, session | `EMERGENCY_STOP_ACTIVE`, `KILL_SWITCH_ACTIVE`, `KILL_SWITCH_UNAVAILABLE` |
| Stored approval | `PLAN_AND_RISK_REQUIRED`, `RISK_APPROVAL_STORE_UNAVAILABLE`, `RISK_APPROVAL_NOT_FOUND`, `RISK_APPROVAL_TAMPERED`, `RISK_APPROVAL_MISMATCH`, `RISK_APPROVAL_ALREADY_USED`, `PLAN_NOT_ELIGIBLE`, `PLAN_EXPIRED`, `RISK_NOT_APPROVED`, `INSTRUMENT_MISMATCH` |
| Order matches the approval | `RISK_APPROVAL_EXPIRED`, `PLAN_MISMATCH`, `RISK_APPROVAL_INCOMPLETE`, `QUANTITY_EXCEEDS_RISK_APPROVAL`, `STOP_LOSS_MISMATCH` |
| Broker account and instrument | `ACCOUNT_UNAVAILABLE`, `ACCOUNT_DISABLED`, `INSTRUMENT_UNAVAILABLE`, `MARKET_CLOSED`, `ORDER_TYPE_UNSUPPORTED`, `INVALID_QUANTITY` |
| Stop loss against the market | `REFERENCE_PRICE_UNAVAILABLE`, `STOP_LOSS_WRONG_SIDE`, `STOP_LOSS_TOO_CLOSE` |
| Connector capabilities | `UNSUPPORTED_CAPABILITY`, `STOP_LOSS_UNSUPPORTED`, `TAKE_PROFIT_UNSUPPORTED` |
| Live only: independent live safety gate | see [live gate](../brokers/live-safety/live-gate.md) |

The approval is consumed inside the idempotent execution, so a retry with the same idempotency key does not use a second approval.

## 5. MT5 bridge and Expert Advisor

The Bridge Host and the Terminal Bridge accept demo writes only and require a positive `stop_loss` ([MT5 bridge](../brokers/mt5-bridge/README.md)). The Terminal Bridge refuses an order with `STOP_LOSS_UNSUPPORTED` while an Expert Advisor older than 2.1 is connected. The Expert Advisor sets the stop and target in the same `MqlTradeRequest` and checks `SYMBOL_TRADE_STOPS_LEVEL` (`INVALID_STOPS`). The .NET MT5 connector sends at most one take profit (`MULTIPLE_TAKE_PROFITS_UNSUPPORTED`).

## What this chain does not do yet

- Build the trading history (open positions, losing streak, last trade risk) from the trade ledger; callers supply it.
- Trip the emergency stop automatically when the drawdown limit is reached.
- Read spread and commission from MT5; callers supply them.

These are tracked in [spec 005](../../specs/005-discipline-and-kill-switch/tasks.md) and the G2 data work.
