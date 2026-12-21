# Plan 002 — L'ordre envoyé correspond à l'approbation de risque

## Conception

### Nouveau stockage : `risk_approvals`

Ce stockage vit dans le module Brokers.Infrastructure, à côté de l'idempotence et de l'audit existants. Il passe par une migration EF Core.

| Colonne | Rôle |
| --- | --- |
| `risk_assessment_id` (PK) | Identifiant de l'évaluation |
| `trading_plan_id` | Plan associé |
| `tenant_id`, `execution_session_id` | Portée, cohérente avec le reste du schéma |
| `instrument`, `side`, `account_id` | Champs comparés à l'ordre |
| `approved_quantity` (`numeric`) | `PositionSize.FinalQuantity` |
| `approved_stop`, `approved_entry` (`numeric`) | Prix approuvés |
| `content_sha256` | Empreinte du JSON canonique de l'évaluation et du plan (même technique que `CanonicalMarketSnapshotSerializer`) |
| `payload` (`jsonb`) | Évaluation et plan complets, pour l'audit et le rejeu |
| `created_at_utc`, `expires_at_utc` | Durée de validité |
| `consumed_by_execution_id`, `consumed_at_utc` | Usage unique ; mise à jour conditionnelle `WHERE consumed_by_execution_id IS NULL` |

### Écriture

`IRiskApprovalWriter` est appelé là où le pipeline produit un plan `ExecutableCandidate` avec une évaluation `Approved` ou `Reduced`. Le moteur de risque reste pur : l'écriture se fait dans la couche application qui orchestre, pas dans `AI.RiskEngine`.

### Lecture et vérification

`IRiskApprovalReader` est injecté dans `BrokerExecutionValidator`. Le bloc `RequireTradingPlanAndRiskApproval` devient :

1. Charger l'approbation par `RiskAssessmentId`. Absente : `RISK_APPROVAL_NOT_FOUND`.
2. Recalculer l'empreinte du `payload`. Différente : `RISK_APPROVAL_TAMPERED`.
3. Comparer plan, tenant et session : `RISK_APPROVAL_MISMATCH`.
4. Comparer l'expiration à `IBrokerClock` : `RISK_APPROVAL_EXPIRED`.
5. Comparer sens, instrument et compte : `PLAN_MISMATCH`.
6. Quantité ≤ quantité approuvée : sinon `QUANTITY_EXCEEDS_RISK_APPROVAL`.
7. SL au moins aussi serré que le stop approuvé : sinon `STOP_LOSS_MISMATCH`.

La consommation (usage unique) se fait dans `BrokerExecutionService`, dans la même transaction que la réservation d'idempotence, **avant** l'appel au connecteur. Le verrou consultatif existant par (tenant, broker, compte, instrument) empêche deux consommations concurrentes.

Les paramètres `TradingPlan` et `RiskAssessment` de `BrokerOrderExecutionCommand` sont retirés à terme. Dans un premier temps, ils sont ignorés quand un lecteur est configuré, et le validateur journalise un avertissement s'ils sont fournis.

### Mode sans PostgreSQL

Un `InMemoryRiskApprovalStore` est fourni pour les tests et le mode local. Comme les autres stockages en mémoire du module, il est documenté comme non durable.

## Fichiers touchés

- `src/TradeMind.Brokers.Application/Abstractions/IRiskApprovalReader.cs`, `IRiskApprovalWriter.cs` (nouveaux)
- `src/TradeMind.Brokers.Application/Execution/BrokerExecutionValidator.cs`, `BrokerExecutionService.cs`, `BrokerExecutionContracts.cs`
- `src/TradeMind.Brokers.Infrastructure/Persistence/*` (entité, configuration, migration)
- `src/TradeMind.Api/Application/BrokerApiApplication.cs` (ne plus passer `null`, s'appuyer sur les identifiants)
- `docs/brokers/execution-safety`, nouvelle `ADR-0024-persisted-single-use-risk-approvals.md`

## Tests

- Unitaires : un test par code de rejet, et les cas limites (quantité égale, SL égal, expiration à la seconde près).
- Intégration PostgreSQL (Testcontainers) : migration, empreinte, consommation concurrente de deux ordres sur la même approbation, où un seul doit gagner.
- API : un ordre via `/broker-orders` avec des identifiants valides passe en mode Simulation, de bout en bout.
