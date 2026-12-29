# ADR-0027: Every Order Reads the Kill Switch; the Risk Engine Enforces Trading Discipline

## Status

Accepted for TradeMind AI Lab, spec 005 (part 1).

## Context

The kill switch store, the emergency stop and the audited reactivation existed (ADR-0022), but no order path read them: demo orders never checked the switch, and the live path passed `killSwitchDisabled: true` as a constant. An operator emergency stop therefore stopped nothing. Separately, nothing prevented martingale-like behaviour: adding to an open position, raising the risk after a loss, or trading on through a losing streak.

## Decision

- `BrokerExecutionValidator` reads the kill switch for every new order in every mode (simulation, demo, live), over the scopes returned by `KillSwitchKey.ForOrder`: global (`all`), tenant, broker, account, instrument, execution session. An emergency stop wins over an ordinary switch. A missing or failing store rejects the order (`KILL_SWITCH_UNAVAILABLE`). Instrument keys are upper-cased.
- `RiskProfile` gains `MaximumPositionsPerInstrument`, `MaximumConsecutiveLosses` and `ForbidRiskIncreaseAfterLoss`. When any is set, `RiskAssessmentRequest.TradingHistory` is required.
- The eligibility policy rejects with `PositionAlreadyOpen` or `ConsecutiveLossLimitReached`. After a losing trade, the budget calculator adds a hard constraint equal to the risk of that trade, so the next trade can only risk the same or less.
- `RiskProfile.FromCapital` turns all three rules on (1 position per instrument, 3 losses, no increase after a loss).
- New rejection codes are appended to `RiskRejectionCode`; results store codes as strings, so existing data is unaffected.

## Consequences

An operator emergency stop now blocks demo and live orders until an audited reactivation. Closing positions is not affected: the validator only gates new orders. Callers using a disciplined profile must supply the trading history; building it from the trade ledger, and tripping the emergency stop automatically at the drawdown limit, are part 2.

## Rejected alternatives

- Checking the kill switch only in the live safety gate: demo is where the system runs until gate G4, and a stop that ignores demo trains the wrong habit.
- Rejecting every trade after a loss until a manual reset: too strict for a strategy with a normal loss rate; the per-trade cap plus the streak pause cover martingale without stopping all trading.

## Revision (29 December 2026)

The first backtests (spec 009) showed that capping the next trade's risk amount at the last losing trade's risk blocked about half of the BTCUSD signals until the next win, because the risk at the minimum lot moves with volatility. The operator chose to cap the quantity instead: after a loss the next trade may not use more lots than the losing trade (`anti-martingale.last-losing-trade-quantity`), while the per-trade budget (1%) still bounds the amount at risk. `TradingHistoryContext` now carries `LastClosedTradeQuantity` instead of `LastClosedTradeRisk`.
