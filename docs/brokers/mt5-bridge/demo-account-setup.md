# Demo account setup checklist

This checklist takes a fresh MT5 demo account to the first protected demo order. Every step stays on a **demo** account: the bridge refuses live accounts, and live trading is out of scope until gate G4.

## 1. Account

- Open or reuse an MT5 **demo** account at the broker. Note the server name and the exact symbol names (for example `XAUUSD`, `XAUUSD-VIP`, `BTCUSD`): brokers add suffixes.
- In MT5, open each symbol's specification and record: tick size, tick value, contract size, minimum lot, lot step, stops level, typical and widest spread, and the commission per lot (round trip). The risk engine needs them for `InstrumentRiskSpecification` and `InstrumentTradingCosts`; they are never inferred from the symbol name. The [MT5 data service](../../../python/mt5-data/README.md) exports them: `trademind-mt5 specs --symbol <symbol>`.

## 2. Expert Advisor 2.1

- Copy `src/TradeMind.Brokers.MetaTrader5.TerminalBridge.Mql5/TradeMindTerminalBridge.mq5` into the terminal's `MQL5/Experts` folder and compile it in MetaEditor (F7). CI cannot compile MQL5, so this step is manual after every EA change.
- In MT5: Tools, Options, Expert Advisors: allow algorithmic trading and add `https://127.0.0.1:5001` to the WebRequest list.
- Attach the EA to one chart. Enter the `AgentToken` input from your local secret store; never commit it.
- Version 2.1 advertises `demo.market.write.stops`. With an older EA, the Terminal Bridge refuses every order (`STOP_LOSS_UNSUPPORTED`).

## 3. Local services

- Store the bridge and agent tokens with `dotnet user-secrets` as shown in [the order smoke test](real-demo-order-smoke-test.md#configure-local-services). No token goes in `appsettings*.json` or the repository.
- Start the Terminal Bridge, then the Bridge Host.

## 4. Checks before any order

1. Run the [read-only smoke test](real-demo-smoke-test.md): heartbeat fresh, account reported as demo, symbol visible.
2. Make sure no kill switch is active for the account or the instrument ([kill switch](../live-safety/kill-switch.md)).
3. Run the [order smoke test](real-demo-order-smoke-test.md). It places one minimum-volume market order with a stop loss, then closes it. It needs `MT5_REAL_DEMO_REFERENCE_PRICE`, the current ask read from the terminal.

## 5. Before gate G4 (not now)

- Verify that the broker is authorised to serve clients in your jurisdiction with the local regulator.
- Compare demo fills, spreads and slippage with the backtest assumptions (epic E11).

See [Order safety chain](../../safety/README.md) for every guard an order passes.
