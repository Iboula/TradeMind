# ADR-0025: The Risk Engine Sizes a Neutral Trade Proposal

## Status

Accepted for TradeMind AI Lab, spec 003 (parts 1 and 2).

## Context

The December 2026 audit found that the Risk Engine read `TradingDecisionResult`, the output of the AI decision pipeline, directly: its eligibility rules and sizing used the decision type, status, entry, stop and targets, and its domain project referenced four AI projects. A deterministic strategy, a backtest or an operator could not be sized without forging an AI decision, and the principle "the AI proposes, the deterministic engine decides" was not visible in the code.

## Decision

- `TradeProposal` (in `TradeMind.AI.RiskEngine.Domain`) is the neutral input of the engine: proposal id, source (`AiDecision`, `Strategy`, `Manual`), context id, instrument, timeframe, direction, status, entry, stop, targets. It references no AI type; a test enforces it.
- `RiskAssessmentRequest` takes a `TradeProposal` (part 1). In part 2 its decision constructors are removed: the trading decisions module translates a decision with `ToTradeProposal()` and `ToRiskAssessmentRequest()`, so the dependency points from the AI module to the Risk Engine.
- Every eligibility and sizing rule reads only `request.Proposal`. Rejection codes are unchanged. The AI decision, when present, is used only for its schema version and id checks and to copy its risk annotations and traces to the result.
- For a proposal that is not an AI decision, the assessment reports the proposal id as `DecisionId` and the context id as `MarketContextId`, with no risks or traces.

- Part 2: `RiskAssessmentResult` reports `ProposalId` and `ContextId` (`Guid`) instead of `TradingDecisionId` and `MarketContextId`, and no longer echoes the decision's `Risks` and `Traces`; consumers that need them read the decision. `TradeMind.AI.RiskEngine.Domain` and `.Application` reference no `TradeMind.AI.*` project; a test checks the assembly references. An unsupported decision schema is still rejected with `UnsupportedDecisionVersion`, through `TradeProposal.SourceSchemaSupported`.

## Consequences

Strategies and the future backtester call the Risk Engine without any AI module. Trading plans and the workspace now take agent traces and critical risks from the decision only, where the Risk Engine used to duplicate them. The projects keep their `TradeMind.AI.RiskEngine.*` names: renaming them would touch every reference for no behavioural gain, and can be done later.

## Rejected alternatives

- Moving every risk type to a new project in one change: it touches the trading plan, paper trading, workspace and broker modules at once, against the rule of developing and validating each change independently.
- Letting strategies build a fake `TradingDecisionResult`: it hides the source of the trade and keeps the coupling.
