"""Command line: `trademind-mt5 specs|bars|ticks|verify`. Credentials come from environment variables only.

Exit codes: 0 success, 1 error, 2 non-demo account, 3 file mismatch, 4 incomplete history.
"""

from __future__ import annotations

import argparse
import os
import sys
from datetime import datetime, timezone
from pathlib import Path
from typing import Callable, Sequence

from . import export
from .history import IncompleteHistory, check_coverage, import_bars, import_ticks
from .models import TIMEFRAMES
from .specs import read_contract_spec
from .terminal import DemoAccountRequired, MetaTrader5Terminal, Terminal, TerminalError

ENV_LOGIN = "MT5_LOGIN"
ENV_PASSWORD = "MT5_PASSWORD"
ENV_SERVER = "MT5_SERVER"
ENV_PATH = "MT5_TERMINAL_PATH"


def _date(value: str) -> datetime:
    return datetime.strptime(value, "%Y-%m-%d").replace(tzinfo=timezone.utc)


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(prog="trademind-mt5", description="Read-only MT5 market data export (demo account only).")
    commands = parser.add_subparsers(dest="command", required=True)

    def add_common(command: argparse.ArgumentParser) -> None:
        command.add_argument("--symbol", required=True, help="Broker symbol, for example XAUUSD or XAUUSD-VIP.")
        command.add_argument("--instrument", help="Canonical instrument name (default: the symbol, upper-cased).")
        command.add_argument("--out", type=Path, default=Path("data/mt5"), help="Output directory (default: data/mt5).")

    specs = commands.add_parser("specs", help="Export the contract specification.")
    add_common(specs)
    bars = commands.add_parser("bars", help="Export M1 or M5 bars with their spread.")
    add_common(bars)
    bars.add_argument("--timeframe", choices=TIMEFRAMES, required=True)
    bars.add_argument("--from", dest="start", type=_date, required=True, help="Start date, YYYY-MM-DD (inclusive).")
    bars.add_argument("--to", dest="end", type=_date, required=True, help="End date, YYYY-MM-DD (exclusive).")
    bars.add_argument("--allow-partial", action="store_true", help="Write the file even if the terminal returned a shorter range.")
    ticks = commands.add_parser("ticks", help="Export every tick with its spread.")
    add_common(ticks)
    ticks.add_argument("--from", dest="start", type=_date, required=True)
    ticks.add_argument("--to", dest="end", type=_date, required=True)
    verify = commands.add_parser("verify", help="Check a manifest against its data file.")
    verify.add_argument("manifest", type=Path)
    return parser


def terminal_from_environment() -> Terminal:
    login = os.environ.get(ENV_LOGIN)
    return MetaTrader5Terminal(
        login=int(login) if login else None,
        password=os.environ.get(ENV_PASSWORD),
        server=os.environ.get(ENV_SERVER),
        path=os.environ.get(ENV_PATH),
    )


def run(argv: Sequence[str], terminal_factory: Callable[[], Terminal] = terminal_from_environment,
        now: Callable[[], datetime] = lambda: datetime.now(timezone.utc)) -> int:
    args = build_parser().parse_args(argv)
    if args.command == "verify":
        ok = export.verify(args.manifest)
        print("OK" if ok else "MISMATCH")
        return 0 if ok else 3

    try:
        terminal = terminal_factory()
    except TerminalError as exc:
        print(f"Error: {exc}", file=sys.stderr)
        return 1
    try:
        spec = read_contract_spec(terminal, args.symbol, args.instrument)
        server = terminal.account().server
        if args.command == "specs":
            path = export.write_spec(args.out, spec, server, now())
        elif args.command == "bars":
            bars = import_bars(terminal, args.symbol, args.timeframe, spec.point, args.start, args.end)
            try:
                check_coverage(bars, args.start, args.end)
            except IncompleteHistory as exc:
                if not args.allow_partial or not bars:
                    print(f"Refused: {exc}", file=sys.stderr)
                    return 4
                print(f"Warning: {exc}", file=sys.stderr)
            path = export.write_bars(args.out, spec, args.timeframe, bars, args.start, args.end, server, now())
        else:
            ticks = import_ticks(terminal, args.symbol, spec.point, args.start, args.end)
            path = export.write_ticks(args.out, spec, ticks, args.start, args.end, server, now())
        print(path)
        return 0
    except DemoAccountRequired as exc:
        print(f"Refused: {exc}", file=sys.stderr)
        return 2
    except (TerminalError, ValueError) as exc:
        print(f"Error: {exc}", file=sys.stderr)
        return 1
    finally:
        terminal.shutdown()


def main() -> None:  # pragma: no cover - thin entry point
    sys.exit(run(sys.argv[1:]))
