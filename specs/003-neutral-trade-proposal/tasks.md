# Tâches 003 — TradeProposal neutre

- [x] T1 — Contrat `TradeProposal`, `TradeProposalTarget`, énumérations source, sens, statut
- [x] T2 — Adaptateur décision → proposition (`ToTradeProposal`, `ToRiskAssessmentRequest`, dans le module des décisions depuis la partie 2)
- [x] T3 — Constructeur `RiskAssessmentRequest(…, TradeProposal, …)` ; les constructeurs existants traduisent la décision
- [x] T4 — Règles d'éligibilité et dimensionnement sur la proposition seule ; codes de rejet inchangés
- [x] T5 — Tests : équivalence IA / stratégie, propositions non éligibles, test d'indépendance (`TradeProposalTests`)
- [x] T6 — ADR-0025, README du moteur de risque
- [x] T7 — Partie 2 : projets de risque sans référence IA, résultat neutre (`ProposalId`, `ContextId`), consommateurs adaptés
- [x] T8 — CI verte, revue, puis validation par Ibrahima avant la fusion (PR 37 fusionnée le 22 décembre 2026)
