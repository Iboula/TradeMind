# ADR-0026: Trading Costs Count as Risk; Small-Account Profile

## Status

Accepted for TradeMind AI Lab, spec 004.

## Context

Position sizing used only the stop distance: `(StopDistance / TickSize) * TickValue`. When a stop is hit, the trader also loses the spread and pays the commission. On a 100 USD account these costs are a large share of a 1 USD risk budget, so a trade sized at 1% could lose more than 1%. The 100 USD capital is a design constraint: the system must refuse an instrument that this capital cannot trade, and must never raise the risk to reach the broker's minimum volume.

## Decision

- `InstrumentTradingCosts` holds the spread in ticks (the widest expected value) and the round-trip commission per quantity unit, in the tick value currency. `InstrumentRiskSpecification.TradingCosts` is optional; `null` means unknown.
- Risk per quantity unit is `((StopDistance / TickSize) + SpreadTicks) * TickValue + CommissionPerQuantity`. Quantities are still floored to the step, so the actual risk including costs stays within the budget. `PositionSizeProposal.TradingCostPerQuantityUnit` reports the cost share and the formula names the costs.
- `RiskProfile.FromCapital(id, capital, perTrade = 1, daily = 3, drawdown = 10)` freezes the limits as amounts of the starting capital and sets `RequireTradingCosts`. The percent-of-equity limit still applies, so after a loss the per-trade budget only shrinks.
- When the profile requires costs and the instrument has none, sizing is rejected with `IncompleteInstrumentSpecification`.
- When the minimum quantity would exceed the budget, the existing `QuantityBelowMinimum` rejection states "Insufficient capital for this instrument" with the amount at risk and the budget. No new rejection code is added, so stored results and API contracts are unchanged.

## Consequences

Existing callers are unaffected: every new parameter is optional and unknown costs keep the previous formula unless the profile requires them. Costs must be supplied by the caller; reading them from MT5 comes with the Python data work. Swap and slippage are not modelled yet.

## Rejected alternatives

- Adding the spread to the stop distance in the proposal: it would change the stop sent to the broker, not just the sizing.
- A new rejection code for insufficient capital: clearer, but it changes the enum consumed by plans, the workspace and stored results for a case already covered by `QuantityBelowMinimum`.
