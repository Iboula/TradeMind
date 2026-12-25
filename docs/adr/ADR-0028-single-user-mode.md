# ADR-0028: Local Single-User Mode

## Status

Accepted for TradeMind AI Lab, spec 006 (US-1.4).

## Context

The API inherits a multi-tenant identity model: protected endpoints need either a JWT from an external issuer or API keys stored in the identity PostgreSQL database. Without that set-up, `TradeMind:Identity:Enabled` stays `false` and every endpoint is open. TradeMind AI Lab is first used by one person on one machine, who needs a protected API without running an identity provider.

## Decision

- `TradeMind:Identity:SingleUser:Enabled` turns on a dedicated authentication scheme, `TradeMind.SingleUser`, that authenticates every request carrying the local key in `X-TradeMind-Api-Key` as one fixed actor and tenant (defaults: `local-trader`, `local`).
- The key is read from the configuration entry named by `ApiKeyConfigurationKey` (default `TRADEMIND_LOCAL_API_KEY`), never from a committed file. Only its SHA-256 is kept and compared in constant time.
- Startup fails when the key is missing or shorter than 32 characters, when identity is disabled, or in `Production`.
- The actor receives every permission except `TradeMind.Brokers.ExecuteLive` and API key administration. Tenancy, permission checks and tenant selection rules are unchanged, so a different tenant header is refused.
- A `SingleUser` environment profile (`appsettings.SingleUser.json`) enables the mode. With the flag off, scheme selection is exactly as before.

## Consequences

A local user gets a protected API with one secret and no database for identity. Live execution remains impossible in this mode by construction, which matches the rule that live trading waits for gate G4 and the full safety set-up. Multi-tenant deployments keep JWT and database API keys.

## Rejected alternatives

- Leaving identity disabled locally: every endpoint, including demo order execution, would be open to anything that can reach the port.
- Seeding a database API key at startup: it would require the identity database and a migration for one user.
