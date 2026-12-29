# Spec 018 — Configuration ICT d'Ibrahima : liquidité, injection, order block, Fibonacci

## Pourquoi

Ibrahima (29 décembre 2026) a décrit sa méthode sur l'or : « Liquidité, OB, injection bancaire, fibo, trameline, tendance, previous high, asian low, price action ». Les règles ci-dessous ont été figées avant de regarder les résultats. La trameline est laissée de côté, car elle est trop subjective pour être codée.

## Règle (famille `ict-liquidity`, barres de 15 minutes)

1. **Tendance** : pour une vente, la clôture est sous la moyenne des clôtures des 50 dernières heures (l'unité supérieure). Pour un achat, elle est au-dessus.
2. **Prise de liquidité** : premier dépassement du jour du plus haut de la veille ou du plus haut de la séance asiatique (20:00–00:00 New York), ou des plus bas correspondants. Le jour serveur commence à 17:00 New York.
3. **Injection bancaire** : dans les 8 ou 16 barres qui suivent, une barre forte en sens inverse (corps d'au moins 1 ou 1,5 ATR) clôture au-delà de la structure des 6 barres d'avant la prise.
4. **Entrée** : retour dans la zone Fibonacci 61,8–78,6 % de la jambe, qui doit recouper l'order block (dernière bougie de sens opposé avant l'injection). Le retour doit avoir lieu dans les 8 ou 16 barres, sans repasser l'extrême.
5. **Stop** derrière l'extrême de la prise, plus 0,1 ATR. **Objectif** sur la liquidité opposée (plus bas de la veille ou de l'Asie, au moins 1 R) ou à 2 R.

La grille compte 8 réglages. Seules des barres closes sont lues. Le contrôle anti-futur passe sur les 8 réglages, et la période réservée n'est pas lue.

## Résultat

**La configuration est trop rare pour être jugée.** Sur l'or, elle ne donne que 5 signaux en 20 mois (janvier 2025 – août 2026). Le walk-forward (juillet 2025 – août 2026) ne donne que 0 à 8 trades par marché : INCONCLUSIVE partout. Sur l’or : 1 signal, refusé à 300 €, perdant à 1 000 et à 30 000 €.

Diagnostic avec le réglage de base figé (injection ≥ 1 ATR, 16 barres, objectif sur la liquidité opposée), janvier 2025 – août 2026 :

| Marché | Capital | Signaux | Refusés (lot) | Trades | Moyenne | Gagnants |
| --- | --- | --- | --- | --- | --- | --- |
| Or | 300 € | 5 | 5 | 0 | — | — |
| Or | 30 000 € (diagnostic) | 5 | 0 | 5 | −0,43 R | 20 % |
| Bitcoin | 30 000 € (diagnostic) | 9 | 0 | 9 | −0,73 R | 11 % |
| Nasdaq 100 | 30 000 € (diagnostic) | 8 | 0 | 8 | +0,58 R | 50 % |
| S&P 500 | 300 € | 11 | 1 | 10 | +0,06 R | 30 % |
| EURUSD | 300 € | 15 | 0 | 15 | −0,31 R | 33 % |
| GBPUSD | 300 € | 12 | 0 | 12 | −1,00 R | 0 % |
| USDJPY | 300 € | 3 | 0 | 3 | −1,02 R | 0 % |
| **Les 7 marchés réunis** | | | | **62** | **−0,37 R** | **24 %** |

Réunis, les 7 marchés perdent en moyenne 0,37 R par trade sur 62 trades. Aucun signe d'avantage. Le +0,58 R du Nasdaq repose sur 8 trades seulement, ce qui ne permet pas de conclure.

## Limites

- Les règles sont une traduction à partir de mots-clés. Si Ibrahima corrige une règle, ce sera une nouvelle famille, inscrite et jugée de la même façon.
- Un trader ICT entre souvent sur 1 à 5 minutes. Un essai à 5 minutes ne donnait pas plus de signaux sur l'or (2 au premier semestre 2025, contre 3 à 15 minutes).
