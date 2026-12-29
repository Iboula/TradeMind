# Spec 015 — Élargir la recherche au forex et aux indices américains

## Pourquoi

Décision d'Ibrahima (29 décembre 2026, carte « Élargir à d'autres marchés ») : après 15 familles sans avantage sur le Bitcoin, tester les mêmes règles sur des marchés où le lot minimum laisse plus de place à 300 €.

## Données

Export MT5 VTMarkets-Demo du 29 décembre 2026 (script `export-marches.ps1`), M1 du 1er janvier 2025 au 28 décembre 2026, ticks des 21 et 22 décembre. Les 10 manifestes sont vérifiés (SHA-256). Les fichiers restent hors du dépôt.

| Marché | Symbole broker | Lot mini | Spread retenu (ticks, p95) | Stop max à 3 € | Stop type (1,5 × ATR M15) | Spread / stop |
| --- | --- | --- | --- | --- | --- | --- |
| EURUSD | EURUSD-VIP | 0,01 | 15 points | 320 points | 80 points | 19 % |
| GBPUSD | GBPUSD-VIP | 0,01 | 18 points | 320 points | 99 points | 18 % |
| USDJPY | USDJPY-VIP | 0,01 | 19 points | 521 points | 128 points | 15 % |
| US500 | SP500. | 0,1 | 46 points | 3 203 points | 900 points | 5 % |
| NAS100 | NAS100. | 0,1 | 100 points | 3 203 points | 4 838 points | 2 % |
| BTCUSD (rappel) | BTCUSD | 0,01 | 1 712 points | | 30 648 points | 6 % |

- MT5 donne pour NAS100. une valeur du tick de 0,01 non convertie en EUR. La copie locale de la spec utilise la valeur de US500 (0,009366 EUR), car les deux contrats ont la même taille et le même tick en USD.
- Sur le Nasdaq, le stop type dépasse souvent le stop maximal au lot minimum : beaucoup de trades sont refusés par le moteur de risque, surtout en 2026.
- Sur le forex, le spread pèse trois fois plus qu'ailleurs sur un stop M15 normal.

## Changements

- `TradingSessionProfile` : profils `forex` (dimanche 17:00 à vendredi 17:00 New York, pause de rollover de quelques minutes) et `cme-equity-index` (pause 17:00–18:00 New York), pour EURUSD, GBPUSD, USDJPY, US500 et NAS100.
- Contrôle qualité : sans pause quotidienne (forex), l'horloge du serveur est vérifiée sur les fermetures du week-end. Résultat : horloge new-york+7 confirmée à 99–100 % sur les 5 marchés. Verdict REVIEW partout (petits trous, quelques pics) ; USDJPY a un trou de 48 h le 11 septembre 2026, dans la période réservée.
- Nouvelle famille `session-momentum` (Gao, Han, Li et Zhou, 2018) : le mouvement des 30 ou 60 premières minutes après 09:30 New York prédit celui des 30 ou 60 dernières avant 16:00.

## Résultat

Voir `research/markets-2026-12-29.md`. 47 walk-forwards (9 familles × 5 marchés, plus `session-momentum` sur les 2 indices) : aucun avantage démontré. Deux familles de retour à la moyenne sur le Nasdaq (`rsi2-calm`, `rsi2-pullback`) sont positives hors échantillon et passent les coûts doublés et l'entrée retardée, mais échouent au test des réglages à ±50 %. Elles ne peuvent donc pas aller à la période réservée.
