# Spec 012 — Nouvelles données pour le Bitcoin : contrats perpétuels et annonces économiques

## Pourquoi

Les sept familles des specs 010 et 011 n'utilisaient que le prix et l'heure, et aucune ne bat le hasard. Décision d'Ibrahima (29 décembre 2026, carte « Chercher de nouvelles données ») : essayer des données d'une autre nature, gratuites, avec les mêmes tests et les mêmes règles de risque, sans rien trader en réel.

## Sources retenues

| Source | Contenu | Historique | Heure de disponibilité utilisée | Conditions |
|---|---|---|---|---|
| Binance Vision, `futures/um/monthly/fundingRate/BTCUSDT` | taux de financement réglé toutes les 8 h | janv. 2025 à nov. 2026 (déc. publié début janvier) | heure du règlement (`calc_time`) | CC BY-NC-SA 4.0 et usage personnel autorisé (Vision Dataset Terms v1.1, 21 déc. 2026) ; données non versionnées dans le dépôt |
| Binance Vision, `futures/um/daily/metrics/BTCUSDT` | positions ouvertes, ratio de comptes acheteurs/vendeurs, toutes les 5 min | janv. 2025 au 28 déc. 2026 | horodatage + 10 min (délai de publication prudent) | idem |
| BLS et Réserve fédérale | dates du CPI, du rapport sur l'emploi (8 h 30, heure de New York) et des communiqués du FOMC (14 h) | 2025-2026, 61 annonces, dont les dates déplacées par la fermeture de 2025 | heure officielle de publication | données publiques ; fichier `research/data/us-macro-events-2025-2026.csv` |

Accès : `data.binance.vision` a été ajouté au réseau de l'environnement avec l'accord d'Ibrahima ; aucun compte, aucune clé. Les données Binance restent dans un dossier local (`--binance <dossier>` avec `fr/` et `m/`), jamais dans le dépôt. L'accès au site de données n'a pas de restriction géographique écrite ; trader sur Binance depuis le Québec est une autre question, hors sujet ici (le projet reste sur MT5).

## Quoi

- `TimedSeries` : chaque valeur externe est indexée par l'heure où elle devient connue, convertie en heure serveur. Une stratégie ne peut lire que ce qui était connu à la clôture de sa barre de décision. Le contrôle anti-données futures des barres ne voit pas les données externes : c'est cette indexation qui les protège.
- Sortie à l'heure (`MaxHoldingSeconds` du signal) : la position est fermée à l'ouverture de la première minute après le délai, au bid pour un achat et à l'ask pour une vente.
- Six familles, testées en walk-forward (6 mois / 2 mois) sur janvier 2025 à août 2026, à 300 € :
  - financement extrême, à contre-courant (z-score sur 90 règlements) ;
  - chute des positions ouvertes en une heure avec un fort mouvement (liquidations), à contre-courant ;
  - foule des petits comptes (ratio acheteurs/vendeurs), à contre-courant ;
  - réaction aux annonces (toutes ou CPI seul ; suivre ou prendre le contre-pied ; sortie après 60 min ou au stop/objectif) ;
  - élan de la journée : la première demi-heure ou heure du jour UTC donne le sens de la dernière, sortie à minuit UTC (hypothèse de la littérature, notée avant le test).

## Résultat (mois de test juillet 2025 à août 2026)

| Famille | Trades testés | Net | Espérance (intervalle 95 %) | Hasard aussi bon | Verdict |
|---|---|---|---|---|---|
| Financement à contre-courant | 58 | −18,61 € | −0,13 R [−0,41 ; +0,16] | 67 % | NOEDGE |
| Chute des positions ouvertes | 41 | −17,58 € | −0,18 R [−0,46 ; +0,10] | 87 % | NOEDGE |
| Foule des petits comptes | 48 | −38,31 € | −0,31 R [−0,62 ; +0,03] | 96 % | NOEDGE |
| Réaction aux annonces | 20 | −15,32 € | −0,32 R [−0,86 ; +0,23] | 76 % | INCONCLUSIVE |
| Élan de la journée | 96 | −5,02 € | −0,02 R [−0,14 ; +0,12] | 29 % | NOEDGE |

Aucune famille ne passe ; la période réservée n'a pas été utilisée. Les annonces ne donnent qu'une vingtaine de trades en 14 mois : même un vrai effet ne pourrait pas être démontré avec si peu. L'élan de la journée est bridé par le capital : avec un stop de 2 ATR, la plupart des jours sont refusés par le moteur de risque (lot minimum).

## Scénarios d'acceptation

- **S1** Une série ne donne que les valeurs connues à l'heure demandée.
- **S2** Les lecteurs convertissent l'UTC en heure serveur (UTC+2 l'hiver, UTC+3 l'été) et retardent les métriques de 10 min.
- **S3** La sortie à l'heure ferme à l'ouverture de la première minute après le délai.
- **S4** La stratégie d'annonce n'agit que sur la barre qui s'ouvre à la publication, et peut se limiter au CPI.
