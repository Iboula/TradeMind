from __future__ import annotations

from dataclasses import dataclass, field
from datetime import datetime, timezone
from types import SimpleNamespace
from typing import Any

from trademind_mt5.terminal import AccountSnapshot

XAU_INFO = SimpleNamespace(
    name="XAUUSD-VIP", digits=2, point=0.01, trade_tick_size=0.01, trade_tick_value=1.0, trade_contract_size=100.0,
    volume_min=0.01, volume_step=0.01, volume_max=50.0, trade_stops_level=30, trade_freeze_level=0, filling_mode=2,
    currency_profit="USD", currency_margin="XAU", spread=25, spread_float=True, swap_long=-35.2, swap_short=12.1,
)


def epoch(value: datetime) -> int:
    return int(value.replace(tzinfo=timezone.utc).timestamp()) if value.tzinfo is None else int(value.timestamp())


@dataclass
class FakeTerminal:
    is_demo: bool = True
    info: Any = field(default_factory=lambda: XAU_INFO)
    bars: list[dict[str, Any]] = field(default_factory=list)
    ticks: list[dict[str, Any]] = field(default_factory=list)
    rate_calls: list[tuple[datetime, datetime]] = field(default_factory=list)
    tick_calls: list[tuple[datetime, datetime]] = field(default_factory=list)
    closed: bool = False

    def account(self) -> AccountSnapshot:
        return AccountSnapshot("USD", self.is_demo, "Broker-Demo")

    def symbol_info(self, symbol: str) -> Any:
        return self.info

    def rates_range(self, symbol: str, timeframe: str, start: datetime, end: datetime) -> list[dict[str, Any]]:
        self.rate_calls.append((start, end))
        # MT5 returns bars whose time is inside [start, end], so window edges repeat.
        return [bar for bar in self.bars if epoch(start) <= bar["time"] <= epoch(end)]

    def ticks_range(self, symbol: str, start: datetime, end: datetime) -> list[dict[str, Any]]:
        self.tick_calls.append((start, end))
        return [tick for tick in self.ticks if epoch(start) * 1000 <= tick["time_msc"] <= epoch(end) * 1000]

    def shutdown(self) -> None:
        self.closed = True


def bar(time: int, close: float = 2650.37, spread: int = 25) -> dict[str, Any]:
    return {"time": time, "open": 2650.10, "high": 2651.00, "low": 2649.95, "close": close, "tick_volume": 120, "spread": spread, "real_volume": 0}


def tick(time_msc: int, bid: float, ask: float) -> dict[str, Any]:
    return {"time_msc": time_msc, "bid": bid, "ask": ask, "last": 0.0, "volume": 0, "flags": 6}
