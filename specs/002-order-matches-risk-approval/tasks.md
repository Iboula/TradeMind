# Tâches 002 — L'ordre envoyé correspond à l'approbation de risque

- [x] T1 — Définir `RiskApproval` (record), `IRiskApprovalReader`, `IRiskApprovalWriter`, et la sérialisation canonique avec SHA-256
- [x] T2 — `InMemoryRiskApprovalStore`, avec ses tests unitaires
- [x] T3 — Tests du validateur pour tous les codes (`RiskApprovalMatchTests`)
- [x] T4 — Vérification dans `BrokerExecutionValidator`, sur l'approbation relue depuis le stockage
- [x] T5 — Consommation à usage unique dans `BrokerExecutionService`, dans la transaction d'idempotence, sous le verrou consultatif
- [x] T6 — Entité, configuration et migration EF Core `risk_approvals` ; tests Testcontainers, y compris la concurrence
- [~] T7 — `IRiskApprovalRegistrar` est prêt ; aucun pipeline ne produit encore plan + risque de bout en bout : il sera appelé par l'orchestrateur de la spec 003
- [x] T8 — API : la commande est validée à partir des identifiants de l'ordre ; les objets `null` ne comptent plus
- [x] T9 — Les paramètres `TradingPlan`/`RiskAssessment` de la commande sont ignorés quand l'approbation est exigée (documenté dans l'ADR-0024)
- [x] T10 — Audit enrichi (quantités, SL, empreinte)
- [x] T11 — ADR-0024 et `docs/brokers/orders.md`
- [ ] T12 — CI verte, revue, puis validation par Ibrahima avant la fusion

Partie 1 : règles de conformité dans le validateur. Partie 2 : stockage, relecture, usage unique et audit.
Le compte broker n'est pas comparé : le plan de trading n'en porte pas encore.
