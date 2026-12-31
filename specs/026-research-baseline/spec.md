# Sprint 2A — Repeatable GOLD/BTC price-only baseline

- Use fixed 16-family/instrument research jobs (eight price-only families including ICT; two instruments), continuous out-of-sample capital only.
- Require explicit research-only demo M1 manifests (2025-01-01 to 2026-09-01 exclusive), compatible contracts and costs, preflight both ranges before payload hashing; use existing .NET reader for actual bar validation.
- No arbitrary CLI command, monthly reset, holdout or forward. Preserve every result, failure, report digest and input fingerprint; no overwriting a batch.
- Synthetic Python tests; independently reproduce on actual exports when supplied. Prior monthly results are not directly comparable. This is exploratory, not confirmation; external Kronos/SMT audit and truly independent validation remain outstanding.
