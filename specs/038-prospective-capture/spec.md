# 038 — Read-only weekly capture and local evidence archive (draft)

## Story
As the Quant Lab operator, I want to preserve the original per-request M1 observations before deduplication and refuse corrupted or incomplete snapshots, without exposing an order interface or reading any actual data before independent registration.

## Acceptance criteria
- Exactly a frozen market and server-time week from spec 035. Verify account demo/EUR/VTMarkets-Demo before and after requests, contract identity and static fields before/after capture. Require an explicit UTC clock and conservative 14-hour close buffer BEFORE the first terminal call.
- Seven one-day requests with inclusive endpoints. The six internal boundary minutes are queried twice and must agree (including presence/absence); reject duplicates within a response, ordering and range errors. Exclude the first minute of the next week. Preserve raw returned fields (canonical integer values and decimal price strings, not native wire bytes) and per-window SHA-256, with request bounds and before/after contract snapshots.
- Convert exactly to contract price points; reject off-grid prices rather than round. Validate immediately against spec 037 weekly mechanical coverage; missing, unexpected or zero-spread rows refuse the capture. Explicit closed days and all-closed weeks must still have evidence and valid responses.
- Serialize the existing MT5 manifest and gzip CSV format. Create-once archive with payload, manifest, contract and raw evidence hashes; completion index last. No automatic retries/overwrites or selective repair. Partial archive is invalid, not resumable. No public CLI, active terminal construction or order interface.
- Synthetic terminal only in tests. No MT5 credentials, actual market data, prices from reserved windows, strategy outcomes or trading. This draft is NOT a registration or a complete production workflow.

## Remaining operational blockers
The injected clock/terminal and evidence are not independently authenticated. The caller must verify the final protocol anchor before invoking the adapter with an actual terminal. This code does not supply that gate or a scheduler. The existing exporter and protected runner remain unchanged. Session calendar, server clock, quote basis, actual fees, and pre-start anchor remain pending. The complete index is a local consistency marker, not an external timestamp or tamper-proof archive; use restricted local data storage, independent content anchors and backups. A failed capture raises an error; the future orchestration layer must persist immutable failure evidence and avoid selective re-collection; the adapter does not currently persist raw responses on refusal. The existing quality layer conservatively rejects any discrepancy and the archive requires independent replay and verification before evaluation.

## Quant Lab roadmap
- 5D: build and test read-only capture component.
- 5E: independently review collection evidence, implement exact cold-start prospective signal extractor and fail-closed registration/one-shot evaluation.
- 6A: configure a local research-only worker on Windows, pinned runtime, experiment journal, task contracts, no orders and independent holdout isolation.
- 6B: automate exploratory hypotheses, backtests, baselines, robustness checks and reports with fixed budgets and immutable logs, no automatic promotion from exploration to confirmation. OpenAI/Claude may assist research and code review, not grant permissions or alter registered specifications.
- Any missed pre-start anchor requires a new future-only window. Profitability is not guaranteed by automation, nor established by a directional signal test.
