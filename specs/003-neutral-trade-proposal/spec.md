# Spec 003 — Moteur de risque indépendant de l'IA (TradeProposal neutre)

- **Statut :** parties 1 (contrat neutre, moteur qui ne lit que la proposition) et 2 (projets et résultat sans type IA) implémentées
- **Epic :** E3 — Sécuriser la chaîne d'exécution
- **Dépend de :** spec 002

## Pourquoi

L'audit du 21 décembre 2026 a relevé que le moteur de risque lisait directement `TradingDecisionResult`, la sortie du pipeline IA, et que son projet de domaine référençait quatre projets IA. Une stratégie déterministe, un backtest ou un opérateur ne pouvaient pas être évalués sans fabriquer une fausse décision IA. Le principe « l'IA propose, le moteur déterministe décide » n'était pas visible dans le code.

## Quoi

1. Un contrat neutre `TradeProposal` : identifiant, source (`AiDecision`, `Strategy`, `Manual`), contexte, instrument, unité de temps, sens, statut, entrée, stop, objectifs. Aucun type IA.
2. Le moteur de risque ne lit que cette proposition pour ses règles d'éligibilité et de dimensionnement.
3. Une décision IA est traduite en proposition par un adaptateur unique. Les appels existants ne changent pas.

## Scénarios d'acceptation

### S1 — Même résultat quelle que soit la source
- **Given** une décision IA et une proposition de stratégie avec la même entrée, le même stop et les mêmes objectifs
- **Then** le statut, le verdict, le lot, le risque réel, la distance de stop et les R-multiples sont identiques

### S2 — Proposition sans IA
- **Given** une proposition de stratégie valide
- **Then** l'évaluation est approuvée, rapporte l'identifiant de la proposition et son contexte, sans annotation IA

### S3 — Propositions non éligibles
- Sans direction : `NoTrade`. Statut non éligible : `Rejected`. Données insuffisantes : `InsufficientData`. Aucun lot n'est calculé.
- Stop absent, du mauvais côté, autre instrument ou autre unité de temps : `Rejected`.

### S4 — Indépendance vérifiée
- Un test échoue si `TradeProposal` expose un type d'un module `TradeMind.AI.*` autre que le domaine du risque.

### S5 — Partie 2 : aucune dépendance IA
- Les projets du moteur de risque ne référencent aucun module `TradeMind.AI.*` (test sur les références d'assemblage).
- Le résultat rapporte `ProposalId` et `ContextId` ; il ne recopie plus les risques ni les traces de la décision.
- L'adaptateur vit dans le module des décisions IA : la dépendance va de l'IA vers le risque.

## Hors périmètre

- Renommer les projets `TradeMind.AI.RiskEngine.*` (sans effet sur le comportement).
