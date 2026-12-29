# Plan 009 — partie 1

1. Domain : `StrategySignal`, `BacktestTrade`, `RejectedSignal`, `EquityPoint`, `BacktestStatistics`, `BacktestResult`.
2. `IBarStrategy` et `DecisionBarAggregator` (barres de décision terminées seulement).
3. `BacktestEngine` : exécution bid/ask, stop avant objectif, gaps, swap, commission, appel du vrai `IRiskEngine` pour chaque signal avec l'état du compte et l'historique de discipline.
4. `LookaheadCheck` : signaux comparés avec un futur modifié.
5. Stratégies de référence : cassure de Donchian, entrée au hasard.
6. CLI `trademind-backtest`, rapport JSON.
7. Tests (16), essai sur l'export réel, ADR-0032.
