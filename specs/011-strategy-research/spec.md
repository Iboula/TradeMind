# Spec 011 — Recherche de stratégies Bitcoin, essais comptés et période réservée

## Pourquoi

Plus on essaie de stratégies, plus l'une d'elles finit par paraître bonne par chance. Pour qu'un « avantage » veuille dire quelque chose, il faut une période que personne n'a regardée, et compter chaque essai fait dessus. Décision d'Ibrahima (29 décembre 2026) : chercher d'autres stratégies sur le Bitcoin et laisser l'or de côté tant que le capital reste à 300 €. La période réservée et le comptage des essais sont une proposition de méthode (pas encore une décision d'Ibrahima), soumise avec cette PR.

## Quoi

- **Période réservée** : du 1er septembre au 28 décembre 2026 (heure serveur, `--holdout-from`, défaut 2026-09-01). Toutes les commandes la retirent des données, sauf `holdout`. Les trois premières familles (cassure de canal, séance d'ouverture, retour sur EMA) l'ont déjà vue dans la spec 010 ; la période n'est neuve que pour les nouvelles familles. Le registre refuse ces trois familles (`HoldoutLedger.SeenReservedPeriod`).
- **Walk-forward glissant** (`walk-forward`) sur la période de recherche (janvier 2025 à août 2026) : réglage sur 6 mois (`--train`), test sur les 2 mois suivants (`--test`), puis on avance de 2 mois. Chaque mois repart de 300 €. Seuls les mois de test sont jugés, mis en commun, avec les mêmes critères que la spec 010 (30 trades, net positif, intervalle 95 % au-dessus de zéro, mieux que le hasard).
- **Passage sur la période réservée** (`holdout --variant <réglage figé> --ledger research/holdout-ledger.jsonl`) : réservé à un candidat qui a réussi le walk-forward. Chaque passage est inscrit dans le registre, qui est versionné dans le dépôt. Le n-ième essai sur un instrument doit battre le hasard avec p < 0,05 / n (Bonferroni), avec au moins 10 / seuil séries au hasard. Un même réglage ne peut passer qu'une fois.
- **Quatre nouvelles familles** :
  - cassure après compression de volatilité (bandes de Bollinger 20, 2 écarts-types ; compression = largeur parmi les 10/20/30 % plus étroites des 100 dernières barres ; stop à la moyenne ; objectif 1,5/2/3 R) ;
  - rebond RSI court dans la tendance (RSI 2 sous 5/10 au-dessus de la moyenne 200, ou l'inverse ; stop 1/1,5 ATR ; objectif 1/1,5/2 R) ;
  - élan à l'ouverture d'une séance (une fois par jour à 3 h, 10 h ou 16 h serveur, dans le sens des 4 ou 16 dernières barres ; stop 1 ATR ; objectif 1/2 R) ;
  - rebond RSI 2 filtré par le régime (seulement si l'ATR 14 est sous 0,8 ou 1 fois l'ATR 96).

## Scénarios d'acceptation

- **S1** Le 3e essai sur le Bitcoin a un seuil de 0,0167 et 600 séries au hasard ; un réglage déjà passé est refusé.
- **S2** Le registre s'ajoute ligne par ligne et se relit.
- **S3** Le walk-forward règle sur les mois passés et ne juge que les mois suivants.
- **S4** Les deux nouvelles familles passent le contrôle anti-données futures et produisent des signaux.

## Résultat (Bitcoin, 15 min, 300 €, walk-forward sur juillet 2025 à août 2026)

| Famille | Trades testés | Net | Espérance (intervalle 95 %) | Hasard aussi bon | Verdict |
|---|---|---|---|---|---|
| Compression puis cassure | 348 | −117,41 € | −0,17 R [−0,31 ; −0,03] | 92 % | NOEDGE |
| Rebond RSI 2 | 537 | −84,31 € | −0,06 R [−0,16 ; +0,05] | 38 % | NOEDGE |
| Retour sur EMA | 573 | −206,08 € | −0,17 R [−0,28 ; −0,06] | 97 % | NOEDGE |
| Cassure de canal | 427 | +15,63 € | +0,01 R [−0,15 ; +0,16] | 6,5 % | NOEDGE |
| Séance d'ouverture | 69 | −9,97 € | −0,05 R [−0,39 ; +0,32] | 40 % | NOEDGE |
| Élan à l'ouverture d'une séance (3 h, 10 h ou 16 h serveur) | 348 | −111,30 € | −0,13 R [−0,26 ; −0,01] | 66 % | NOEDGE |
| Rebond RSI 2 en marché calme (filtre de régime) | 303 | +8,29 € | +0,03 R [−0,08 ; +0,15] | 13 % | NOEDGE |

En barres d'une heure, la compression et le rebond RSI 2 ne font que 25 et 85 trades sur 14 mois : à 300 €, le lot minimum interdit la plupart des stops d'une heure (environ 320 $ au plus, coûts compris).

Aucune des sept familles ne réussit le walk-forward ; la période réservée n'a donc pas été utilisée (registre vide). Le réglage choisi change presque à chaque période et un bon réglage passé ne prédit pas la suite : ces signaux techniques simples n'ont pas d'avantage sur le Bitcoin en 15 minutes après un spread de 17 $. Le hasard perd environ 0,08 R par trade : c'est le coût du spread pour les petits stops qu'impose un capital de 300 €. Une stratégie doit donc gagner plus de 0,08 R par trade avant coûts, rien que pour être à zéro.
