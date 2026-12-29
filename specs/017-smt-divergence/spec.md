# Spec 017 — Divergence SMT (ICT) entre deux marchés liés

## Pourquoi

Ibrahima (29 décembre 2026) : Claude, branché sur TradingView, lui avait donné d'« excellents » signaux SMT d'ICT sur l'or. Il n'a pas gardé les règles exactes. Nous testons une version simple et classique, avec tous les signaux, perdants compris, et les coûts.

## Règle (famille `smt-divergence`)

Sur des barres de 15 minutes, pour le marché tradé A et le marché de référence B :

1. **Divergence** : dans les `window` dernières barres, A dépasse le plus haut (ou le plus bas) des `lookback` barres précédentes, et B ne le fait pas.
2. **Confirmation** : la barre qui vient de clore ramène A sous ce plus haut et sous le plus bas de la barre précédente (ou l'inverse pour un achat). La cassure a échoué.
3. **Ordre simulé** : vente (ou achat) à la clôture. Stop derrière l'extrême de la cassure, plus 0,1 ATR. Objectif à 1,5, 2 ou 3 R.

Grille : `lookback` 20 ou 40, `window` 2 ou 4, objectif 1,5, 2 ou 3 R, soit 12 réglages. Walk-forward : 6 mois de réglage, 2 mois de test.

Précautions :
- B est agrégé sur les mêmes barres de 15 minutes, à la minute près. Une barre sans données de B ne donne aucun signal.
- Seules des barres closes sont lues. Le contrôle anti-futur passe sur les 12 réglages.
- La période réservée (dès le 1er septembre 2026) n'est pas lue, et le registre reste vide.

## Résultat (juillet 2025 – août 2026, hors échantillon)

| Marché tradé | Référence | Capital | Signaux | Refusés (lot) | Trades | Net | Moyenne | Hasard aussi bon | Verdict |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Or | EURUSD | 300 € | 855 | 843 | 7 | −18,50 € | −1,07 R | — | trop peu de trades |
| Or | EURUSD | 1 000 € (diagnostic) | 917 | 689 | 224 | −193,76 € | −0,14 R | 77,6 % | NOEDGE |
| Or | EURUSD | 30 000 € (diagnostic) | 584 | 153 | 429 | −1 523,12 € | −0,04 R | 54,7 % | NOEDGE |
| Nasdaq 100 | S&P 500 | 300 € | 387 | 303 | 78 | −33,10 € | −0,17 R | 78,1 % | NOEDGE |
| S&P 500 | Nasdaq 100 | 300 € | 273 | 19 | 254 | +32,90 € | +0,04 R | 14,9 % | NOEDGE |
| EURUSD | GBPUSD | 300 € | 363 | 12 | 350 | −8,82 € | −0,02 R | 0,5 % (mais perte nette) | NOEDGE |
| GBPUSD | EURUSD | 300 € | 497 | 106 | 389 | −136,79 € | −0,24 R | 44,8 % | NOEDGE |

La divergence SMT, dans cette version, ne bat le hasard sur aucune paire. Sur l'or, même sans la contrainte du lot minimum (30 000 € simulés), elle perd 0,04 R par trade. Les diagnostics à 1 000 et 30 000 € ne changent pas le capital du projet, qui reste à 300 €.

## Limites

- Ce n'est pas forcément la méthode qu'Ibrahima a vue : pas de killzones, pas de FVG, pas d'unité de temps supérieure. Une autre version reste testable si ses règles sont retrouvées, comme nouvelle famille, inscrite et jugée de la même façon.
- L'or n'a été comparé qu'à EURUSD. L'argent (XAGUSD), le partenaire habituel de l'or en SMT, manque dans les exports.

Sur EURUSD contre GBPUSD, le hasard fait pire dans 99,5 % des cas, car sur le forex des entrées au hasard perdent beaucoup à cause du spread. Mais la stratégie perd quand même de l'argent (−8,82 €), donc pas d'avantage.
