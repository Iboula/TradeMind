"""History import (FR-01) with the observed spread on every bar and tick (FR-02)."""

from __future__ import annotations

from datetime import datetime, timedelta
from decimal import Decimal
from typing import Iterator

from .models import TIMEFRAMES, Bar, Tick, to_points
from .terminal import Terminal, require_demo

BAR_WINDOW = timedelta(days=30)
TICK_WINDOW = timedelta(days=1)


def windows(start: datetime, end: datetime, size: timedelta) -> Iterator[tuple[datetime, datetime]]:
    if end <= start:
        raise ValueError("The end of the range must be after its start.")
    current = start
    while current < end:
        upper = min(current + size, end)
        yield current, upper
        current = upper


def import_bars(terminal: Terminal, broker_symbol: str, timeframe: str, point: Decimal, start: datetime, end: datetime) -> list[Bar]:
    """Reads bars window by window, converts prices to points, and drops duplicates at window edges."""
    if timeframe not in TIMEFRAMES:
        raise ValueError(f"Unsupported timeframe {timeframe}; expected one of {', '.join(TIMEFRAMES)}.")
    require_demo(terminal)
    bars: dict[int, Bar] = {}
    for lower, upper in windows(start, end, BAR_WINDOW):
        for row in terminal.rates_range(broker_symbol, timeframe, lower, upper):
            time = int(row["time"])
            if time in bars:
                continue
            bars[time] = Bar(
                time=time,
                open=to_points(float(row["open"]), point),
                high=to_points(float(row["high"]), point),
                low=to_points(float(row["low"]), point),
                close=to_points(float(row["close"]), point),
                tick_volume=int(row["tick_volume"]),
                spread=int(row["spread"]),
                real_volume=int(row["real_volume"]),
            )
    return [bars[key] for key in sorted(bars)]


def import_ticks(terminal: Terminal, broker_symbol: str, point: Decimal, start: datetime, end: datetime) -> list[Tick]:
    """Reads every tick day by day; ticks are de-duplicated on (time_msc, bid, ask, last, flags)."""
    require_demo(terminal)
    seen: set[tuple[int, int, int, int, int]] = set()
    ticks: list[Tick] = []
    for lower, upper in windows(start, end, TICK_WINDOW):
        for row in terminal.ticks_range(broker_symbol, lower, upper):
            tick = Tick(
                time_msc=int(row["time_msc"]),
                bid=to_points(float(row["bid"]), point),
                ask=to_points(float(row["ask"]), point),
                last=to_points(float(row["last"]), point),
                volume=int(row["volume"]),
                flags=int(row["flags"]),
            )
            key = (tick.time_msc, tick.bid, tick.ask, tick.last, tick.flags)
            if key in seen:
                continue
            seen.add(key)
            ticks.append(tick)
    ticks.sort(key=lambda item: item.time_msc)
    return ticks
