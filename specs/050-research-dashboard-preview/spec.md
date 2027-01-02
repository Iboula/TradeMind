# Spec 050 — G2 research dashboard preview (Sprint 7 preparation)

Status: proposed for review; G3 remains closed. This is not E9 completion.

## Scope and acceptance
- AC1: local .NET 9 Blazor static SSR read-only preview, no external connections or runtime scripts.
- AC2: render the embedded spec 035 draft (instruments, strategy names, horizon, proposed server-day window and minimum sample); refuse any non-draft or authorization-enabled proposal at startup.
- AC3: always show G3 locked and evidence conditions as unverified. Never show interim outcomes, fabricated observations, live prices or readiness inferred from CI.
- AC4: no broker, model, data service, API client, database, credential, write form, deployment or execution endpoint. No changes to trading/risk/AI modules.
- AC5: solution build and tests include the independent UI host and its tests. Existing CI checks remain mandatory; do not merge while preceding sprints are unmerged.
- AC6: the preview is not the registered evaluator or dashboard with real operational data. Opening G3 remains contingent on G2 under ROADMAP.md.

## Architecture
Standalone presentation host within the solution, no dependency on any TradeMind runtime project. The frozen proposal is embedded at build time; no file ingestion or dynamic data loading is exposed. This avoids adding a second source of truth or crossing module boundaries.

## Run locally
```sh
dotnet run --project src/TradeMind.ResearchDashboard
dotnet test tests/TradeMind.ResearchDashboard.Tests --configuration Release
```
Open http://127.0.0.1:5087. Local preview only; not designed for network deployment. The tests use the in-process test host (no external network).
