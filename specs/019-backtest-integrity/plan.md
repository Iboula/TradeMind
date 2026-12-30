# Plan — Sprint 1 integrity

## Baseline

Main commit b60593f9ee37a9c87e8692c2affe5a2aacd4119d. Keep .NET 9 module boundaries and the existing risk engine. No new packages.

## Implementation

1. Add optional absolute bid-chart prices to StrategySignal without changing existing positional constructor.
2. Resolve levels against next open, reject invalid levels, and reconstruct the entry-specific instrument risk specification from actual simulated costs.
3. Attach structural levels in ICT/SMT signal builders.
4. Apply a summable global alpha-spending sequence to the shared ledger and prevent boundary overrides. Preserve the original ledger.
5. Add synthetic regression tests and record remaining gaps.

## Validation

Run dotnet restore TradeMind.sln, dotnet build TradeMind.sln --configuration Release, and dotnet test TradeMind.sln --configuration Release. Local environment lacks the .NET SDK and HTTPS clone failed; CI must validate the draft PR. Do not mark this sprint complete until CI is green and the remaining lots are implemented.

Historical baseline reproduction requires the original data/export manifests and commands. Never use the reserved data for regression or tune on it.
