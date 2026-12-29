# Spec 005 — Anti-martingale, discipline et kill switch sur chaque ordre

- **Statut :** partie 1 implémentée (PR 39 fusionnée), partie 2 à venir
- **Epic :** E3 — Sécuriser la chaîne d'exécution
- **Dépend de :** spec 004

## Pourquoi

L'audit et la relecture du code ont montré deux trous :

1. Le kill switch existait (stockage PostgreSQL, arrêt d'urgence, réactivation auditée) mais **aucun ordre ne le lisait**. Le chemin démo ne regardait pas le kill switch, et le chemin réel passait `killSwitchDisabled: true` en dur. Un arrêt d'urgence déclenché par l'opérateur n'arrêtait donc rien.
2. Rien n'empêchait la martingale ni ses variantes : ajouter à une position perdante, renforcer une position gagnante sans nouvelle évaluation, augmenter le risque après une perte, continuer après une série de pertes.

Règles d'Ibrahima : « Ne jamais utiliser de martingale », « Ne jamais multiplier les positions pour récupérer une perte », « Aucun agent IA ne peut contourner les règles du moteur de risque ». Seuil validé : une position par instrument.

## Quoi

### Kill switch (module broker)
- Chaque nouvel ordre, en simulation, démo ou réel, lit les interrupteurs de toutes ses portées : global (`all`), tenant, broker, compte, instrument, session d'exécution.
- Interrupteur actif : refus `KILL_SWITCH_ACTIVE`. Arrêt d'urgence : refus `EMERGENCY_STOP_ACTIVE`, prioritaire. Le connecteur n'est pas appelé.
- Stockage absent ou en panne : refus `KILL_SWITCH_UNAVAILABLE` (on échoue fermé).
- La portée instrument ignore la casse (`xauusd` = `XAUUSD`).

### Discipline (moteur de risque)
- `TradingHistoryContext` : instrument, positions ouvertes sur l'instrument, pertes consécutives du jour, dernier trade perdant ou non, risque pris par ce dernier trade.
- Le profil peut activer : `MaximumPositionsPerInstrument`, `MaximumConsecutiveLosses`, `ForbidRiskIncreaseAfterLoss`. Dès qu'une règle est active, l'historique est obligatoire (`TradingHistoryRequired`).
- Position déjà ouverte sur l'instrument : `PositionAlreadyOpen` (ni moyenne à la baisse, ni pyramide).
- Pertes consécutives au seuil : `ConsecutiveLossLimitReached`, reprise le jour de trading suivant.
- Après une perte, le budget du trade suivant est plafonné au risque du trade perdant (contrainte `anti-martingale.last-losing-trade-risk`). Un gain lève le plafond ; le budget normal (1 %) s'applique toujours.
  - **Révision du 29 décembre 2026 (choix d'Ibrahima) :** le plafond porte sur le lot, plus sur le montant. Après une perte, le lot du trade suivant ne dépasse pas celui du trade perdant (`anti-martingale.last-losing-trade-quantity`) ; le 1 % par trade borne toujours le risque.
- `RiskProfile.FromCapital` active les trois règles : 1 position par instrument, pause après 3 pertes de suite, pas de hausse du risque après une perte.

## Scénarios d'acceptation

- **S1** Interrupteur actif sur n'importe quelle portée : l'ordre est refusé avant tout appel au broker.
- **S2** Arrêt d'urgence de l'opérateur : l'ordre suivant est refusé ; une désactivation ordinaire échoue ; seule la réactivation auditée rouvre.
- **S3** Stockage du kill switch absent ou en panne : refus.
- **S4** Profil discipliné sans historique : refus. Historique d'un autre instrument : refus.
- **S5** Position ouverte : refus. 3 pertes de suite : refus ; 2 : accepté.
- **S6** Dernier trade perdant à 50 USD de risque, budget normal 100 USD : lot plafonné à 50 USD de risque. Perte précédente plus grosse (150 USD) : le budget reste 100 USD.

## Hors périmètre (partie 2)

- Déclenchement automatique de l'arrêt d'urgence quand le drawdown de 10 % est atteint.
- Construction de `TradingHistoryContext` depuis le registre des trades (arrive avec les données MT5 Python et le paper trading).
- Seuil de pertes consécutives réglable par l'utilisateur ailleurs que dans le code.
