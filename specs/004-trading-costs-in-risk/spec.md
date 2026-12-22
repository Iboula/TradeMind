# Spec 004 — Spread et frais dans le risque, profil petit capital

- **Statut :** implémentée (PR 38 fusionnée)
- **Epic :** E3 — Sécuriser la chaîne d'exécution
- **Dépend de :** spec 003

## Pourquoi

Le moteur de risque calculait le lot avec la seule distance du stop : `(StopDistance / TickSize) * TickValue`. Sur un compte de 100 USD, le spread et la commission représentent une part importante de la perte réelle quand le stop est touché. Un trade jugé à 1 % pouvait donc coûter davantage. Le capital de 100 USD est une contrainte de conception : le système doit refuser un instrument que ce capital ne permet pas de trader, sans jamais augmenter le risque pour atteindre le lot minimal.

## Quoi

1. `InstrumentTradingCosts` : spread en ticks (prendre la valeur la plus large attendue) et commission aller-retour par lot, dans la devise de la valeur du tick. `InstrumentRiskSpecification.TradingCosts` est optionnel ; `null` veut dire « coûts inconnus ».
2. Risque par lot = `((StopDistance / TickSize) + SpreadTicks) * TickValue + CommissionPerQuantity`. Le lot est arrondi vers le bas, le risque réel coûts compris reste sous le budget. `PositionSizeProposal.TradingCostPerQuantityUnit` indique la part des coûts.
3. `RiskProfile.FromCapital(id, capital, 1, 3, 10)` : limites figées en montants (1 %, 3 %, 10 % du capital de départ), coûts obligatoires (`RequireTradingCosts`). Pour 100 USD : 1 USD par trade, 3 USD par jour, 10 USD de drawdown.
4. Si le lot minimal coûterait plus que le budget, le refus `QuantityBelowMinimum` dit « Insufficient capital for this instrument » avec le montant à risque et le budget. Le risque n'est jamais relevé pour atteindre le lot minimal.

## Scénarios d'acceptation

### S1 — Coûts comptés
- **Given** stop 100 ticks à 10 USD, spread 20 ticks, commission 7 USD par lot, budget 100 USD
- **Then** risque par lot 1 207 USD, lot 0,08, risque réel 96,56 USD (≤ 100)

### S2 — Sans coûts, rien ne change
- Coûts nuls : même lot qu'avant. Coûts inconnus et profil qui ne les exige pas : ancienne formule.

### S3 — Les coûts peuvent refuser un trade
- **Given** compte de 100 USD, stop de 10 ticks : 0,01 lot risque 1 USD sans coûts (accepté)
- **When** on ajoute 2 ticks de spread et 7 USD de commission
- **Then** 0,01 lot risque 1,27 USD : refus « Insufficient capital », aucun lot

### S4 — Profil 100 USD
- `FromCapital` donne 1 / 3 / 10 USD et exige les coûts. Seuils invalides ou mal ordonnés : exception.
- Sans coûts connus : refus `IncompleteInstrumentSpecification`.
- Après une perte, le budget par trade ne remonte pas (pas de logique de rattrapage).

## Hors périmètre

- Lecture automatique du spread et de la commission depuis MT5 (spec des données Python MT5).
- Swap et glissement (slippage) : à traiter avec le backtest.
- Kill switch et anti-martingale complets : spec 005.
