# MT5 Terminal Bridge Expert Advisor

`TradeMindTerminalBridge.mq5` is the terminal-side component for the
external .NET Terminal Bridge. Install it manually in the MT5 terminal's
Experts directory and compile it with MetaEditor. It is deliberately outside
the TradeMind .NET solution and never references Core projects.

Configuration is supplied as EA inputs. The agent token must be entered from
a local secret store and must never be committed. The terminal must allow
`https://127.0.0.1:5001` in its WebRequest settings.

The EA reports only a demo account. Sprint 32 adds one explicitly gated Demo
write path: a single EURUSD market order at the broker-reported minimum
volume and a matching position close for cleanup. Since spec 001
(ADR-0023), every Demo order must carry a `stop_loss` field, and may carry a
`take_profit` field. The EA refuses an order without a stop loss
(`STOP_LOSS_REQUIRED`), or with a stop or target on the wrong side of the
current price or closer than `SYMBOL_TRADE_STOPS_LEVEL` (`INVALID_STOPS`). It
sends both values in the same `MqlTradeRequest` as the order, so the position
is protected from its first tick. Version 2.1 advertises the `demo.market.write.stops`
capability; the TerminalBridge refuses orders (`STOP_LOSS_UNSUPPORTED`) while an
older EA, which would drop the stop, is connected. Redeploy the EA after
upgrading. Pending orders, modification,
cancellation, partial close, scaling and all Live operations remain rejected.
The source is provided for an explicit terminal-side deployment; CI cannot
compile or execute MQL5 and therefore does not claim a real MT5 connection.
