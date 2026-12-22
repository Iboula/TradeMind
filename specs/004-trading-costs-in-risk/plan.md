# Plan 004 — Spread et frais dans le risque

1. Domaine (`RiskTypes.cs`) : `InstrumentTradingCosts`, paramètre optionnel `tradingCosts` de `InstrumentRiskSpecification`, `RiskProfile.RequireTradingCosts` et `RiskProfile.FromCapital`, `PositionSizeProposal.TradingCostPerQuantityUnit`.
2. Application : `DefaultPositionSizingPolicy` ajoute les coûts au risque par lot, refuse sans coûts si le profil les exige, et explique le refus pour capital insuffisant. `RiskEngine.ApplyReduction` conserve la part des coûts.
3. Tests : `TradingCostSizingTests` (15 tests). Les tests existants ne changent pas : tous les paramètres ajoutés sont optionnels.
4. Docs : ADR-0026, README du moteur de risque.
