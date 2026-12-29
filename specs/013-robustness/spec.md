# Spec 013 — Tests de robustesse avant la période réservée

## Pourquoi

Accord d'Ibrahima (29 décembre 2026) : un vrai avantage doit survivre à des conditions moins favorables. Idée reprise du projet quant-desk-24-7.

## Quoi

- Commande `trademind-backtest robustness --strategy <famille> --variant "<réglage figé>"`, sur la période de recherche, avec redémarrage mensuel :
  - tel quel ;
  - coûts doublés (spread et commission, dans le backtest et dans le calcul de taille du moteur de risque) ;
  - entrée retardée d'une barre de décision (15 min) ;
  - tous les réglages numériques à 50 % puis à 150 % (périodes, seuils, stops, objectifs ; heures fixes inchangées).
- Chaque cas doit rester gagnant (résultat net > 0 et espérance > 0). Sinon : ÉCHEC (code 7).
- `holdout` exige désormais `--robustness-report` : un rapport réussi pour la même stratégie, le même réglage et le même instrument.

## Résultat sur les trois candidats les moins mauvais (Bitcoin, juillet 2025 à août 2026)

| Candidat | Tel quel | Coûts ×2 | Entrée retardée | Réglages 50 % | Réglages 150 % |
|---|---|---|---|---|---|
| Cassure de canal (40, 3 R) | +0,03 R | −0,08 R | +0,07 R | −0,16 R | −0,02 R |
| Rebond RSI 2 en marché calme | +0,05 R | −0,07 R | +0,06 R | 0 trade | −0,01 R |
| Élan de la journée (60/60 min) | +0,05 R | −0,01 R | +0,20 R | −0,13 R | +0,19 R |

Les trois échouent, d'abord sur les coûts doublés. Leurs réglages viennent du walk-forward sur la même période : le cas « tel quel » est donc flatteur.

## Kronos (préparation)

- Code et poids sous licence MIT (dépôt GitHub `shiyu-coder/Kronos`, modèles `NeoQuasar/Kronos-mini` et `Kronos-small` sur Hugging Face).
- La date de fin des données d'entraînement n'est publiée ni dans le résumé ni dans le texte HTML de l'article (arXiv 2508.02739). Les poids ont été mis à jour pour la dernière fois le 9 septembre 2025. Par prudence, Kronos ne sera jugé que sur des données à partir du 1er octobre 2025.
- Pour le lancer ici, il faut télécharger les poids depuis huggingface.co, bloqué par le réseau de l'environnement.
