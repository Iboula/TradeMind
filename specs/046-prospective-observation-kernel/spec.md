# 046 — Fixed prospective observation accounting (draft only)

## Story
As a Quant Lab reviewer, I want a pure, deterministic accounting kernel for the proposed future-only experiment, keeping causal direction generation, data attestation and statistical evaluation separate.

## Acceptance criteria
- Both and only frozen spec 035 hypothesis identities, fixed server-day boundaries, bounded ordered unique aligned M1 integer-price and positive-spread records, ordered unique M15-aligned direction markers (long/short). No data I/O, no broker or provider calls. A marker is input data, not an instruction or order.
- A candidate entry is the close of the preceding complete M15 bucket, at the exact next M1 open. Refuse invalid marker identity and classify incomplete decision, missing entry, horizon tail, missing intermediate minutes, server-day crossing and greedy overlap. Use fixed 60/240-minute exact future open; touching horizons are allowed. Same accounting as the relevant portions of SignalDirectionAudit (spec 033), except inputs are explicit precomputed markers and the draft fixed window.
- Signed points use the entry/exit bid-open difference and direction. Cost is the entry spread for long, exit spread for short, floored at the frozen per-hypothesis spread, with the frozen zero commission proxy. Return integer Day sufficient statistics (1x cost) for spec 036, never profitability, sizing or orders. The statistical kernel applies the 2x proxy later. Exclusion counts plus disjoint count are exhaustive.
- Validate both inputs before computing. Do not connect to the actual archive, strategy engine, statistical scorer, registered or protected windows. No CLI or operational runner. Output explicitly denies coverage, strategy causality, cost evidence, registration, fixed end, evaluation and execution.
- Tests use synthetic rows and supplied directions only. Source of directions is not authenticated; independent parity review and a causal cold-start adapter to existing frozen .NET strategy implementations are still mandatory. No model calls or actual market scores.

## Remaining blockers
Spec 035 draft requires independent registration before the start, calendar/clock/cost evidence, causal strategy adapter, complete archive verification, verified end-only runner and independent review. This module cannot establish live profitability. No transition to G3/G4.
