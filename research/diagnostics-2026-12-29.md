# Diagnostic 2026-12-29 : capital et coûts, ou signaux ?

**Diagnostic, pas une validation.** Le capital de référence reste 300 € (confirmé par Ibrahima le 29 décembre 2026) ; les cas 1 000 € et 3 000 € sont simulés. La période réservée (dès le 1er septembre 2026) n'a pas été lue. Aucune ligne n'est ajoutée au registre `holdout-ledger.jsonl`.

Méthode : `trademind-backtest walk-forward` (réglage 6 mois, test 2 mois, redémarrage mensuel) sur janvier 2025 à août 2026, mois de test juillet 2025 à août 2026, 100 séries au hasard par cas. Chaque cellule : trades testés, espérance par trade [intervalle 95 %], part des séries au hasard au moins aussi bonnes.

### Bitcoin (spread 1 712 points = 17 $)

| Famille | 300 € | 1 000 € | 3 000 € | 300 €, spread ÷ 2 |
|---|---|---|---|---|
| donchian | 427 t, +0.01 R [-0.15 ; +0.16], p 0.06 | 1017 t, -0.05 R [-0.14 ; +0.05], p 0.27 | 838 t, -0.05 R [-0.15 ; +0.06], p 0.33 | 522 t, +0.02 R [-0.12 ; +0.17], p 0.07 |
| opening-range | 69 t, -0.05 R [-0.39 ; +0.32], p 0.41 | 239 t, +0.01 R [-0.18 ; +0.21], p 0.21 | 241 t, +0.03 R [-0.17 ; +0.23], p 0.18 | 62 t, -0.05 R [-0.41 ; +0.33], p 0.43 |
| ema-pullback | 573 t, -0.17 R [-0.28 ; -0.06], p 0.97 | 826 t, -0.10 R [-0.20 ; +0.00], p 0.75 | 775 t, -0.08 R [-0.18 ; +0.02], p 0.67 | 505 t, -0.18 R [-0.31 ; -0.06], p 0.96 |
| squeeze-breakout | 348 t, -0.17 R [-0.31 ; -0.03], p 0.91 | 538 t, -0.15 R [-0.26 ; -0.03], p 0.88 | 579 t, -0.10 R [-0.22 ; +0.02], p 0.73 | 335 t, -0.17 R [-0.32 ; -0.03], p 0.92 |
| rsi2-pullback | 537 t, -0.06 R [-0.16 ; +0.05], p 0.34 | 875 t, -0.02 R [-0.09 ; +0.04], p 0.18 | 831 t, -0.02 R [-0.09 ; +0.06], p 0.14 | 541 t, -0.05 R [-0.16 ; +0.05], p 0.36 |
| time-of-day | 348 t, -0.13 R [-0.26 ; -0.01], p 0.66 | 404 t, -0.12 R [-0.25 ; +0.00], p 0.74 | 406 t, -0.11 R [-0.24 ; +0.01], p 0.70 | 346 t, -0.13 R [-0.27 ; +0.02], p 0.66 |
| rsi2-calm | 303 t, +0.03 R [-0.08 ; +0.15], p 0.15 | 565 t, -0.00 R [-0.09 ; +0.08], p 0.19 | 559 t, -0.00 R [-0.09 ; +0.08], p 0.14 | 381 t, +0.03 R [-0.08 ; +0.14], p 0.13 |

### Or (spread 33 points = 0,33 $)

| Famille | 1 000 € | 3 000 € | 1 000 €, spread ÷ 2 |
|---|---|---|---|
| donchian | 359 t, +0.03 R [-0.13 ; +0.20], p 0.07 | 795 t, -0.01 R [-0.13 ; +0.09], p 0.27 | 381 t, -0.04 R [-0.18 ; +0.10], p 0.35 |
| opening-range | 58 t, +0.10 R [-0.30 ; +0.53], p 0.13 | 156 t, +0.09 R [-0.15 ; +0.33], p 0.15 | 62 t, +0.16 R [-0.27 ; +0.61], p 0.09 |
| ema-pullback | 572 t, -0.08 R [-0.20 ; +0.05], p 0.53 | 746 t, +0.00 R [-0.11 ; +0.12], p 0.22 | 571 t, -0.04 R [-0.18 ; +0.10], p 0.32 |
| squeeze-breakout | 189 t, +0.12 R [-0.12 ; +0.37], p 0.08 | 403 t, +0.06 R [-0.10 ; +0.23], p 0.11 | 180 t, +0.12 R [-0.13 ; +0.39], p 0.09 |
| rsi2-pullback | 315 t, -0.15 R [-0.29 ; -0.01], p 0.89 | 678 t, -0.04 R [-0.14 ; +0.05], p 0.46 | 336 t, -0.12 R [-0.26 ; +0.01], p 0.79 |
| time-of-day | 241 t, +0.05 R [-0.13 ; +0.22], p 0.24 | 295 t, -0.11 R [-0.24 ; +0.04], p 0.80 | 243 t, +0.05 R [-0.13 ; +0.23], p 0.25 |
| rsi2-calm | 239 t, -0.07 R [-0.21 ; +0.07], p 0.59 | 432 t, -0.12 R [-0.22 ; -0.01], p 0.82 | 246 t, -0.07 R [-0.22 ; +0.07], p 0.57 |

## Lecture

- **Aucun des 49 cas ne passe.** Ni plus de capital, ni un spread divisé par deux ne rend une famille rentable de façon démontrée.
- Sur le Bitcoin, plus de capital donne plus de trades (le lot minimum bloque moins), mais pas une meilleure espérance : les familles restent proches de zéro ou négatives. Diviser le spread par deux ne change presque rien. **L'obstacle vient des signaux**, pas du capital ni des coûts.
- Le hasard perd entre −0,04 et −0,09 R par trade selon le cas : c'est le coût du spread rapporté au stop.
- Sur l'or, le lot minimum bloque encore beaucoup de signaux à 1 000 €. Quelques familles sont positives (compression puis cassure +0,12 R, séance d'ouverture +0,10 R), mais l'intervalle contient zéro et le hasard fait aussi bien dans 8 à 13 % des cas, après 21 essais sur l'or : rien de solide.
