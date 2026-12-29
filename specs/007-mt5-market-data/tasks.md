# Tâches 007 — Données MT5

- [x] T1 — Paquet `trademind-mt5`, protocole terminal, compte démo exigé
- [x] T2 — Specs de contrat réelles (FR-04)
- [x] T3 — Barres M1/M5 avec spread, ticks avec spread (FR-01, FR-02)
- [x] T4 — Export CSV gzip, manifeste, `verify`
- [x] T5 — Tests (12) et job CI Python
- [x] T6 — ADR-0029, README
- [x] T7 — CI verte, revue, puis validation par Ibrahima avant la fusion (PR #42)
- [x] T8 — Premier export réel sur la démo (par Ibrahima, 29 décembre : compte en EUR, M1 tronquées à environ 99 600 barres)
- [x] T9 — Partie 2 : module `TradeMind.MarketHistory`, lecteur vérifié, stockage PostgreSQL, outil `trademind-market-history`
- [x] T10 — Specs de contrat vers le moteur de risque (spread en ticks, commission)
- [x] T11 — Tests (34 unitaires, 6 PostgreSQL), règles de dépendances, ADR-0030
- [x] T11b — Leçons du premier export réel (29 décembre) : spread 0 refusé, 95e centile mesuré sur les barres, historique tronqué détecté (code 4)
- [x] T12 — CI verte, revue, puis validation par Ibrahima avant la fusion (PR #43)
- [ ] T13 — Importer le premier export réel (après T8) ; puis spec qualité (FR-03)
