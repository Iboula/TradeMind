# 037 — Prospective data-quality contract (draft)

## Story

As the research reviewer, I want to distinguish missing M1 data from independently documented market closures, without calculating any signals or opening protected historical datasets.

## Scope and acceptance criteria

- Exactly the two frozen spec 035 identities, VTMarkets-Demo, EUR, M1, integer points, existing MT5 export schema v1. Split the fixed 26-week study into 26 contiguous Monday-to-Monday server-wall-clock exports per symbol, each with a manifest, gzip CSV and contract snapshot. A full mechanical report requires all 52 exports. No partial-window evaluation.
- Every calendar day (182 per symbol) must have an explicit schedule record, including closed days. Each open session contains half-open minute intervals and explicit real UTC offsets in minutes; each day references a calendar/clock evidence SHA-256. No inferred closure from observed data. Reject overlapping intervals and nonmonotonic UTC mappings. Shared open minutes must map to the same UTC across symbols. A full clock review, including nonoverlapping sessions and ambiguous wall times, is still mandatory.
- Refuse invalid source and range identities, inconsistent contract point/digits, changed static contract point/size/volume/currency fields between weeks, invalid hashes, malformed or oversized archives, invalid OHLC, duplicate/out-of-order/misaligned bars, and mismatched row count/first/last time. Require explicitly UTC-encoded request timestamps as used by the current exporter (server wall time encoded as epoch, NOT a claim that this is real UTC). Self-reported generation timestamps must be at least 14 hours after the nominal week boundary (conservative across supported UTC offsets).
- Report separate counts of expected, observed, missing and unexpected minutes and zero spread records per day with immutable input content digests. Known closed days are explicitly represented. Any missing/unexpected minute or zero spread requires review. No imputation or price outcome. Report only mechanical checks; no authorization, no verified registration, provenance, calendar evidence, cost evidence or fixed-end gate.
- Synthetic tests only. Pure module accepts supplied bytes and typed schedule rows, no MT5, filesystem access, CLI, network, strategy or execution calls. Historical data gates remain unchanged.

## Why this is intentionally conservative

Existing history.py skips duplicate timestamps, and its edge-gap check can accept incomplete internal coverage. A CSV that passes these checks cannot prove the raw terminal did not silently truncate or deduplicate. A real collector must preserve raw request/window diagnostics, validate overlap equality at inclusive MT5 chunk boundaries, fail on conflicting duplicates, and pin each immutable original export. An empty week requires an explicit audited closure export, not a missing file; current collector does not support all-empty bars. The proposed weekly format is a design choice, not operationally activated.

Actual quote sessions, holiday exceptions, server timezone and price-side semantics have not been independently verified. The expected-minute calendar must be independently fixed before the study; never edit it to fit observed prices or missing minutes. If verified no-tick intervals or unforeseen closures require a less strict coverage rule, redesign and anchor a new future-only experiment rather than silently relaxing this one. Ambiguous repeated wall-clock minutes are not representable by current export schema; refuse them and resolve before registration. Weekly snapshots cannot prove no intraperiod contract change; review broker notices and symbol snapshots separately. Zero spread is an anomaly requiring review, not a free trade.

## Blocking work before any prospective observation

1. Verify demo account/server/currency and independently source exact per-symbol session calendars, DST offsets, holidays, quote basis (bid vs other), point scaling and actual commission/spread/slippage evidence. The frozen cost proxy remains unchanged; this PR checks data format and spread availability only, not economic cost adequacy.
2. Build a separate reviewed read-only weekly collector with immutable snapshots/coverage logs and explicit clock evidence. No automatic backfilling from the examined historical period. No credentials in source or reports. Ensure external data is stored locally, not committed.
3. Implement cold-start full-window signal extraction with fixed strategy identities, the precise spec 033 gap/horizon semantics and no look-ahead. Independently review against synthetic fixtures.
4. Pin final collection/evaluator/runtime/calendar/cost protocol and independently anchor before the proposed January 11, 2027 server-time start, otherwise issue a new future-only proposal. Only end-of-window evaluation after independent verification, no interim outcome scores and no trading. Existing ExperimentJournal remains unchanged.

Mechanical consistency is not independent evidence of correctness, profitability, or permission to operate.
