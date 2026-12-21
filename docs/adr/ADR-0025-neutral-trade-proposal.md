# ADR-0025: The Risk Engine Sizes a Neutral Trade Proposal

## Status

Accepted for TradeMind AI Lab, spec 003 (part 1).

## Context

The December 2026 audit found that the Risk Engine read `TradingDecisionResult`, the output of the AI decision pipeline, directly: its eligibility rules and sizing used the decision type, status, entry, stop and targets, and its domain project referenced four AI projects. A deterministic strategy, a backtest or an operator could not be sized without forging an AI decision, and the principle "the AI proposes, the deterministic engine decides" was not visible in the code.

## Decision

- `TradeProposal` (in `TradeMind.AI.RiskEngine.Domain`) is the neutral input of the engine: proposal id, source (`AiDecision`, `Strategy`, `Manual`), context id, instrument, timeframe, direction, status, entry, stop, targets. It references no AI type; a test enforces it.
- `RiskAssessmentRequest` gains a constructor that takes a `TradeProposal`. The existing constructors that take a `TradingDecisionResult` remain and translate it with `TradeProposalAdapters.FromDecision`, the only place that reads AI decision fields for sizing.
- Every eligibility and sizing rule reads only `request.Proposal`. Rejection codes are unchanged. The AI decision, when present, is used only for its schema version and id checks and to copy its risk annotations and traces to the result.
- For a proposal that is not an AI decision, the assessment reports the proposal id as `DecisionId` and the context id as `MarketContextId`, with no risks or traces.

## Consequences

Existing callers and results are unchanged. Strategies and the future backtester can call the Risk Engine without the AI modules. Part 2 will move the risk types out of the `TradeMind.AI.*` projects and replace the AI-typed fields of `RiskAssessmentResult` (`DecisionId`, `MarketContextId`, `Risks`, `Traces`) with neutral ones, so that the risk projects no longer reference any AI project.

## Rejected alternatives

- Moving every risk type to a new project in one change: it touches the trading plan, paper trading, workspace and broker modules at once, against the rule of developing and validating each change independently.
- Letting strategies build a fake `TradingDecisionResult`: it hides the source of the trade and keeps the coupling.
