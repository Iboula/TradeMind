# 044 — Offline quantitative design review packet

## Story
As a Quant Lab reviewer, I need to record an explicit design assessment for every spec 043 ticket, without interpreting model text as instructions or granting permissions.

## Acceptance criteria
- Strict bounded JSON, duplicate keys refused. Validate exact spec 043 envelope and ticket schemas, known identities, candidate and critique consistency, evidence status, and fixed design requirements. This checks structure, not provenance or replay of the underlying debate; spec 043 archive verification still applies.
- Operator-supplied review contains exact SHA-256 of the input handoff bytes, a reviewer identity claim, one decision per ticket and a reason. Reject unknown, omitted and duplicate tickets. No model is called. Rejected or dissenting tickets cannot be marked design documented. A documented design requires nonempty descriptions of all seven fixed aspects; the software does not determine scientific validity.
- Output is research-only, with explicit false flags for reviewer identity, independence, source provenance, registration, execution, promotion and implementation authorization. Output is create-once in ignored data storage; no network, trading, market or protected data access. No results are fabricated.
- Default CLI describes the protocol only. Synthetic tests cover malformed input, altered digest, prohibited status transitions, missing fields and absence of authority.

## Review input
The independent reviewer supplies a JSON document with protocol `quant-lab-human-review-input-v1`, handoff_sha256 (exact file digest), reviewer (identity claim), and decisions. Each decision contains ticket, disposition (reject / revise / design_documented), reason, and design. Reject/revise require an empty design object. A documented design contains causal_formula, signal_timing, missing_data, parameter_budget, cost_and_risk, benchmark_and_falsification, future_only_validation.

After the real handoff is available and independently reviewed, run from repo root:
```
python research/baseline/design_review.py --handoff data/quant-lab/debate-002-design.json --review data/quant-lab/reviewer-input.json --output data/quant-lab/review-001.json
```
Never treat a completed packet as independent attestation, statistical confirmation, registration, or permission. Actual hypotheses, reviewer identity, implementation, prospective registration, verified cost evidence, end-only evaluation and later paper/demo gates are separate.
