"""Contract specification reading (FR-04)."""

from __future__ import annotations

from decimal import Decimal
from typing import Any

from .models import ContractSpec
from .terminal import Terminal, require_demo

# SYMBOL_FILLING_* flags of symbol_info().filling_mode.
_FILLING_FLAGS = ((1, "FOK"), (2, "IOC"), (4, "BOC"))


def _decimal(value: Any) -> Decimal:
    return Decimal(repr(float(value))).normalize()


def filling_modes(mask: int) -> tuple[str, ...]:
    names = tuple(name for flag, name in _FILLING_FLAGS if mask & flag)
    # RETURN is always allowed for market orders in the exchange/forex execution modes.
    return names + ("RETURN",)


def read_contract_spec(terminal: Terminal, broker_symbol: str, instrument: str | None = None) -> ContractSpec:
    """Reads the real specification of one symbol from a demo account."""
    account = require_demo(terminal)
    info = terminal.symbol_info(broker_symbol)
    point = _decimal(info.point)
    if point <= 0:
        raise ValueError(f"Symbol {broker_symbol} reports a non-positive point.")
    return ContractSpec(
        instrument=(instrument or broker_symbol).upper(),
        broker_symbol=str(info.name),
        digits=int(info.digits),
        point=point,
        tick_size=_decimal(info.trade_tick_size),
        tick_value=_decimal(info.trade_tick_value),
        contract_size=_decimal(info.trade_contract_size),
        volume_min=_decimal(info.volume_min),
        volume_step=_decimal(info.volume_step),
        volume_max=_decimal(info.volume_max),
        stops_level_points=int(info.trade_stops_level),
        freeze_level_points=int(info.trade_freeze_level),
        filling_modes=filling_modes(int(info.filling_mode)),
        profit_currency=str(info.currency_profit),
        margin_currency=str(info.currency_margin),
        account_currency=account.currency,
        current_spread_points=int(info.spread),
        spread_is_floating=bool(info.spread_float),
        swap_long=_decimal(info.swap_long),
        swap_short=_decimal(info.swap_short),
    )
