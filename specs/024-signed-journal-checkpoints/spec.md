# Sprint 1D.2b — Independently signed journal checkpoints

## Acceptance
- Export an exact, replay-validated checkpoint under the journal's exclusive handle. Include campaign, header-derived journal identity, chain head, raw SHA-256, length and counts.
- A separate custodian signs the exact checkpoint bytes using ECDSA P-256/SHA-256 (DER signature). Verification requires independently pinned public-key SPKI SHA-256, canonical journal identity and latest checkpoint-file SHA-256. Private keys are refused by the verifier.
- Both reservation and completion require a verified anchor; compare the entire checkpoint under the same exclusive handle before appending. There is no unanchored overload. A stale anchor cannot authorize a second append against the changed journal.
- Existing fixed campaign, global alpha, durable reservation and one-completion constraints remain. Preserve already-consumed trials, including crashes.
- Only export and verification CLI commands are added. No market inputs or results evaluated. Holdout/forward remain locked.
- Tests cover wrong signature/pins, valid-prefix rollback versus current anchor, stale and concurrent reuse, non-overwrite, and previous registration/alpha invariants.

## Trust and limits
This is a protocol building block, not a deployed external custodian or authorization service. An attacker who controls both local storage and the supplied trust pins can forge or replay a consistent journal; a valid old checkpoint is not distinguishable from current without independent monotonic custody. The custodian must pin exactly one journal for the campaign before data becomes accessible, keep the most recent checkpoint outside research control, reject forks and never sign a rollback. The custodian must witness the frozen registration list before campaign start using trusted time. The application verifies exact signed state but cannot prove these operational facts locally. No keys are provisioned or saved by this change. The local API does not authorize direct file or market access. An actual independently controlled runner and artifact authorization remain required before any protected evaluation. D.3 continuous-capital replay can proceed on research data only.
