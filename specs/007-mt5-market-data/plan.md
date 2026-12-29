# Plan 007 — partie 1

1. `terminal.py` : protocole `Terminal`, adaptateur `MetaTrader5Terminal` (appels de lecture seulement), `require_demo`.
2. `specs.py` : lecture de `symbol_info` vers `ContractSpec` (décimaux).
3. `history.py` : barres par fenêtres de 30 jours, ticks par jour, conversion en points, dédoublonnage.
4. `export.py` : CSV gzip reproductible, manifeste JSON, `verify`.
5. `cli.py` : commandes `specs`, `bars`, `ticks`, `verify` ; codes de sortie 0, 1 (erreur), 2 (compte non démo), 3 (fichier altéré), 4 (historique incomplet, ajouté après le premier export réel).
6. Tests pytest avec `FakeTerminal` ; job CI `python`.
7. ADR-0029, README du service, mise à jour du README et de la checklist démo.

# Plan 007 — partie 2

1. `TradeMind.MarketHistory.Domain` : barre, manifeste, specs de contrat, résultat d'import, exception avec code (aucune dépendance).
2. `Application` : `Mt5DatasetReader` (toutes les vérifications), `ContractSpecifications` (lecture et passage au moteur de risque), `IMarketHistoryStore`, `MarketHistoryImporter`, stockage en mémoire.
3. `Infrastructure` : `MarketHistoryDbContext`, migration écrite à la main avec contraintes de vérification, `PostgreSqlMarketHistoryStore` (COPY binaire vers une table temporaire, détection des conflits, verrou consultatif par série, une transaction).
4. `Cli` : `check`, `spec`, `migrate`, `import` ; codes de sortie 0, 1, 2 (refus), 3 (conflit).
5. Tests : fichiers de l'exporteur Python comme contrat entre les deux langages ; tests PostgreSQL avec Testcontainers en CI.
6. Règles de dépendances, ADR-0030, README.
