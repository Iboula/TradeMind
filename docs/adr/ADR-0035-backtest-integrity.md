# ADR-0035: Structural chart levels, entry costs and sequential holdout budget

Status: Proposed (spec 019; partially supersedes ADR-0034's significance formula).

## Decision

Keep optional absolute stop and target prices in bid-chart points on a strategy signal. Relative distances remain the default. Shorts translate these chart levels to fixed ask triggers using entry spread, consistent with existing replay. Reject a crossed level; never silently relocate it. The simulated entry spread and round-trip commission drive risk sizing.

Use one append-only ledger for all instruments and allocate alpha_n = 0.05/(n*(n+1)) across globally ordered trials. The telescoping sum is at most 0.05, unlike repeated 0.05/n thresholds. Preserve full precision of empirical p-values. Reject incompatible legacy ledgers; continue only with a separately registered independent holdout, not a rewritten ledger. Do not change the existing boundary via CLI.

## Consequences

Historical results for structural strategies or bars with higher-than-configured spread can change. A fixed short ask trigger does not exactly track a structural bid level when spread changes later. The protocol still assumes valid p-values, a single trusted ledger and sequential execution; matched null models, atomic registration, dataset/horizon binding and physical holdout isolation remain necessary. No profitability or production-readiness claim follows.
