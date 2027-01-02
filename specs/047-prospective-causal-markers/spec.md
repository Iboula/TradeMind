# 047 — Causal prospective direction markers (draft)

## Story
As a quantitative reviewer, I need an isolated cold-start adapter for the two frozen hypotheses without duplicating their exact .NET strategy logic.

## Acceptance criteria
- Pure .NET adapter over bounded, in-memory, aligned chronological M1 synthetic bars in the fixed 2027-01-11 to 2027-07-12 exclusive server-clock window. Validate both inputs before any strategy evaluation, reject malformed OHLC/spread/order/window/point and excessive volume. No file reader, CLI, market connector, broker, model, registration or scorer.
- Reuse the existing TimeOfDayMomentumStrategy(3,4,14,1,1) and RsiPullbackStrategy(200,5,14,1,1) and DecisionBarAggregator(900,60); always-flat, fresh strategy per input. Never supply current entry bar or future bars to the strategy. Keep updating state for every completed decision. Require exact adjacent next-open and skip late/gapped entries. Emit only research direction markers and counts with frozen identity/horizon/spread floor; refuse unexpected new execution constraints.
- Output explicitly denies coverage, independent causality verification, registration, fixed end, evaluation and execution. Marker output is not wired to spec 046 or the statistical scorer; eventual handoff must be independently reviewed, anchored and end-only.
- Synthetic xUnit tests compare continuous marker sequence to LookaheadCheck with the existing strategies, check truncated/perturbed suffix invariance, stale gap rejection and strict invalid inputs. .NET SDK unavailable locally; GitHub CI must run all tests before merge. No actual datasets or orders.

The fixed window remains a draft, not a registered experiment. Source, clocks, costs, exact causal parity across gaps, independent endorsement and complete end-only runner remain blockers. No G3/G4 activation.
