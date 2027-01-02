# Spec 052 — Verified replay to draft evaluator inputs (Sprint 6L)

Status: draft; synthetic tests only. No data collection, live connector, score, registration or G3 activation.

- Keep the public weekly and family inspection reports coverage-only, with the same shape and false permission flags.
- Internal replay returns ordered immutable integer M1 rows and exact point from the same bytes already mechanically replayed. No second read of the payload to prepare inputs.
- Private bridge collects both markets only after the complete ordered 52-archive family and static contract checks pass; no partial result. Preserve full OHLC volume and spread fields for C# HistoricalBar, and exact M1 timestamp/open/spread for the Python observation kernel. Validate count, ordering, point and bounds.
- Test real mechanical replay using 52 artificial archives; assert shared row identity, unchanged coverage report, late missing archive and duplicate-directory refusal.
- This is only an internal integration seam, not an authorization check or independently verified evaluator. Do not invoke with real market files before the reviewed registration and end-only gate. No public CLI or output path exists. The final operational evaluator, source inventory, independent evidence and independent timestamp remain mandatory.
