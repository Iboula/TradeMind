# Kill Switch

Kill switches are keyed by scope: `Global`, `Tenant`, `Broker`, `Account`, `Instrument` or `ExecutionSession`. A key is either `Disabled`, `Enabled` or `EmergencyStopped`. Disabled means that this specific switch is not active; it does not override any other safety condition.

`EmergencyStopped` is monotonic for normal operations. Automatic resume, ordinary enable and ordinary disable cannot clear it. Only an explicit reactivation call with an audit acknowledgement can return it to `Disabled`. The PostgreSQL implementation persists every transition and writes a critical audit entry.

The gate maps an active switch to `Blocked` and an emergency stop to `EmergencyStop`. Operator actions are tenant-scoped, permissioned, idempotent and auditable.

## Enforcement on every order (spec 005, ADR-0027)

`BrokerExecutionValidator` reads the switches for every new order, in simulation, demo and live mode, over the scopes of `KillSwitchKey.ForOrder`: `Global:all`, tenant, broker (connector id), account, instrument (upper-cased) and execution session. `EMERGENCY_STOP_ACTIVE` takes precedence over `KILL_SWITCH_ACTIVE`. If the store is missing or fails, the order is rejected with `KILL_SWITCH_UNAVAILABLE`. The broker connector is not called for a rejected order. Closing existing positions does not go through this check.
