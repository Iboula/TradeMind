# 049 — Prospective registration digest packet (draft)

## Story
As a prospective evaluator reviewer I need a deterministic digest inventory for the draft protocol and the required independent evidence categories, without fabricating evidence or granting registration.

## Acceptance criteria
- Pure in-memory byte inventory with exact initial source-path allowlist (spec 035–048 components) and explicit required evidence categories for the original stress report, each calendar, clock/quote basis, fees/slippage/currency, broker contract, independent protocol/causality review, verified runtime/build manifest, capture provenance review and end-only evaluator review. Every supplied component must be nonempty and bounded. Refuse missing or extra names, non-bytes and oversized contents.
- Record exact SHA-256 per component and canonical manifest digest. Record a syntactically valid full Git commit identity and explicit UTC preparation-time claims; do not verify those claims. Fixed 2027-01-11 to 2027-07-12 server-day interval, conservative anchor deadline 2027-01-10 10:00:00 UTC (earliest start with allowed +14-hour offset). Refuse a claimed preparation time at/after deadline. This is not a trusted time check or backdating prevention.
- Local consistency verification recomputes manifest and byte hashes exactly and rejects altered fields, claims, bytes, digest or authorization flags. No file reader, CLI, external source, signing key, timestamp service, trading or provider call.
- Output explicitly denies source commit and complete inventory verification, clock, reviewer identity, independence, evidence provenance, final evaluator, anchor, registration, collection, evaluation and execution authorization. A structurally complete packet cannot establish authenticity or independent review. It is a draft component list, not an accepted registration.
- Five synthetic regression tests for exact digests, missing/extra components, bounds, deadline, and tampering. No actual evidence supplied in this change.

## Blocking requirements
A full transitive inventory and final independently reviewed operational evaluator must be added to the eventual registration. The actual evidence contents and independence must be verified outside this packet builder. Obtain an independent timestamped anchor on the complete reviewed protocol before the conservative deadline or invalidate the draft and issue a new future-only window. No automatic activation or performance evaluation.
