# Plan 005 — partie 1

1. `KillSwitchKey.ForOrder` liste les clés d'un ordre ; la portée instrument est normalisée en majuscules.
2. `BrokerExecutionValidator` reçoit `IKillSwitchStore` (déjà enregistré en DI : mémoire par défaut, PostgreSQL en infrastructure) et vérifie les interrupteurs pour tous les modes, juste après les contrôles de mode et avant la relecture de l'approbation de risque.
3. Moteur de risque : `TradingHistoryContext`, options de discipline du profil, codes `TradingHistoryRequired`, `PositionAlreadyOpen`, `ConsecutiveLossLimitReached` (ajoutés en fin d'énumération), règle dans `DefaultRiskEligibilityPolicy`, plafond anti-martingale dans `RiskBudgetCalculator`.
4. `ToRiskAssessmentRequest(…, tradingHistory)` transmet l'historique.
5. Tests : `TradingDisciplineTests` (14), tests kill switch dans `StopLossValidationTests` (9). Les validateurs des tests existants reçoivent un kill switch vide.
6. Docs : ADR-0027, kill-switch.md, README du moteur de risque.
