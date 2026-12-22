# Risk Engine

The Risk Engine evaluates an eligible `TradeProposal` without placing an order. Since spec 003 (ADR-0025) the proposal is its only input: an AI `TradingDecisionResult` is translated by `ToTradeProposal()` / `ToRiskAssessmentRequest()` in the trading decisions module, and a deterministic strategy, a backtest or an operator builds a `TradeProposal` directly and is sized by exactly the same rules. It is deliberately independent from brokers, MT5, HTTP, persistence and concrete AI providers.

The pipeline is deterministic:

`TradeProposal -> eligibility -> effective budget -> stop distance -> R multiples -> position sizing -> exposure reduction -> RiskAssessmentResult`

Risk budgets are expressed in an explicit account currency. The smallest positive remaining constraint wins. Position sizing uses decimal arithmetic and the conservative formula `(StopDistance / TickSize) * TickValue`; when the instrument declares `TradingCosts`, the risk per unit becomes `((StopDistance / TickSize) + SpreadTicks) * TickValue + CommissionPerQuantity` (ADR-0026). Quantities are rounded down to the configured quantity step. `RiskProfile.FromCapital` builds the small-account profile (1% per trade, 3% per day, 10% drawdown, costs required); when the minimum quantity would exceed the budget the trade is refused as insufficient capital, never sized up. Discipline rules (ADR-0027) are optional on the profile and on in `FromCapital`: one open position per instrument (`PositionAlreadyOpen`), a pause after a losing streak (`ConsecutiveLossLimitReached`), and after a loss the next trade cannot risk more than the losing one (`anti-martingale.last-losing-trade-risk`). They read `RiskAssessmentRequest.TradingHistory`, which is then required. Tick size, tick value, currencies and exposure metadata are supplied by the caller and are never inferred from an instrument symbol.

Directional decisions require an explicit, directionally coherent entry and stop. Non-directional decisions are rejected without sizing. Drawdown, portfolio and platform constraints are preserved in structured evaluations. Optional portfolio exposure reduction is applied only when the required portfolio and instrument metadata are present; a hard or exhausted constraint rejects the assessment.

The engine returns immutable, versioned results with structured verdicts, constraints, warnings and errors. It references the sized proposal and its context by id (`ProposalId`, `ContextId`); agent traces and decision risks stay on the AI decision. Neither risk project references a `TradeMind.AI.*` module; a test enforces it. A timeout produces a `TimedOut` result, while caller cancellation is propagated. No result represents execution, probability or expected gain.

Register it with `AddTradeMindRiskEngine`; override policies through the normal dependency injection registrations when a host needs a different policy.
