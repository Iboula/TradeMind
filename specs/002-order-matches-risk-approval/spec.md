# Spec 002 — L'ordre envoyé correspond à l'approbation de risque

- **Statut :** partie 1 (S1, S2, S3, S6 dans le validateur) implémentée ; partie 2 (persistance, usage unique, audit : S4, S5, S7) à venir
- **Epic :** E3 — Sécuriser la chaîne d'exécution
- **Stories :** US-3.2, US-3.3
- **Exigences :** FR-09, FR-10, NFR-03
- **Dépend de :** spec 001 (SL toujours présent)

## Pourquoi

L'audit du 21 décembre 2026 a relevé trois faiblesses dans `BrokerExecutionValidator` :

1. Il vérifie que l'évaluation de risque est `Approved` ou `Reduced`, mais **ne compare pas** `request.Quantity` à `RiskAssessmentResult.PositionSize.FinalQuantity`. Un ordre peut donc demander plus que le lot approuvé.
2. Il ne compare pas le SL de l'ordre au stop de l'évaluation (`StopDistance` et le stop du plan).
3. Le plan et l'évaluation sont des objets passés en mémoire par l'appelant (`BrokerOrderExecutionCommand`). Ils ne sont jamais relus depuis une source de confiance. L'API passe `null` (`BrokerApiApplication.cs`, ligne 63), si bien que tout ordre via l'API est rejeté.

Le résultat : la règle « l'IA ne contourne jamais le moteur de risque » n'est pas garantie par construction.

## Quoi

1. Toute évaluation de risque approuvée et tout plan exécutable sont **persistés** au moment où ils sont produits, avec une empreinte de contenu.
2. Le validateur d'exécution **relit** le plan et l'évaluation par identifiant, vérifie leur intégrité, puis exige que l'ordre soit conforme à ce qui a été approuvé.
3. Une approbation sert **une seule fois**.

## Scénarios d'acceptation

### S1 — Quantité supérieure au lot approuvé
- **Given** une évaluation approuvée avec `FinalQuantity = 0,01`
- **When** l'ordre demande `0,02`
- **Then** rejet avec `QUANTITY_EXCEEDS_RISK_APPROVAL`
- Une quantité inférieure ou égale, alignée sur le pas de volume, est acceptée.

### S2 — SL plus éloigné que celui approuvé
- **Given** une évaluation dont le stop est à 2 340,00 pour un achat
- **When** l'ordre porte un SL à 2 335,00 (plus de risque)
- **Then** rejet avec `STOP_LOSS_MISMATCH`
- Un SL plus serré est accepté, tant qu'il reste conforme à la spec 001 (distance minimale). Il réduit le risque.

### S3 — Sens, instrument ou compte différent
- **Given** un ordre dont le sens, l'instrument ou le compte diffère du plan
- **Then** rejet avec `PLAN_MISMATCH`, avec le champ en cause dans le détail

### S4 — Identifiants relus depuis le stockage
- **Given** un ordre soumis via l'API avec `TradingPlanId` et `RiskAssessmentId`
- **When** il est validé
- **Then** le validateur charge les deux depuis PostgreSQL et ignore tout objet fourni par l'appelant
- **And** un identifiant inconnu donne `RISK_APPROVAL_NOT_FOUND`, une évaluation d'un autre plan `RISK_APPROVAL_MISMATCH`, une évaluation expirée `RISK_APPROVAL_EXPIRED`, et une empreinte qui ne correspond plus au contenu `RISK_APPROVAL_TAMPERED`
- Chaque cas est testé.

### S5 — Approbation à usage unique
- **Given** une évaluation déjà consommée par un ordre accepté
- **When** un second ordre la référence avec une autre clé d'idempotence
- **Then** rejet avec `RISK_APPROVAL_ALREADY_USED`
- Un rejeu avec la **même** clé d'idempotence renvoie le résultat d'origine (comportement d'idempotence existant).

### S6 — Durée de validité
- **Given** une évaluation créée il y a plus de `RiskApprovalTtl` (60 secondes par défaut pour le scalping, configurable)
- **Then** rejet avec `RISK_APPROVAL_EXPIRED`. Le marché a pu bouger depuis l'évaluation.

### S7 — Audit
- Chaque acceptation ou rejet journalise : identifiants plan et évaluation, empreinte, quantité approuvée et demandée, SL approuvé et demandé, code de décision.

## Hors périmètre

- Le contrat neutre `TradeProposal` (spec 003) changera la source des évaluations, pas ce mécanisme de vérification.
- L'intégration des coûts dans le lot (spec 004).

## Questions ouvertes

- Durée de validité par défaut : 60 secondes conviennent-elles pour du M1 ? (proposition : oui, ajustable)
