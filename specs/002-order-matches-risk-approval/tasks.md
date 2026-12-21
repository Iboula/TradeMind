# Tâches 002 — L'ordre envoyé correspond à l'approbation de risque

- [ ] T1 — Définir `RiskApproval` (record), `IRiskApprovalReader`, `IRiskApprovalWriter`, et la sérialisation canonique avec SHA-256
- [ ] T2 — `InMemoryRiskApprovalStore`, avec ses tests unitaires
- [~] T3 — Tests du validateur : faits pour S1, S2, S3 et S6 (`RiskApprovalMatchTests`) ; S4 et S5 en partie 2
- [~] T4 — Vérification dans `BrokerExecutionValidator` : quantité, SL, sens, instrument, identifiants, TTL (`RiskApprovalTtlSeconds`) ; relecture depuis le stockage en partie 2
- [ ] T5 — Consommation à usage unique dans `BrokerExecutionService`, dans la transaction d'idempotence, sous le verrou consultatif
- [ ] T6 — Entité, configuration et migration EF Core `risk_approvals` ; tests Testcontainers, y compris la concurrence
- [ ] T7 — Brancher `IRiskApprovalWriter` à la sortie du pipeline (plan exécutable + risque approuvé)
- [ ] T8 — API : construire la commande à partir des identifiants, supprimer le `null` ; test de bout en bout en Simulation
- [ ] T9 — Marquer comme obsolètes les paramètres `TradingPlan`/`RiskAssessment` de la commande ; avertissement s'ils sont fournis
- [ ] T10 — Audit enrichi (quantités, SL, empreinte)
- [~] T11 — ADR-0024 et `docs/brokers/orders.md` pour la partie 1
- [ ] T12 — CI verte, revue, puis validation par Ibrahima avant la fusion

Partie 1 : règles de conformité dans le validateur, sur les objets fournis par l'appelant (T3, T4, T11 en partie). Partie 2 : T1, T2, T5 à T10, puis la relecture depuis PostgreSQL.
Le compte broker n'est pas comparé : le plan de trading n'en porte pas encore.
