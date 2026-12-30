# Sprint 1C — Research data isolation and causal diagnostics

## Goal
Prevent routine CLI research access to the reserved bar payload and detect more classes of lookahead. No live execution or profitability claim.

## Acceptance criteria
- Research MT5 primary and reference exports must end at or before 2026-09-01 server epoch, exclusive, before opening the payload. Actual rows must lie in the manifest interval.
- External timestamped inputs containing reserved-period timestamps are rejected before strategy creation.
- Holdout and forward CLI commands are temporarily locked before opening data. Their existing domain protocol types remain available, but protected runs must not be reopened until registered experiment identities/configuration, atomic trial reservation and single-decision reporting exist.
- Compare decisions at three deterministic cuts on truncated and perturbed bar series, including volume/spread and the execution bar. Report detected differences, not proof of causal correctness.
- Test clean reference strategies, future OHLC, dataset length, volume, quarter-only leakage, manifest boundary, mixed/misdeclared payload and external cutoff.

## Non-goals / residual risks
This is an application guard, not a file-system permission boundary. External CSV/ZIP files are parsed before their timestamps can be checked; use separated exports and enforce storage access independently. Manifest metadata can be inaccurate; a dishonest payload is parsed only to reject it, never delivered to a strategy. The diagnostic assumes flat positions, tests finite cuts, and cannot verify externally precomputed Kronos/SMT features. No historical holdout is made pristine by this change. Forward evaluation is intentionally paused, not abandoned.