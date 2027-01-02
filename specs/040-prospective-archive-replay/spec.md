# 040 — Prospective archive raw replay (draft)

## Story
As an independent reviewer, I want to reconstruct archived price-point bars from canonical original raw window rows and detect inconsistencies before they can enter a prospective extractor.

## Acceptance criteria
- Exactly one frozen market/week and supplied complete calendar. Require the create-once archive's four expected regular files and complete marker; refuse missing, unexpected or symlink members. Bound reads, validate all content digests and existing mechanical weekly data-quality checks.
- Verify recorded calendar digest, capture envelope, contract snapshots, exact raw request ranges and raw row digests; reconstruct exact point values; replay inclusive overlap agreement and ordering. Recreate CSV from observations and compare to decompressed archived payload. No outcome metrics and no market connector.
- Refuse mechanically inconsistent artifacts even if their local index and row hashes have been recalculated. A completely coherent replacement of all files and self-reported timestamps is still possible: external independent anchors and original-source authenticity remain separate mandatory controls.
- Synthetic tests only. Output explicitly denies provenance, registration, fixed-end verification and permission to trade. No operational CLI, automatic collection, or reserved-period access.

Bounded archive checks do not prove the calendar, actual broker quote basis, costs, server clock or authenticity. The future runner must verify independent evidence and retain failure logs; no strategy evaluation from a draft archive.
