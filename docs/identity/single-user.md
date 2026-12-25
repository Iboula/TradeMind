# Single-user mode

Single-user mode runs the API on your own machine without a JWT issuer, a tenant set-up or the identity database. One fixed actor (`local-trader`) and one tenant (`local`) are used, and every protected endpoint still requires a local API key ([ADR-0028](../adr/ADR-0028-single-user-mode.md)).

## Start

1. Generate a key of at least 32 characters and put it in an environment variable of your session. Never write it in `appsettings*.json` or commit it:

   ```powershell
   $env:TRADEMIND_LOCAL_API_KEY = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
   $env:TRADEMIND_LOCAL_API_KEY   # copy it for your HTTP client
   ```

   To keep it between sessions, store it in your password manager or a Windows user environment variable.

2. Start the API with the `SingleUser` profile, which loads `appsettings.SingleUser.json`:

   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = "SingleUser"
   dotnet run --project src/TradeMind.Api/TradeMind.Api.csproj
   ```

3. Send the key in the `X-TradeMind-Api-Key` header on every call. `GET /api/v1/identity/me` shows `local-trader`.

## Guarantees

- The API refuses to start in single-user mode when the key is missing or shorter than 32 characters, when `TradeMind:Identity:Enabled` is false, or in the `Production` environment.
- Only the SHA-256 of the key is kept in memory, and it is compared in constant time.
- The single user gets every permission except `TradeMind.Brokers.ExecuteLive` and the API key administration permissions. Live trading always needs the full identity set-up and the live safety gate.
- Selecting another tenant with `X-TradeMind-Tenant-ID` is refused.
- With `SingleUser:Enabled` false (the default), JWT, database API keys and multi-tenancy behave exactly as before.

## Settings

`TradeMind:Identity:SingleUser`: `Enabled`, `ApiKeyConfigurationKey` (the name of the configuration entry holding the key, default `TRADEMIND_LOCAL_API_KEY`), `ActorId`, `DisplayName`, `OrganizationId`, `TenantId`.
