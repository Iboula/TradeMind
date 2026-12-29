# Spec 016 — Test en avant du signal Nasdaq, sans aucun ordre

## Pourquoi

Accord d'Ibrahima (29 décembre 2026, « oui pour les 2 ») : suivre en temps réel les deux signaux Nasdaq de la spec 015, sur des données que personne n'a encore vues, sans passer d'ordre.

## Pré-enregistrement

Le plan `research/forward-plan-nas100.json` est figé le 29 décembre 2026, avant que la première barre testée existe :

- **Marché** : NAS100 (symbole broker `NAS100.`), spread 100 points, commission 0.
- **Candidats figés** : `rsi2-calm` (ratio<1, rsi=10, target=1.5R) et `rsi2-pullback` (rsi=10, stop=1.5xATR, target=2R).
- **Capital** : 300 € (référence du projet), 1 % par trade via le moteur de risque, redémarrage chaque mois.
- **Période** : barres à partir du 1er janvier 2027 seulement.
- **Critère** : pour chaque candidat, hasard aussi bon dans moins de 2,5 % des cas (5 % partagés entre 2 candidats), intervalle de confiance à 95 % au-dessus de zéro, au moins 30 trades.
- **Moment du verdict** : à 100 trades ou le 31 décembre 2027, au premier des deux. Avant, la commande affiche la progression et sort avec le code 9 : regarder chaque semaine ne compte pas comme un test.

## Le filtre du lot minimum fait partie du test

À 300 €, le moteur de risque refuse tout signal dont le stop dépasse environ 32 points d'indice, car le lot minimum est de 0,1. Cela revient à ne trader que les marchés calmes. Sur la période de recherche (janvier 2025 à août 2026, réglage figé) :

| Capital | rsi2-calm | rsi2-pullback |
| --- | --- | --- |
| 300 € | 470 trades, +0,161 R, hasard aussi bon 0,5 % | 444 trades, +0,184 R, hasard aussi bon 1,0 % |
| 3 000 € simulés | 875 trades, +0,018 R, hasard aussi bon 27,9 % | 988 trades, +0,019 R, hasard aussi bon 26,4 % |

Sans ce filtre, le signal n'a pas d'avantage. Le test en avant se fait donc à 300 €, filtre compris. Ces chiffres « réglage figé » incluent la période qui a servi à choisir les réglages.

## Commande

```
trademind-backtest forward --bars NAS100_M1_....manifest.json --spec NAS100_spec.json \
  --plan research/forward-plan-nas100.json --strategy rsi2-calm --variant "ratio<1, rsi=10, target=1.5R"
```

- La commande refuse un plan dont le départ n'est pas postérieur à la date d'enregistrement, ainsi qu'un réglage non enregistré, `--capital` et `--spread`.
- Elle ne passe aucun ordre : elle relit un export MT5 vérifié.
- Export : `scripts/export-nas100-forward.ps1` sur le PC d'Ibrahima, une fois par semaine.

## Incident du 29 décembre 2026

En essayant la commande avec un plan de test qui partait de mars 2025, avant d'ajouter la règle « départ après l'enregistrement », `rsi2-calm` a été lancé une fois à 3 000 € simulés jusqu'au 28 décembre 2026. Ce run a donc lu la période réservée du NAS100 (septembre à décembre 2026). Résultat : NOEDGE, +0,02 R. La période réservée n'est donc plus neuve pour `rsi2-calm` sur NAS100. Cela ne touche pas ce test en avant, qui ne lit que 2027. La règle ajoutée empêche que cela se reproduise.
