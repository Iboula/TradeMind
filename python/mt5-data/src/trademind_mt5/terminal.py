"""Access to the MT5 terminal behind a small protocol so the export logic can be tested without MT5."""

from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime
from typing import Any, Protocol, Sequence


class TerminalError(RuntimeError):
    """The terminal refused a call or is not available."""


class DemoAccountRequired(RuntimeError):
    """The connected account is not a demo account."""


@dataclass(frozen=True)
class AccountSnapshot:
    currency: str
    is_demo: bool
    server: str


class Terminal(Protocol):
    def account(self) -> AccountSnapshot: ...

    def symbol_info(self, symbol: str) -> Any: ...

    def rates_range(self, symbol: str, timeframe: str, start: datetime, end: datetime) -> Sequence[Any]: ...

    def ticks_range(self, symbol: str, start: datetime, end: datetime) -> Sequence[Any]: ...

    def shutdown(self) -> None: ...


class MetaTrader5Terminal:
    """Adapter over the official `MetaTrader5` package (Windows only). Read-only calls only."""

    def __init__(self, login: int | None, password: str | None, server: str | None, path: str | None) -> None:
        try:
            import MetaTrader5 as mt5  # type: ignore[import-not-found]
        except ImportError as exc:  # pragma: no cover - depends on the platform
            raise TerminalError("The MetaTrader5 package is not installed; it runs only on Windows next to the MT5 terminal.") from exc
        self._mt5 = mt5
        kwargs: dict[str, Any] = {}
        if path:
            kwargs["path"] = path
        if login is not None:
            kwargs.update(login=login, password=password or "", server=server or "")
        if not mt5.initialize(**kwargs):  # pragma: no cover - needs a terminal
            raise TerminalError(f"MT5 initialize failed: {mt5.last_error()}")

    def account(self) -> AccountSnapshot:  # pragma: no cover - needs a terminal
        info = self._mt5.account_info()
        if info is None:
            raise TerminalError(f"account_info failed: {self._mt5.last_error()}")
        return AccountSnapshot(info.currency, info.trade_mode == self._mt5.ACCOUNT_TRADE_MODE_DEMO, info.server)

    def symbol_info(self, symbol: str) -> Any:  # pragma: no cover - needs a terminal
        if not self._mt5.symbol_select(symbol, True):
            raise TerminalError(f"Symbol {symbol} is not available: {self._mt5.last_error()}")
        info = self._mt5.symbol_info(symbol)
        if info is None:
            raise TerminalError(f"symbol_info failed for {symbol}: {self._mt5.last_error()}")
        return info

    def rates_range(self, symbol: str, timeframe: str, start: datetime, end: datetime) -> Sequence[Any]:  # pragma: no cover
        frame = {"M1": self._mt5.TIMEFRAME_M1, "M5": self._mt5.TIMEFRAME_M5}[timeframe]
        rates = self._mt5.copy_rates_range(symbol, frame, start, end)
        if rates is None:
            raise TerminalError(f"copy_rates_range failed for {symbol} {timeframe}: {self._mt5.last_error()}")
        return rates

    def ticks_range(self, symbol: str, start: datetime, end: datetime) -> Sequence[Any]:  # pragma: no cover
        ticks = self._mt5.copy_ticks_range(symbol, start, end, self._mt5.COPY_TICKS_ALL)
        if ticks is None:
            raise TerminalError(f"copy_ticks_range failed for {symbol}: {self._mt5.last_error()}")
        return ticks

    def shutdown(self) -> None:  # pragma: no cover
        self._mt5.shutdown()


def require_demo(terminal: Terminal) -> AccountSnapshot:
    """Stops the export unless the terminal is connected to a demo account."""
    account = terminal.account()
    if not account.is_demo:
        raise DemoAccountRequired("The MT5 terminal is connected to a non-demo account. TradeMind reads data from a demo account only.")
    return account
