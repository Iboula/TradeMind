# Spec 010 — Validation statistique contre le hasard (E7)

## Pourquoi

Un backtest positif ne prouve rien : en essayant assez de réglages, on finit toujours par en trouver un qui a gagné sur le passé. La porte G2 exige un avantage **démontré** : la stratégie doit gagner sur des données qu'elle n'a jamais vues, après coûts, nettement mieux que des entrées au hasard.

## Quoi (partie 1)

- Commande `trademind-backtest validate --strategy <nom>` et classe `StrategyValidator`.
- Découpage dans le temps : les premiers 60 % de la période servent à la mise au point (`--split`), les 40 % restants à la validation. Aucune barre n'est dans les deux parties.
- Mise au point : chaque réglage de la grille de la stratégie est testé sur la première partie seulement. Le réglage retenu est celui qui a la meilleure espérance en R parmi ceux qui ont au moins 10 trades.
- Validation : ce seul réglage est rejoué une fois sur la seconde partie, avec les mêmes coûts et le même moteur de risque que le backtest (spec 009).
- Intervalle de confiance : bootstrap (10 000 tirages avec remise) de l'espérance par trade en R, bornes à 2,5 % et 97,5 %.
- Étalon : 200 séries d'entrées au hasard sur la même période de validation, à la même fréquence de signaux, avec les mêmes coûts et règles de risque. Valeur p unilatérale = part des séries au moins aussi bonnes que la stratégie (correction +1).
- Contrôle anti-données futures sur chaque réglage avant tout calcul (code 6 en cas d'échec).
- Verdict :
  - **EDGE** (code 0) : au moins 30 trades en validation, résultat net positif après coûts, borne basse de l'intervalle au-dessus de zéro, et valeur p contre le hasard sous 5 %.
  - **NOEDGE** (code 7) : assez de trades, mais au moins une condition manque. Le rapport dit laquelle.
  - **INCONCLUSIVE** (code 8) : moins de 30 trades en validation.
- Stratégies candidates, chacune avec sa grille :
  - cassure de Donchian (période 10/20/40, objectif 1,5/2/3 R) ;
  - cassure de la séance d'ouverture (début 10 h ou 16 h serveur, plage de 2 ou 4 barres, objectif 1,5/2/3 R), stop à l'autre bord de la plage ;
  - retour sur moyenne mobile dans la tendance (EMA 20/50, stop 0,75/1/1,5 ATR, objectif 1,5/2/3 R).
- Rapport JSON avec `--out` : tous les réglages testés, le réglage retenu, les résultats de validation, l'intervalle, l'étalon, le verdict et ses raisons.

## Hors périmètre (partie 2)

- Walk-forward glissant sur plusieurs fenêtres, dès que l'export long (depuis le 1er janvier 2025) est reçu.
- Correction pour le nombre de stratégies essayées (par exemple seuil de Bonferroni ou test de White).
- Lecture des barres depuis PostgreSQL et rapport qualité exigé (spec 009 partie 2).

## Scénarios d'acceptation

- **S1** Le découpage coupe dans le temps, sans chevauchement.
- **S2** Des trades nettement gagnants donnent un intervalle au-dessus de zéro ; des trades mélangés donnent un intervalle qui contient zéro.
- **S3** Sans assez de trades en validation, le verdict est INCONCLUSIVE.
- **S4** Le réglage est choisi sur la première partie seulement : sur un marché qui monte puis baisse, « toujours acheteur » est retenu puis perd en validation, verdict NOEDGE.

## Premier résultat (export du 1er septembre au 29 décembre 2026, 300 €)

Mise au point du 1er septembre au 11 novembre, validation du 11 novembre au 28 décembre. Aucune stratégie n'a d'avantage démontré :

| Instrument, stratégie, barres | Trades en validation | Net | Espérance (intervalle 95 %) | Hasard aussi bon | Verdict |
|---|---|---|---|---|---|
| BTC, retour sur EMA, 15 min | 80 | +52,26 € | +0,26 R [−0,05 ; +0,57] | 1,5 % | NOEDGE (de peu) |
| BTC, cassure Donchian, 15 min | 42 | +0,25 € | 0,00 R [−0,40 ; +0,40] | 49 % | NOEDGE |
| BTC, séance d'ouverture, 15 min | 2 | +5,69 € | — | — | INCONCLUSIVE |
| Or, toutes | 0 à 2 | — | — | — | INCONCLUSIVE (lot minimum trop gros pour 3 € de risque) |

Le retour sur EMA est le seul candidat sérieux, mais sur 6 semaines seulement, et après avoir essayé environ 80 réglages au total : il doit être revalidé sur l'export long avant toute conclusion.
