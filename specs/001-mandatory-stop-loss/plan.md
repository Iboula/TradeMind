# Plan 001 — Stop-loss obligatoire

## Fichiers touchés (pointe Sprint 34)

| Fichier | Changement |
| --- | --- |
| `src/TradeMind.Brokers.Application/Execution/BrokerExecutionValidator.cs` | Nouvelles règles `STOP_LOSS_REQUIRED`, `STOP_LOSS_WRONG_SIDE`, `STOP_LOSS_TOO_CLOSE`, placées après la lecture de l'instrument et avant les vérifications de capacité |
| `src/TradeMind.Brokers.Domain/BrokerContracts.cs` | Vérifier que l'instrument broker expose `MinimumStopDistance` ; l'ajouter s'il manque (l'EA le renvoie déjà) |
| `src/TradeMind.Brokers.Application/Execution/BrokerErrorMapper.cs` | Messages pour les nouveaux codes |
| `src/TradeMind.Brokers.Infrastructure/InMemory/InMemoryBrokerConnector.cs` | Accepter et stocker SL/TP ; exposer la capacité `StopLoss` |
| `src/TradeMind.Brokers.MetaTrader5.TerminalBridge.Mql5/TradeMindTerminalBridge.mq5` | Lire `stop_loss` et `take_profits[0]` dans la commande, renseigner `trade.sl`/`trade.tp`, refuser si absent |
| `src/TradeMind.Brokers.MetaTrader5.Bridge.Contracts` | Ajouter `stop_loss`/`take_profit` au protocole d'exécution (version de protocole incrémentée, avec compatibilité de lecture) |
| `docs/brokers/orders.md`, `docs/brokers/mt5-bridge/execution-safety.md` | Documenter la règle |
| `docs/adr/ADR-0023-mandatory-stop-loss.md` | Nouvelle ADR courte |

## Ordre des règles dans le validateur

1. Règles existantes jusqu'à la lecture de l'instrument (tenant, session, connecteur, mode, plan/risque).
2. **Nouveau :** `StopLoss` présent, sinon `STOP_LOSS_REQUIRED`. Cette règle est placée avant tout appel réseau, pour un rejet rapide.
3. Lecture du compte et de l'instrument (existant).
4. **Nouveau :** côté du SL par rapport au prix de référence, puis distance minimale.
5. Capacités du connecteur (existant).

Pour un ordre Market, le prix de référence est l'entrée approuvée par le moteur de risque. Sans elle, l'ordre est rejeté avec `REFERENCE_PRICE_UNAVAILABLE` : pas de validation partielle.

## Compatibilité

- Les tests existants qui soumettent des ordres sans SL (smoke test démo, tests MT5, tests in-memory) doivent être mis à jour pour fournir un SL. C'est voulu : ces tests encodent le comportement dangereux.
- Le pont garde la lecture de la version 1 du protocole pour les lectures seules (compte, positions). Une écriture en version 1 est refusée.

## Tests

- Unitaires validateur : une méthode par code de rejet, plus un cas valide pour chaque type d'ordre.
- Tests de propriétés : pour tout couple (côté, prix, SL), le validateur n'accepte que les SL du bon côté et à distance ≥ minimum.
- Bridge Host / Terminal Bridge : la commande d'exécution sans `stop_loss` est rejetée côté hôte et côté terminal (double barrière).
- EA : vérification manuelle sur compte démo, documentée dans `real-demo-order-smoke-test.md` (l'EA n'est pas compilé en CI).

## Risques

- Écart de prix entre la validation et l'envoi : pour un ordre Market, le broker peut rejeter un SL devenu trop proche. Ce rejet broker est mappé vers `STOP_LOSS_TOO_CLOSE` et n'est jamais retenté automatiquement.
