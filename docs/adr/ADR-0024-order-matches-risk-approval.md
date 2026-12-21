# ADR-0024: Orders Must Match the Risk Approval

## Status

Accepted for TradeMind AI Lab, spec 002 (parts 1 and 2).

## Context

The December 2026 audit found that `BrokerExecutionValidator` only checked that the risk assessment was `Approved` or `Reduced`. It never compared the order with what the Risk Engine approved: an order could carry a larger quantity than `PositionSize.FinalQuantity`, a wider stop than the approved stop, the opposite side, or a risk assessment that belonged to another plan. An approval also stayed usable for as long as the plan, although the market may have moved. The rule "no agent can bypass the Risk Engine" was therefore not guaranteed by construction.

## Decision

When `RequireTradingPlanAndRiskApproval` is on (the default), the validator rejects, before any broker call:

- `PLAN_MISMATCH`: the order does not reference the supplied plan id, or its instrument or side differs from the approval. The message names the field.
- `RISK_APPROVAL_MISMATCH`: the order references another risk assessment, or the assessment does not belong to the plan (risk assessment id or decision id differ).
- `RISK_APPROVAL_EXPIRED`: the assessment completed `RiskApprovalTtlSeconds` ago or more (default 60, allowed 1 to 3600).
- `RISK_APPROVAL_INCOMPLETE`: the assessment carries no approved quantity or stop.
- `QUANTITY_EXCEEDS_RISK_APPROVAL`: the quantity is above `PositionSize.FinalQuantity`. A smaller quantity is accepted.
- `STOP_LOSS_MISMATCH`: the stop loss is further from the entry than the approved stop. A tighter stop is accepted, as it lowers the risk, and still has to meet ADR-0023 (minimum distance).

### Part 2: stored, single-use approvals

- When a plan is executable and its risk assessment approved, `IRiskApprovalRegistrar` stores a `RiskApproval` snapshot (ids, instrument, side, statuses, approved quantity, entry and stop, timestamps) with a SHA-256 content hash, in `broker_risk_approvals` (PostgreSQL) or in memory when persistence is off.
- The validator reloads the approval by tenant and `riskAssessmentId` and ignores the `TradingPlan` and `RiskAssessment` objects of the command. It rejects `PLAN_AND_RISK_REQUIRED` (ids missing), `RISK_APPROVAL_NOT_FOUND`, `RISK_APPROVAL_TAMPERED` (hash no longer matches), `RISK_APPROVAL_MISMATCH` (approval of another plan) and `RISK_APPROVAL_ALREADY_USED`, and fails closed with `RISK_APPROVAL_STORE_UNAVAILABLE` when no store is registered.
- `BrokerExecutionService` consumes the approval inside the idempotent operation, with a conditional update, so only one order can use it. A replay with the same idempotency key returns the original result. The approval stays consumed even if the broker call fails.
- The audit entry records the decision code, requested and approved quantity and stop loss, the risk assessment id and the approval hash.

## Consequences

An order can only carry the risk the Risk Engine approved, or less, once. Callers must register the approval, then set `tradingPlanId` and `riskAssessmentId` on the order. The content hash detects accidental or naive changes to a stored approval; it is not a signature, so write access to the broker schema stays restricted. The broker account is not compared, because the trading plan does not carry one yet.

## Rejected alternatives

- Reducing the quantity or moving the stop to match the approval: it silently changes the order the caller asked for.
- A tolerance on the quantity or the stop: any excess is extra risk the Risk Engine did not approve.
