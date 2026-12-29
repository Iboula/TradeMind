# Spec 014 — Prévisions du modèle Kronos sur le Bitcoin

## Pourquoi

Accord d'Ibrahima (29 décembre 2026) : essayer Kronos, un modèle gratuit qui prévoit les chandeliers, après les données de Binance. C'est un signal d'une autre nature que les règles testées jusqu'ici.

## Précautions

- Licence MIT, pour le code comme pour les poids (Kronos-mini, 4,1 millions de paramètres).
- La fin des données d'entraînement n'est pas publiée. Les poids datent du 9 septembre 2025 : Kronos n'est jugé qu'à partir du 1er octobre 2025, pour qu'il ne puisse pas avoir appris la période testée.
- Chaque prévision, faite à l'heure pile, n'utilise que les 256 barres de 15 minutes déjà closes. Elle est lue par la stratégie à la clôture de la barre qui se termine à cette heure (`TimedSeries`).
- La période réservée (dès septembre 2026) n'est ni prévue ni lue.

## Quoi

- Script `research/kronos/forecast.py` : 7 833 prévisions horaires d'une heure, du 1er octobre 2025 au 31 août 2026, moyenne de 3 tirages, graine fixe. Environ 20 minutes sur 4 processeurs.
- Stratégie `kronos` : si le mouvement prévu dépasse 0,25, 0,5 ou 1 fois l'ATR, trade dans son sens, stop à 1 ou 1,5 ATR, sortie après 60 minutes (ou objectif à 1,5 R). Walk-forward : 4 mois de réglage, 2 mois de test.

## Résultat

- **Qualité brute, avant tout coût** : corrélation entre mouvement prévu et réel de 0,006, bon sens dans 50,5 % des cas. Pour les 10 % de prévisions les plus fortes : 52,6 % de bon sens, gain moyen de −0,005 % (le spread coûte 0,017 %).
- **Walk-forward à 300 €** (février à août 2026) : 397 trades, −101,96 €, −0,09 R [−0,20 ; +0,01], le hasard fait aussi bien dans 69 % des cas. NOEDGE.

Kronos ne prévoit pas mieux qu'une pièce de monnaie le Bitcoin à une heure. Il n'est pas retenu.
