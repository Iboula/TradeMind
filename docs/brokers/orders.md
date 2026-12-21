# Orders

Les types supportés sont `Market`, `Limit`, `Stop` et `StopLimit`, avec les côtés `Buy` et `Sell`. Les statuts suivent le cycle neutre de création, validation, soumission, acceptation, remplissage, annulation ou rejet.

```mermaid
stateDiagram-v2
    [*] --> Created
    Created --> Validated
    Validated --> Submitted
    Submitted --> Accepted
    Accepted --> PartiallyFilled
    PartiallyFilled --> Filled
    Accepted --> CancelRequested
    CancelRequested --> Cancelled
    Submitted --> Rejected
    Accepted --> Expired
```

Le connecteur in-memory remplit immédiatement les ordres Market à un prix déterministe issu de la spécification de l’instrument. Les ordres Limit et Stop restent acceptés sans inventer de fill.

## Stop-loss obligatoire

Depuis l'[ADR-0023](../adr/ADR-0023-mandatory-stop-loss.md), tout ordre d'ouverture doit porter un stop-loss, quel que soit le mode. Le validateur rejette :

| Code | Cause |
| --- | --- |
| `STOP_LOSS_REQUIRED` | Aucun stop-loss, vérifié avant tout appel réseau |
| `REFERENCE_PRICE_UNAVAILABLE` | Ordre `Market` sans prix d'entrée approuvé par le moteur de risque |
| `STOP_LOSS_WRONG_SIDE` | Stop-loss du mauvais côté du prix de référence |
| `STOP_LOSS_TOO_CLOSE` | Stop-loss plus proche que `MinimumStopDistance` de l'instrument |
| `STOP_LOSS_UNSUPPORTED` | Connecteur sans capacité `StopLoss` |

Le prix de référence est le prix demandé (`Limit`), le prix de déclenchement (`Stop`, `StopLimit`) ou l'entrée approuvée par le moteur de risque (`Market`). Les clôtures de position ne sont pas concernées. Depuis la partie 2 de la spec 001, le pont MT5 transmet le SL et le TP au terminal (EA 2.1).

## Conformité à l'approbation de risque

Depuis l'[ADR-0024](../adr/ADR-0024-order-matches-risk-approval.md), quand `RequireTradingPlanAndRiskApproval` est actif, l'ordre ne peut porter que ce que le moteur de risque a approuvé, ou moins :

| Code | Cause |
| --- | --- |
| `PLAN_MISMATCH` | L'ordre ne référence pas le plan fourni, ou son instrument ou son sens diffère (le champ est nommé) |
| `RISK_APPROVAL_MISMATCH` | L'ordre référence une autre évaluation, ou l'évaluation appartient à un autre plan |
| `RISK_APPROVAL_EXPIRED` | L'évaluation date de `RiskApprovalTtlSeconds` ou plus (60 s par défaut) |
| `RISK_APPROVAL_INCOMPLETE` | L'évaluation n'a ni quantité ni stop approuvés |
| `QUANTITY_EXCEEDS_RISK_APPROVAL` | Quantité supérieure à `PositionSize.FinalQuantity` |
| `STOP_LOSS_MISMATCH` | Stop-loss plus éloigné que le stop approuvé ; un stop plus serré est accepté |
