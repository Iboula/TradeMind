# Plan 011

- `StrategyValidator.WalkForwardAsync` (plis de mois calendaires, redémarrage mensuel, jugement commun) ; `WalkForwardFold` dans le rapport, avec `Trials` et `Significance`.
- `HoldoutLedger` (JSON Lines, ajout seul, seuil 0,05 / n, nombre de séries au hasard).
- `Strategies/ResearchStrategies.cs` : `BollingerSqueezeBreakoutStrategy`, `RsiPullbackStrategy` et leurs grilles.
- CLI : commandes `walk-forward` et `holdout`, période réservée retirée partout ailleurs.
- ADR-0034. Moteur de backtest et moteur de risque inchangés.
