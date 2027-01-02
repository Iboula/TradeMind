# 039 — Quant Lab: bounded local exploratory orchestration

## Story
As the owner of TradeMind, I want one local command to drive the existing historical experiment chain and retain every stage outcome, instead of running individual scripts manually. I do not want the orchestrator to grant itself permission to trade or use protected observations.

## Acceptance criteria
- Describe-only by default, explicit local historical execution opt-in. Accept a fixed 100 EUR v3 plan with the existing exact 2025-01-01 to 2026-09-01 window, under ignored data storage. Verify manifests/contracts/payloads and plan/CLI hashes. No arbitrary command, model provider, MT5 or protected evaluation integration.
- Execute fixed baseline (16 cases), or reuse original verified complete baseline; then fixed capital diagnostic (64 cases), and fixed signal audit (16 cases). Compare weekly stress ONLY if the original v1 audit and its original baseline are verified and reproduced by v2. Otherwise explicitly skip stress, not infer an edge. Fail closed on incomplete stages or changed inputs.
- Fixed 96-call limit across the chain; configured deadline 0–24 hours, default 12. The subprocess wrapper permits only the three known .NET research verbs, caps individual subprocess timeouts to remaining budget, and refuses unexpected commands. Check time between stages; in-process statistical/I/O work has no hard preemption. No retries, no automatic promotion, no mutation of the plan.
- New output directory only. Append create-once numbered stage events with previous event digest, persist start and result manifests. Missing result means interrupted/incomplete run; local digests are consistency checks, not a trusted timestamp, immutable external journal or complete runtime attestation.
- Existing protected runner/ExperimentJournal untouched. Previously inspected historical data are exploration only, regardless of result. LLM-based strategy proposals and live scheduler are outside this PR; no independent evidence or claim of profitability.
- Synthetic test suite verifies orchestration, failure, input drift, original baseline/stress identity, deadline, path confinement and denied command. The actual experiment scripts retain their own regression tests. No MT5 or actual backtests in CI.

## Example (operator, not activated automatically)
After building the existing .NET CLI and pulling the merged code, describe the pipeline:
```
python research/baseline/quant_lab.py
```
When local data and prior artifacts are available, run an exploratory attempt in a fresh directory:
```
python research/baseline/quant_lab.py --execute-exploratory --plan data/vtmarkets/research-001/plan.exploratory-v3.json --baseline data/baseline/run-001 --output data/quant-lab/attempt-001 --hours 12
```
Optionally supply --prior-v1 with the original v1 directory, if compatible. It must not be a v2 or stress file. No backtests if the preflight fails. The program does not fetch new data. The owner need not repeat individual stages.

## Remaining
Independent prospective collection/clock/cost evidence, raw archive replay, exact prospective extraction and anchor/end-only gate; local Windows setup with process isolation and credentials least privilege; finite exploration budget across runs, new hypothesis proposal and independent audit agents; no auto-trading. Do not optimize on already inspected data and present that as confirmation.
