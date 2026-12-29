# Spec 009 — Moteur de backtest avec les vrais coûts (E6)

## Pourquoi

La porte G2 exige qu'une stratégie montre un avantage statistique après coûts, sur les vraies données de l'or et du Bitcoin, avec les règles de risque réelles. Il faut donc rejouer l'historique comme si le système avait tradé, sans tricher avec le futur et sans oublier un coût.

## Quoi (partie 1)

- Module `TradeMind.Backtesting` (Domain, Application, Cli `trademind-backtest`).
- Une stratégie décide à la clôture d'une barre de décision (par défaut 15 minutes, construite à partir des barres M1). Elle ne reçoit que des barres terminées.
- L'ordre est exécuté à l'ouverture de la barre M1 suivante. Les barres sont des prix bid : un achat paie l'ask (bid + spread), une vente à découvert se ferme sur l'ask.
- Stop et objectif sont donnés en points depuis le prix du graphique. La perte au stop vaut donc la distance du stop plus le spread, exactement ce que calcule le moteur de risque.
- Stop et objectif sont vérifiés sur chaque barre M1. Si les deux sont touchés dans la même minute, le stop passe en premier. Un stop sauté par un gap est exécuté à l'ouverture.
- Spread : le plus grand entre celui de la barre et le spread configuré (33 points pour l'or, 1 712 pour le Bitcoin, mesurés sur les ticks). Commission par lot aller-retour. Swap chaque nuit au changement de jour du serveur, triple le mercredi.
- Chaque trade est dimensionné et autorisé par le vrai moteur de risque (`RiskProfile.FromCapital`, 300 €, 1 % par trade, 3 % par jour, 10 % de drawdown, une position par instrument, pause après 3 pertes, pas de hausse du lot après une perte).
- Trous de données : aucune entrée sur la première barre après un trou ; aucune donnée n'est inventée (décision d'Ibrahima, 29 décembre 2026).
- Contrôle anti-données futures : la stratégie est rejouée une seconde fois avec toutes les barres après le milieu de la période décalées de 5 % ; ses décisions avant ce point doivent être identiques, sinon le backtest est refusé (code de sortie 6).
- Stratégies de référence : cassure de canal de Donchian et entrée au hasard (graine fixe), qui sert d'étalon : une stratégie qui ne fait pas mieux n'a pas d'avantage démontré.
- Résultat : trades, signaux refusés avec leur raison, courbe de capital, statistiques (taux de réussite, facteur de profit, espérance en euros et en R, drawdown maximal, série de pertes, coûts) et liste des hypothèses ; rapport JSON avec `--out`.

## Scénarios d'acceptation

- **S1** Achat : exécution à l'ouverture suivante au prix ask, sortie à l'objectif, taille calculée par le moteur de risque.
- **S2** Vente : sortie sur l'ask ; stop et objectif dans la même minute → stop.
- **S3** Gap au-delà du stop : sortie à l'ouverture, perte supérieure au risque prévu.
- **S4** Signal juste après un trou : pas d'entrée.
- **S5** Capital insuffisant : signal refusé `QuantityBelowMinimum`, aucun trade.
- **S6** Trois pertes dans la journée : quatrième signal refusé, reprise le lendemain.
- **S7** Swap : 5 nuits du mardi au vendredi (mercredi triple).
- **S8** Une seule position à la fois.
- **S9** Décisions sur barres de 15 minutes terminées seulement.
- **S10** Une stratégie qui lit la barre suivante est détectée ; les stratégies de référence passent le contrôle.

## Premiers résultats (1er septembre au 29 décembre 2026, 300 €, décisions sur 15 minutes)

| | Signaux | Refusés | Trades | Résultat | Facteur de profit | Drawdown max |
| --- | --- | --- | --- | --- | --- | --- |
| Or, cassure | 894 | 891 | 0 | 0 € | – | 0 % |
| Or, hasard | 404 | 400 | 0 | 0 € | – | 0 % |
| Bitcoin, cassure | 916 | 835 | 80 | −15,13 € | 0,87 | 9,4 % |
| Bitcoin, hasard | 585 | 567 | 16 | −30,00 € | 0,07 | 10 % (arrêt) |

- Or : avec un stop à 1,5 ATR sur 15 minutes (environ 11 $), le lot minimum risque 9 à 18 € pour un budget de 3 €. Tout est refusé, comme prévu : le risque n'est jamais augmenté pour atteindre le lot minimum.
- Bitcoin : avec la première version de la règle anti-martingale (risque plafonné au montant de la dernière perte jusqu'au prochain gain), la moitié des refus venait de ce plafond (453 sur 938), pour 24 trades à +5,37 €. Le 29 décembre, Ibrahima a choisi de plafonner le lot plutôt que le montant. Résultat : 80 trades, −15,13 €, facteur de profit 0,87. La cassure de référence n'a donc pas d'avantage après coûts sur cette période. L'entrée au hasard atteint la limite de drawdown de 10 % et le moteur de risque arrête de trader, comme prévu.

## Hors périmètre (parties suivantes)

- Lecture des barres depuis PostgreSQL et blocage si le rapport qualité n'est pas `pass` ou accepté.
- Walk-forward, in-sample / out-of-sample, tests de significativité (E7).
- Valeur du tick variable avec le taux EUR/USD.
