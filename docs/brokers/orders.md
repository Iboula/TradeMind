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

Le prix de référence est le prix demandé (`Limit`), le prix de déclenchement (`Stop`, `StopLimit`) ou l'entrée approuvée par le moteur de risque (`Market`). Les clôtures de position ne sont pas concernées. Le connecteur MT5 n'annonce plus la capacité `StopLoss` tant que le pont ne transmet pas le SL au terminal : l'ouverture de positions via MT5 est donc refusée jusqu'à la partie 2 de la spec 001.
