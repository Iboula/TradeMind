# Spec 007 — Données de marché MT5 (service Python), partie 1

- **Statut :** partie 1 implémentée (en revue)
- **Epic :** E4 — Collecter les données de marché (porte G2)
- **Exigences :** FR-01 (historique M1, M5, ticks), FR-02 (spread historisé), FR-04 (specs de contrat réelles), NFR-02 (prix sans flottants), NFR-04 (aucun secret dans le code)

## Pourquoi

La rentabilité d'une stratégie ne peut être jugée que sur les vraies données de l'or et du Bitcoin, avec le spread réellement observé et les caractéristiques réelles du contrat chez le courtier. Rien de tout cela n'existait dans le dépôt. La décision du 21 décembre 2026 fixe l'accès à MT5 : un service Python avec le paquet officiel `MetaTrader5`.

## Quoi (partie 1)

- Paquet Python `python/mt5-data` (`trademind-mt5`), en lecture seule et sans aucune fonction d'ordre.
- Compte démo exigé : sur un autre compte, refus avec le code de sortie 2, avant toute lecture.
- `specs` : taille de contrat, tick size, tick value, lot minimum, pas, maximum, distance de stop minimale, mode de remplissage, devises, swaps.
- `bars` : M1 ou M5 avec le spread de chaque barre, lu par fenêtres de 30 jours, sans doublons aux bords des fenêtres.
- `ticks` : tous les ticks, lus jour par jour, avec le spread (ask − bid).
- Prix en points entiers. Heure du serveur du courtier, déclarée comme telle.
- CSV gzip et manifeste : plage, nombre de lignes, colonnes, SHA-256. La commande `verify` détecte une altération. Les mêmes données donnent les mêmes fichiers.
- Identifiants uniquement par variables d'environnement, jamais écrits sur disque.
- Job CI Python (tests avec un faux terminal).

## Scénarios d'acceptation

- **S1** Les specs exportées correspondent à celles du terminal (taille, tick value, lot minimum, niveau de stop, remplissage).
- **S2** Compte non démo : refus, aucun fichier écrit.
- **S3** Barres sur deux fenêtres : aucune barre en double, spread conservé.
- **S4** Ticks : spread en points.
- **S5** Manifeste : lignes, plage, empreinte ; un fichier modifié est détecté.
- **S6** Le mot de passe n'apparaît dans aucun fichier écrit.
- **S7** Le paquet ne contient ni `order_send`, ni `order_check`, ni `positions_get`.

## Quoi (partie 2)

- Module .NET `TradeMind.MarketHistory` : lecture des exports, stockage PostgreSQL, outil `trademind-market-history` (`check`, `spec`, `migrate`, `import`).
- Un export est refusé s'il ne vient pas d'un compte démo, si son empreinte, ses colonnes ou son nombre de lignes ne correspondent pas au manifeste, si une barre est incohérente (bas > 0, ouverture et clôture entre bas et haut, spread positif ou nul), ou si les heures ne sont pas alignées sur l'unité de temps et strictement croissantes.
- Import atomique : le même fichier deux fois n'ajoute rien ; deux exports qui se chevauchent n'ajoutent que les nouvelles barres ; une barre déjà stockée qui diffère est un conflit et rien n'est écrit.
- Chaque barre stockée garde l'empreinte du fichier qui l'a apportée.
- Les specs exportées remplissent `InstrumentRiskSpecification` et `InstrumentTradingCosts` (spread converti en ticks, commission aller-retour par lot à fournir, car MT5 ne la donne pas).
- Chaîne de connexion uniquement par la variable d'environnement `TRADEMIND_MARKET_HISTORY_CONNECTION`.

## Scénarios d'acceptation (partie 2)

- **S8** Les fichiers produits par l'exporteur Python sont lus et importés tels quels.
- **S9** Fichier altéré, compte réel, nom de fichier hors du dossier, lignes manquantes, barre incohérente, heure mal alignée ou en double : refus avec un code précis.
- **S10** Le même fichier importé deux fois : `AlreadyImported`, aucune barre ajoutée.
- **S11** Chevauchement identique : seules les nouvelles barres sont ajoutées.
- **S12** Barre modifiée entre deux exports : `Conflict`, rien n'est écrit.
- **S13** La base refuse une barre incohérente même sans passer par le lecteur.
- **S15** Spread lu à 0 (marché fermé) : refusé ; il faut donner un spread, ou un manifeste de barres pour prendre le 95e centile observé.
- **S16** Export dont le début ou la fin manque de plus de 4 jours (limite « Max bars in chart ») : refus, code de sortie 4, sauf `--allow-partial`.
- **S14** Specs XAUUSD (tick 0,01, tick value 1 USD, spread 25 points, commission 7) : spécification de risque avec 25 ticks de spread et 7 USD de commission.

## Hors périmètre (parties suivantes)

- Chargement des ticks dans PostgreSQL (ils restent en fichiers).
- Conversion de l'heure serveur en UTC, détection des trous, doublons, prix aberrants et fermetures (FR-03, epic E5).
- Ordres démo via Python (l'EA MQL5 reste la voie actuelle).
