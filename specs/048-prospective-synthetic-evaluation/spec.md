# 048 — Synthetic prospective integration only

## Story
As the Quant Lab owner I want proof that the draft causal-marker contract, observation accounting and statistical kernel compose without using genuine future data.

## Acceptance criteria
- Strict bounded snake_case JSON projection of spec 047 direction marker records (System.Text.Json SnakeCaseLower naming policy intended). Validate exact envelope and safety flags, two fixed market identities/order, horizon/floor, integer counts, ordered unique aligned fixed-window markers, accounting identities and no unknown fields or duplicate keys. This is schema compatibility only, not authentication; actual .NET serialization remains independently testable.
- Generate artificial M1 rows and artificial direction markers entirely in memory, covering 26 weeks with 260 disjoint observations per instrument. No data source parameter, CLI, file access, market/terminal calls, provider calls, credentials or protected dataset.
- Compose spec 046 observation accounting and spec 036 statistical kernel on that fixed artificial fixture. Check counts and exhaustion of exclusion classifications. Output synthetic-only statuses and counts, no market/profitability claims. Both hypothetical favorable synthetic results must remain research-only and evaluation/execution unauthorized.
- Regression tests for exact identities, malformed/duplicate JSON, boolean types, altered authorization flags, invalid marker ordering and deterministic repeated synthetic execution. Keep integration tests offline.
- Test cannot establish causal correctness, real costs, capture provenance, independent registration, end-window verification or profitability. The real evaluator is not activated. Independent external anchor, reviewed protocol, data provenance and end-only orchestrator remain required.

## Dependencies
Spec 046 (PR 82), spec 047 (PR 83) and full archive replay spec 045 (PR 81). This is a stacked change on the prospective observation branch to allow CI to exercise its actual dependency. Retarget to validated main after earlier PRs are merged, verify exact changed files and re-run CI. Do not merge into the feature branch or bypass the promotion gate.
