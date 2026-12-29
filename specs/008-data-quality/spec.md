# Spec 008 — Contrôle qualité des données de marché (FR-03)

## Pourquoi

Un backtest ne vaut que ce que valent ses données. Les barres MT5 sont en heure du serveur du courtier, avec des trous (pauses, week-ends, jours fériés, pannes) et parfois des prix faux. Avant qu'une barre serve à juger une stratégie, il faut savoir à quelle heure UTC elle correspond, quels trous sont normaux, et ce qui demande une décision.

## Quoi (partie 1)

- Horloge du serveur : `new-york+7` (heure de New York + 7 h, donc UTC+2 l'hiver et UTC+3 pendant l'heure d'été américaine), la règle de VT Markets et de la plupart des courtiers MT5. Confirmée sur le premier export réel : annonces US de 8 h 30 à 15 h 30 serveur en septembre comme en décembre, pause de l'or à minuit serveur toute l'année, historique de la démo à UTC+2 le 29 décembre.
- Profils de séance : `cme-metals` (or, argent : pause de 17 h à 18 h New York, fermé du vendredi 17 h au dimanche 18 h) et `around-the-clock` (Bitcoin, Ethereum).
- Rapport qualité par fichier :
  - trous classés : courts (5 barres au plus), pause quotidienne, week-end, fermeture (jour férié ou clôture anticipée), inattendus ;
  - concordance de l'horloge : part des pauses quotidiennes qui tombent à 17 h New York ;
  - anomalies : pic qui s'annule aussitôt (plus de 30 sigma), grand mouvement qui tient (annonce, informatif), prix figés (15 barres ou plus), spread plus de 3 fois supérieur à la médiane ;
  - statistiques de spread, avec l'avertissement que le spread d'une barre MT5 est le minimum de la barre.
- Verdict : `pass`, `review` (trous inattendus, pics, prix figés, pics de spread) ou `fail` (horloge non concordante, moins de 90 % des pauses).
- Commande `trademind-market-history quality <manifeste>...` : écrit `<nom>.quality.json` à côté du manifeste ; codes de sortie 0 (pass), 4 (review), 5 (fail).
- Le rapport ne modifie ni ne supprime aucune barre.

## Scénarios d'acceptation

- **S1** Serveur 07:41 le 29 décembre → 05:41 UTC ; 15:30 le 4 septembre → 12:30 UTC.
- **S2** Deux semaines d'or propres : `pass`, 8 pauses, 1 week-end, concordance 100 %.
- **S3** Les mêmes barres lues avec une horloge fixe UTC+2 en septembre : `fail`, `CLOCK_MISMATCH`.
- **S4** Panne de 110 minutes en pleine séance : `review`, un trou inattendu ; 3 minutes manquantes : trou court, sans effet sur le verdict.
- **S5** Clôture anticipée de Noël : fermeture informative, `pass`.
- **S6** Bitcoin, 22 h sans barre : `review`.
- **S7** Pic qui s'annule : `review` ; saut qui tient : informatif.
- **S8** Prix figés et pic de spread : `review`.

## Résultats sur le premier export réel (1er septembre au 29 décembre 2026)

- Or : `pass`. 63 pauses, 15 week-ends, 5 fermetures (dont Noël et le lendemain de Thanksgiving), concordance de l'horloge 98 %.
- Bitcoin : `review`. 13 trous inattendus (1 821 barres), dont 22 h le 27 décembre ; 1 pic qui s'annule.
- Ticks du 21 et du 22 décembre : spread réel de l'or médiane 28, 99e centile 33, max 35 points (barres : 27) ; Bitcoin médiane 1 703, max 1 712 (barres : 1 694). Coûts retenus pour les backtests : 33 et 1 712 points, commission nulle.

## Hors périmètre (parties suivantes)

- Enregistrer les rapports en base et exiger un `pass`, ou un `review` accepté par l'opérateur, avant un backtest.
- Contrôle qualité des ticks.
