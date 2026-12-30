# Sprint 1D.1 — Preregistered experiment journal

## Goal
Prepare a future-only, single-host evaluation protocol. TradeMind is still research-only; neither historical holdout nor forward evaluation is re-enabled.

## Acceptance
- A campaign has an explicit future UTC start and fixed exclusive end. Initialization uses create-new; missing or existing ledgers are not implicitly reset.
- Before the start, freeze a normalized candidate (instrument, strategy, variant, Git commit, capital, spread, commission, decision interval, seed, minimum trades and declared artifact digests).
- Required digests: build, research-manifest, research-payload, contract, robustness-report and execution-settings. Additional external artifacts can be declared by role.
- Candidate ID hashes the normalized document; same instrument/strategy/variant cannot register again even if settings change.
- Reserve globally across instruments only after the campaign's fixed end. Allocate alpha_n = 0.05/(n*(n+1)). A reservation is durably appended before returning, and consumes the trial even if no completion follows.
- Bind the evaluation-input descriptor digest at reservation; complete once with a result artifact digest. Never release a second result.
- Each event references the preceding hash; a damaged or partial record fails closed. All journal operations require one exclusive file handle across cooperating local processes.
- Provide CLI initialization, registration and metadata inspection; do not add a reserve or evaluation CLI yet.
- Synthetic tests cover config identity, cutoff, replay protection, global accounting, completion, corruption, crash persistence and competing writers.

## Limits / remaining work
This is not a tamper-proof registry or proof of data provenance. Digest declarations are schema-checked, not verified against actual artifacts yet; the future runner must hash and validate exact inputs and outputs. A trusted local clock and an exclusive lock on a local filesystem are assumed. An administrator may replace or truncate a valid suffix, create multiple campaigns or alter the clock. Use one designated independent window and externally anchored audit checkpoints/permissions (or a durable transactional service) before enabling evaluation. No interim statistics are calculated. Historical holdout is already potentially contaminated; new campaigns must be genuinely unseen. This protocol does not calibrate the null or demonstrate profitability. Continuous capital replay is a separate follow-up.
