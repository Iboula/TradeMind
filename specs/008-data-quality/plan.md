# Plan 008 — partie 1

1. Domain : `DataQualityReport`, `DataGap`, `PriceAnomaly`, verdict.
2. `BrokerServerClock` (`new-york+7`, horloge fixe) avec les heures ambiguës ou sautées des changements d'heure.
3. `TradingSessionProfile` (`cme-metals`, `around-the-clock`), choisi par instrument.
4. `DataQualityAnalyzer` : trous classés en heure de New York, concordance de l'horloge, anomalies (sigma robuste = 1,4826 × médiane des rendements absolus), spread.
5. Commande `quality` et rapport JSON.
6. Tests synthétiques, mesure sur l'export réel, ADR-0031.
