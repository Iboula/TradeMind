# Plan 007 — partie 1

1. `terminal.py` : protocole `Terminal`, adaptateur `MetaTrader5Terminal` (appels de lecture seulement), `require_demo`.
2. `specs.py` : lecture de `symbol_info` vers `ContractSpec` (décimaux).
3. `history.py` : barres par fenêtres de 30 jours, ticks par jour, conversion en points, dédoublonnage.
4. `export.py` : CSV gzip reproductible, manifeste JSON, `verify`.
5. `cli.py` : commandes `specs`, `bars`, `ticks`, `verify` ; codes de sortie 0, 1 (erreur), 2 (compte non démo), 3 (fichier altéré).
6. Tests pytest avec `FakeTerminal` ; job CI `python`.
7. ADR-0029, README du service, mise à jour du README et de la checklist démo.
