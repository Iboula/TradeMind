# Plan 006

1. `SingleUserIdentityOptions` dans `IdentityOptions` (section `TradeMind:Identity:SingleUser`).
2. `SingleUserCredential` (SHA-256, comparaison en temps constant, liste des permissions) et `SingleUserAuthenticationHandler` dans l'API.
3. `IdentityServiceRegistration` : contrôles au démarrage, schéma `TradeMind.SingleUser`, sélecteur de schéma ; l'ordre existant ne change pas hors de ce mode.
4. `appsettings.SingleUser.json` ; section par défaut désactivée dans `appsettings.json`.
5. Tests `SingleUserModeTests` (11).
6. ADR-0028, `docs/identity/single-user.md`, README.
