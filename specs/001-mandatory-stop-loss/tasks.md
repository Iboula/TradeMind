# Tâches 001 — Stop-loss obligatoire

Chaque tâche suit le cycle test d'abord : test rouge, code, test vert.

- [x] T1 — Écrire les tests de rejet `STOP_LOSS_REQUIRED` pour les 4 types d'ordre (Simulation, Demo, Live)
- [x] T2 — Implémenter la règle dans `BrokerExecutionValidator`, avant les appels réseau
- [x] T3 — `MinimumStopDistance` existe déjà sur l'instrument broker neutre et il est mappé depuis le pont MT5
- [x] T4 — Tests puis règles `STOP_LOSS_WRONG_SIDE` et `STOP_LOSS_TOO_CLOSE`, plus `REFERENCE_PRICE_UNAVAILABLE` pour un ordre Market sans entrée approuvée
- [x] T5 — Tests de propriétés sur (côté, prix, SL, distance minimale)
- [x] T6 — `InMemoryBrokerConnector` annonce déjà `StopLoss` ; retrait de cette capacité côté MT5 tant que le pont ne la transmet pas
- [x] T7 — Protocole du pont : champs `stop_loss`/`take_profit` ; la version de l'EA est signalée par la capacité `demo.market.write.stops` et un EA plus ancien est refusé (`STOP_LOSS_UNSUPPORTED`) ; tests MT5, Host et TerminalBridge
- [x] T8 — EA MQL5 (v2.1) : `trade.sl`/`trade.tp`, refus si absent ; mise à jour de la procédure de smoke test démo
- [x] T9 — Mettre à jour les tests existants qui envoyaient des ordres sans SL
- [x] T10 — Le rejet broker « stops invalides » reste `INVALID_STOPS` (catégorie `InvalidStops`), jamais réessayé ; `STOP_LOSS_TOO_CLOSE` reste la règle de pré-validation
- [x] T11 — ADR-0023 et mise à jour de la documentation broker et MT5
- [ ] T12 — CI verte, revue, puis validation par Ibrahima avant la fusion

Partie 1 : T1 à T6, T9 et T11. Partie 2 : T7, T8 et T10.
