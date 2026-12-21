# Spec 001 — Stop-loss obligatoire

- **Statut :** partie 1 (validateur .NET) implémentée ; partie 2 (protocole du pont et EA MQL5) à venir
- **Epic :** E3 — Sécuriser la chaîne d'exécution
- **Story :** US-3.1
- **Exigences :** FR-06, FR-09, NFR-05
- **ADR :** [ADR-0023](../../docs/adr/ADR-0023-mandatory-stop-loss.md)

## Pourquoi

L'audit du 21 décembre 2026 montre deux points :

1. `BrokerExecutionValidator` accepte une requête d'ordre sans `StopLoss`. La seule vérification concerne la capacité du connecteur, quand un SL est fourni (ligne 70).
2. L'EA MQL5 `TradeMindTerminalBridge.mq5` envoie l'ordre démo sans SL ni TP (`SubmitDemoMarketOrder`, lignes 139 à 148).

Avec 100 USD de capital, un seul ordre sans protection peut consommer une part importante du compte. Le moteur de risque calcule un lot à partir d'une distance de stop. Si ce stop n'est pas transmis au broker, le calcul n'a plus de valeur.

## Quoi

Tout ordre qui **ouvre** une position doit porter un stop-loss, transmis au broker dans la même requête que l'ordre.

Les clôtures (`BrokerPositionCloseRequest`) ne sont pas concernées.

## Scénarios d'acceptation

### S1 — Ordre sans SL rejeté
- **Given** une `BrokerOrderRequest` de type Market, Limit, Stop ou StopLimit avec `StopLoss = null`
- **When** elle passe par `BrokerExecutionValidator`
- **Then** elle est rejetée avec le code `STOP_LOSS_REQUIRED` et la catégorie `Validation`
- **And** aucun appel n'est fait au connecteur
- **And** le rejet est audité, comme les autres rejets du validateur

Cela vaut dans tous les modes (`Simulation`, `Demo`, `Live`). Aucune option de configuration ne permet de désactiver la règle.

### S2 — SL du mauvais côté rejeté
- **Given** un achat avec `StopLoss >= prix de référence` (ou une vente avec `StopLoss <= prix de référence`)
- **When** l'ordre est validé
- **Then** il est rejeté avec `STOP_LOSS_WRONG_SIDE`

Prix de référence : `RequestedPrice` pour les ordres Limit, `StopPrice` pour les ordres Stop et StopLimit. Pour un ordre Market, c'est l'entrée approuvée par le moteur de risque (`RiskAssessmentResult.StopDistance.Entry`), car l'abstraction broker n'expose pas encore de cotation. Sans entrée approuvée, l'ordre est rejeté avec `REFERENCE_PRICE_UNAVAILABLE`. Le passage à la cotation courante viendra avec l'adaptateur Python (epic E4).

### S3 — SL trop proche rejeté
- **Given** un SL plus proche du prix de référence que `MinimumStopDistance` de l'instrument broker
- **When** l'ordre est validé
- **Then** il est rejeté avec `STOP_LOSS_TOO_CLOSE`
- **And** le SL n'est jamais déplacé automatiquement

### S4 — Connecteur sans capacité SL
- **Given** un connecteur dont les capacités n'incluent pas `StopLoss`
- **When** un ordre d'ouverture est validé
- **Then** il est rejeté avec `STOP_LOSS_UNSUPPORTED` (catégorie `UnsupportedCapability`).
- Le connecteur MT5 n'annonce plus `StopLoss`/`TakeProfit` tant que la partie 2 n'est pas livrée. L'ouverture de positions via MT5 est donc refusée entre les deux parties (blocage sûr).

### S5 — SL transmis au broker (partie 2)
- **Given** un ordre valide avec SL et TP
- **When** il est soumis par le connecteur MT5 (pont EA aujourd'hui, adaptateur Python plus tard)
- **Then** la requête broker contient `sl` et `tp` (`MqlTradeRequest.sl/tp` côté EA, `request["sl"]/["tp"]` côté paquet Python `MetaTrader5`)
- **And** si le broker renvoie la position sans SL, la position est mise en quarantaine et une alerte est journalisée. Aucune clôture automatique n'est faite (règle existante de l'ADR-0022).

## Hors périmètre

- La comparaison entre le SL de l'ordre et celui du plan approuvé relève de la spec 002.
- L'adaptateur Python MT5 sera construit dans l'epic E4. Cette spec fixe seulement le contrat qu'il devra respecter (S5).
- Stops suiveurs, break-even : plus tard.

## Questions ouvertes

- Aucune bloquante. Le mode de remplissage (`IOC` en dur aujourd'hui) est traité dans l'epic E4 avec les specs réelles du compte Vantage.
