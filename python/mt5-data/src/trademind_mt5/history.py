"""History import (FR-01) with the observed spread on every bar and tick (FR-02)."""

from __future__ import annotations

from datetime import datetime, timedelta
from decimal import Decimal
from typing import Iterator

from .models import TIMEFRAMES, Bar, Tick, to_points
from .terminal import Terminal, require_demo

BAR_WINDOW = timedelta(days=30)
TICK_WINDOW = timedelta(days=1)
# Longest normal closure (weekend plus a holiday). A larger gap at either end of the range means
# the terminal did not return the requested history, usually because of the "Max bars in chart" limit.
MAX_EDGE_GAP = timedelta(days=4)


class IncompleteHistory(Exception):
    """The terminal returned less history than requested."""


def check_coverage(bars: list[Bar], start: datetime, end: datetime) -> None:
    """Raises IncompleteHistory when the bars do not reach both ends of the requested range."""
    if not bars:
        raise IncompleteHistory("The terminal returned no bars for the requested range.")
    first = datetime.fromtimestamp(bars[0].time, tz=start.tzinfo)
    last = datetime.fromtimestamp(bars[-1].time, tz=end.tzinfo)
    problems = []
    if first - start > MAX_EDGE_GAP:
        problems.append(f"the first bar is {first:%Y-%m-%d %H:%M}, the range starts {start:%Y-%m-%d}")
    if end - last > MAX_EDGE_GAP:
        problems.append(f"the last bar is {last:%Y-%m-%d %H:%M}, the range ends {end:%Y-%m-%d}")
    if problems:
        raise IncompleteHistory(
            "Incomplete history: " + "; ".join(problems) + f" ({len(bars)} bars). "
            "In MT5, set Tools > Options > Charts > Max bars in chart to Unlimited, restart the terminal and export again, "
            "or pass --allow-partial to keep this shorter range.")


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
    # MT5 includes a bar that opens exactly at the end; the range is [start, end), so it is dropped.
    end_time = int(end.timestamp())
    for lower, upper in windows(start, end, BAR_WINDOW):
        for row in terminal.rates_range(broker_symbol, timeframe, lower, upper):
            time = int(row["time"])
            if time in bars or time >= end_time:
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
    end_msc = int(end.timestamp()) * 1000
    for lower, upper in windows(start, end, TICK_WINDOW):
        for row in terminal.ticks_range(broker_symbol, lower, upper):
            if int(row["time_msc"]) >= end_msc:
                continue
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
