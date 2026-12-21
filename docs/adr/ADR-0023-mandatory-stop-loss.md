# ADR-0023: Mandatory Stop Loss on Every Opening Order

## Status

Accepted for TradeMind AI Lab, spec 001 (part 1).

## Context

The December 2026 audit found that `BrokerExecutionValidator` accepted opening orders without a stop loss, and that the MT5 terminal bridge sent Demo market orders without `sl` or `tp`. The Risk Engine sizes a position from a stop distance: an order that does not carry that stop to the broker makes the sizing meaningless. With a 100 USD account a single unprotected order can consume a large share of the capital.

The MT5 adapter also advertised the `StopLoss` and `TakeProfit` capabilities while `MT5BrokerConnector` rejected any request that carried them, and the bridge protocol has no field to transmit them.

## Decision

- Every opening order must carry a stop loss. `STOP_LOSS_REQUIRED` is checked before any network call, in every execution mode, and no option disables it. Position closes are not affected.
- The stop loss must be on the protective side of a reference price (`STOP_LOSS_WRONG_SIDE`) and at least `MinimumStopDistance` away from it (`STOP_LOSS_TOO_CLOSE`). The stop is never moved automatically.
- The reference price is the requested price for `Limit`, the trigger price for `Stop` and `StopLimit`, and the entry approved by the Risk Engine for `Market`. Until a broker quote contract exists, a `Market` order without an approved entry is rejected with `REFERENCE_PRICE_UNAVAILABLE`.
- The MT5 adapter no longer advertises `StopLoss` and `TakeProfit`. Opening positions through MT5 is therefore refused with `STOP_LOSS_UNSUPPORTED` until the bridge protocol and the Expert Advisor transmit both values (spec 001, part 2).

## Consequences

Execution fails closed: no path can open a position without a protective stop. MT5 Demo order submission is unavailable between part 1 and part 2; reads, reconciliation and closes are unchanged. The broker can still reject a stop that became too close between validation and submission; that rejection is never retried automatically.

## Rejected alternatives

- A configuration flag to make the stop optional: it would reintroduce the risk for every future caller.
- Moving the stop to the minimum distance: it silently changes the risk the Risk Engine approved.
- Keeping the MT5 `StopLoss` capability: it advertised a protection the bridge silently dropped.
