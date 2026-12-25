# Spec 006 — Mode mono-utilisateur

- **Statut :** implémentée (PR 41 fusionnée)
- **Epic :** E1 — Stabiliser le dépôt (US-1.4)
- **Dépend de :** aucune

## Pourquoi

L'API vient d'une plateforme multi-tenant : pour être protégée, elle demande un émetteur JWT ou des clés d'API stockées dans PostgreSQL. Sans cette configuration, `Identity:Enabled` reste à `false` et tous les endpoints sont ouverts. Ibrahima travaille seul sur sa machine : il lui faut une API protégée sans monter un fournisseur d'identité.

## Quoi

- Un profil `SingleUser` (`ASPNETCORE_ENVIRONMENT=SingleUser`, fichier `appsettings.SingleUser.json`).
- Un acteur unique `local-trader` et un tenant unique `local`. Pas de JWT, pas de base d'identité.
- Une clé d'API locale lue dans la configuration (`TRADEMIND_LOCAL_API_KEY` par défaut), envoyée dans `X-TradeMind-Api-Key`. Seul son SHA-256 est gardé en mémoire et la comparaison se fait en temps constant.
- Toutes les permissions, sauf l'exécution réelle (`Brokers.ExecuteLive`) et l'administration des clés d'API.
- Le démarrage échoue si la clé manque ou fait moins de 32 caractères, si `Identity:Enabled` vaut `false`, ou si l'environnement est `Production`.
- Le mode multi-tenant existant ne change pas quand `SingleUser:Enabled` vaut `false`.

## Scénarios d'acceptation

- **S1** Sans clé ou avec une mauvaise clé : 401.
- **S2** Avec la clé : l'appel passe, le tenant renvoyé est `local`, `/identity/me` affiche `local-trader` sans jamais montrer la clé.
- **S3** Choisir un autre tenant : 403.
- **S4** Le profil `SingleUser` active seul le mode.
- **S5** Clé trop courte ou absente, identité désactivée, `Production` : l'API ne démarre pas.
- **S6** Pas de permission d'exécution réelle ni d'administration des clés.
- **S7** Les tests d'identité existants restent verts.
