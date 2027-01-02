# 045 — Full prospective archive family replay (draft only)

## Story
As a quantitative reviewer, I need to verify the complete fixed 52-archive family mechanically, without computing any signal outcomes or enabling the prospective evaluation.

## Acceptance criteria
- Accept two exact frozen market identities and ordered full calendars from spec 037. Check both broker clock mappings agree for overlapping wall minutes. Require all 26 unique archive directories per market; refuse missing, extra, duplicate or symlink archive directories.
- Use spec 040 raw replay for every archive. Bind each to its expected market, week and calendar digest. Expose an exact canonical static contract fingerprint from validated weekly metadata; require it to stay invariant across all weeks per market. A fingerprint is not independent broker attestation.
- Return the complete ordered coverage ledger only after all 52 replays pass, with row counts and local index hashes. Fail closed without partial report on any exception or discrepancy. No prices, outcomes, strategy scoring, broker calls, CLI, collection or authorization.
- Synthetic test builds 52 distinct archives using injected fake terminals and runs real replay for each. Additional tests exercise missing/duplicate paths, clock disagreement, contract drift, canonical decimal equivalence and refusal of forged authorization. No market payloads or credentials are used.
- Registration, calendar and cost evidence, provenance, fixed end, evaluation and execution explicitly remain unverified/unauthorized. Caller supplies local trusted files; the tool cannot attest their origin or timestamps. This is not a prospective extractor or runner.

Independent anchor before future start, verified evidence, exact causal extractor and fixed-end evaluator remain blockers. No G3/G4 activation.
