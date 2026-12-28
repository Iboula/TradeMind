"""Market data records. Prices are stored as integer points (price / point) to avoid float drift."""

from __future__ import annotations

from dataclasses import dataclass
from decimal import ROUND_HALF_UP, Decimal

TIMEFRAMES = ("M1", "M5")


@dataclass(frozen=True)
class ContractSpec:
    """Real contract specification read from the account (FR-04)."""

    instrument: str
    broker_symbol: str
    digits: int
    point: Decimal
    tick_size: Decimal
    tick_value: Decimal
    contract_size: Decimal
    volume_min: Decimal
    volume_step: Decimal
    volume_max: Decimal
    stops_level_points: int
    freeze_level_points: int
    filling_modes: tuple[str, ...]
    profit_currency: str
    margin_currency: str
    account_currency: str
    current_spread_points: int
    spread_is_floating: bool
    swap_long: Decimal
    swap_short: Decimal

    def to_dict(self) -> dict[str, object]:
        def plain(value: object) -> object:
            if isinstance(value, Decimal):
                return format(value.normalize(), "f")
            if isinstance(value, tuple):
                return list(value)
            return value

        return {key: plain(value) for key, value in self.__dict__.items()}


@dataclass(frozen=True)
class Bar:
    """One OHLC bar in broker server time, prices in points, spread in points (FR-01, FR-02)."""

    time: int
    open: int
    high: int
    low: int
    close: int
    tick_volume: int
    spread: int
    real_volume: int


@dataclass(frozen=True)
class Tick:
    """One quote in broker server time (milliseconds), prices in points; spread = ask - bid."""

    time_msc: int
    bid: int
    ask: int
    last: int
    volume: int
    flags: int

    @property
    def spread(self) -> int:
        return self.ask - self.bid


def to_points(price: float, point: Decimal) -> int:
    """Converts a terminal price to integer points, rounding half away from zero."""
    value = Decimal(repr(price)) / point
    return int(value.to_integral_value(rounding=ROUND_HALF_UP))
