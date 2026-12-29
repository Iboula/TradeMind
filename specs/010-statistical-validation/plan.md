# Plan 010 — Validation statistique

- `TradeMind.Backtesting.Domain` : `ConfidenceInterval`, `RandomBenchmark`, `VariantResult`, `ValidationVerdict`, `ValidationReport`.
- `TradeMind.Backtesting.Application/Validation/StrategyValidator.cs` : découpage, mise au point, validation, bootstrap, étalon au hasard (exécuté en parallèle).
- `Strategies/CandidateStrategies.cs` : `OpeningRangeBreakoutStrategy`, `EmaPullbackStrategy`. `ReferenceStrategies.Variants(nom)` donne la grille de chaque stratégie.
- CLI : sous-commande `validate`, codes de sortie 0 / 7 / 8, rapport JSON.
- Le moteur de backtest et le moteur de risque ne changent pas.
- ADR-0033.
