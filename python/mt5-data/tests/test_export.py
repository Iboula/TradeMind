from __future__ import annotations

import gzip
import json
from datetime import datetime, timedelta, timezone
from decimal import Decimal
from pathlib import Path

import pytest

from fake_terminal import FakeTerminal, bar, epoch, tick
from trademind_mt5 import export
from trademind_mt5.cli import run
from trademind_mt5.history import IncompleteHistory, check_coverage, import_bars, import_ticks, windows
from trademind_mt5.models import to_points
from trademind_mt5.specs import filling_modes, read_contract_spec
from trademind_mt5.terminal import DemoAccountRequired

START = datetime(2026, 1, 1, tzinfo=timezone.utc)
NOW = datetime(2026, 12, 25, 12, 0, tzinfo=timezone.utc)


def test_contract_spec_reads_the_real_account_values() -> None:
    spec = read_contract_spec(FakeTerminal(), "XAUUSD-VIP", "xauusd")

    assert spec.instrument == "XAUUSD"
    assert spec.broker_symbol == "XAUUSD-VIP"
    assert spec.point == Decimal("0.01")
    assert spec.tick_value == Decimal("1")
    assert spec.contract_size == Decimal("100")
    assert spec.volume_min == Decimal("0.01")
    assert spec.stops_level_points == 30
    assert spec.filling_modes == ("IOC", "RETURN")
    assert spec.account_currency == "USD"
    assert spec.to_dict()["swap_long"] == "-35.2"


def test_non_demo_account_is_refused_before_any_read() -> None:
    terminal = FakeTerminal(is_demo=False)

    with pytest.raises(DemoAccountRequired):
        read_contract_spec(terminal, "XAUUSD-VIP")
    with pytest.raises(DemoAccountRequired):
        import_bars(terminal, "XAUUSD-VIP", "M1", Decimal("0.01"), START, START + timedelta(days=1))
    assert terminal.rate_calls == []


def test_prices_become_integer_points_without_float_drift() -> None:
    assert to_points(2650.37, Decimal("0.01")) == 265037
    assert to_points(0.1 + 0.2, Decimal("0.1")) == 3
    assert to_points(97123.45, Decimal("0.01")) == 9712345


def test_bars_keep_the_spread_and_drop_duplicates_at_window_edges() -> None:
    edge = epoch(START + timedelta(days=30))
    terminal = FakeTerminal(bars=[bar(epoch(START)), bar(edge, spread=40), bar(edge + 60, close=2652.00)])

    bars = import_bars(terminal, "XAUUSD-VIP", "M1", Decimal("0.01"), START, START + timedelta(days=60))

    assert len(terminal.rate_calls) == 2
    assert [item.time for item in bars] == [epoch(START), edge, edge + 60]
    assert bars[1].spread == 40
    assert bars[2].close == 265200


def test_the_end_of_the_range_is_exclusive_for_bars_and_ticks() -> None:
    # Real case: an export to 2026-12-29 contained a BTCUSD bar at 2026-12-29T00:00:00.
    end = START + timedelta(days=1)
    terminal = FakeTerminal(
        bars=[bar(epoch(end) - 60), bar(epoch(end))],
        ticks=[tick(epoch(end) * 1000 - 1, 2650.10, 2650.35), tick(epoch(end) * 1000, 2650.20, 2650.45)])

    bars = import_bars(terminal, "XAUUSD-VIP", "M1", Decimal("0.01"), START, end)
    ticks = import_ticks(terminal, "XAUUSD-VIP", Decimal("0.01"), START, end)

    assert [item.time for item in bars] == [epoch(end) - 60]
    assert [item.time_msc for item in ticks] == [epoch(end) * 1000 - 1]


def test_unsupported_timeframe_and_empty_range_are_rejected() -> None:
    with pytest.raises(ValueError):
        import_bars(FakeTerminal(), "XAUUSD-VIP", "H1", Decimal("0.01"), START, START + timedelta(days=1))
    with pytest.raises(ValueError):
        list(windows(START, START, timedelta(days=1)))


def test_ticks_carry_their_spread_in_points() -> None:
    base = epoch(START) * 1000
    terminal = FakeTerminal(ticks=[tick(base + 5, 2650.10, 2650.35), tick(base + 5, 2650.10, 2650.35), tick(base + 9, 2650.12, 2650.30)])

    ticks = import_ticks(terminal, "XAUUSD-VIP", Decimal("0.01"), START, START + timedelta(days=1))

    assert len(ticks) == 2
    assert [item.spread for item in ticks] == [25, 18]


def test_manifest_records_rows_range_and_hash_and_detects_tampering(tmp_path: Path) -> None:
    terminal = FakeTerminal(bars=[bar(epoch(START)), bar(epoch(START) + 60)])
    spec = read_contract_spec(terminal, "XAUUSD-VIP", "XAUUSD")
    bars = import_bars(terminal, "XAUUSD-VIP", "M1", spec.point, START, START + timedelta(days=1))

    manifest_path = export.write_bars(tmp_path, spec, "M1", bars, START, START + timedelta(days=1), "Broker-Demo", NOW)
    manifest = json.loads(manifest_path.read_text())
    data_path = tmp_path / manifest["file"]

    assert manifest["rows"] == 2
    assert manifest["first_time"] == "2026-01-01T00:00:00"
    assert manifest["time_basis"] == "broker_server_time"
    assert manifest["source"] == {"server": "Broker-Demo", "account": "demo"}
    assert gzip.decompress(data_path.read_bytes()).decode().splitlines()[0] == "time,open,high,low,close,tick_volume,spread,real_volume"
    assert export.verify(manifest_path)

    data_path.write_bytes(gzip.compress(b"time\n1\n"))
    assert not export.verify(manifest_path)


def test_identical_data_gives_identical_files(tmp_path: Path) -> None:
    terminal = FakeTerminal(bars=[bar(epoch(START))])
    spec = read_contract_spec(terminal, "XAUUSD-VIP")
    bars = import_bars(terminal, "XAUUSD-VIP", "M5", spec.point, START, START + timedelta(days=1))

    first = json.loads(export.write_bars(tmp_path / "a", spec, "M5", bars, START, START + timedelta(days=1), "s", NOW).read_text())
    second = json.loads(export.write_bars(tmp_path / "b", spec, "M5", bars, START, START + timedelta(days=1), "s", NOW).read_text())

    assert first["sha256"] == second["sha256"]


def test_cli_exports_specs_bars_and_ticks_and_never_writes_credentials(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setenv("MT5_PASSWORD", "super-secret-password")
    base = epoch(START)
    terminal = FakeTerminal(bars=[bar(base)], ticks=[tick(base * 1000 + 1, 2650.10, 2650.35)])
    factory = lambda: terminal  # noqa: E731

    assert run(["specs", "--symbol", "XAUUSD-VIP", "--instrument", "XAUUSD", "--out", str(tmp_path)], factory, lambda: NOW) == 0
    assert run(["bars", "--symbol", "XAUUSD-VIP", "--timeframe", "M1", "--from", "2026-01-01", "--to", "2026-01-02", "--out", str(tmp_path)], factory, lambda: NOW) == 0
    assert run(["ticks", "--symbol", "XAUUSD-VIP", "--from", "2026-01-01", "--to", "2026-01-02", "--out", str(tmp_path)], factory, lambda: NOW) == 0
    manifest = next(tmp_path.glob("*_M1_*.manifest.json"))
    assert run(["verify", str(manifest)]) == 0

    written = " ".join(path.read_text(errors="ignore") for path in tmp_path.glob("*.json"))
    assert "super-secret-password" not in written
    assert terminal.closed
    assert json.loads((tmp_path / "XAUUSD_spec.json").read_text())["specification"]["broker_symbol"] == "XAUUSD-VIP"


def test_cli_refuses_a_live_account_with_exit_code_2(tmp_path: Path) -> None:
    terminal = FakeTerminal(is_demo=False)

    assert run(["specs", "--symbol", "XAUUSD-VIP", "--out", str(tmp_path)], lambda: terminal, lambda: NOW) == 2
    assert list(tmp_path.iterdir()) == []
    assert terminal.closed


def test_cli_refuses_history_that_starts_late_like_the_max_bars_limit(tmp_path: Path) -> None:
    # Real case: requested from 1 September, the terminal only returned bars from 16 September.
    late = epoch(START + timedelta(days=15))
    terminal = FakeTerminal(bars=[bar(late + index * 60) for index in range(3)] + [bar(epoch(START + timedelta(days=29)))])
    args = ["bars", "--symbol", "XAUUSD-VIP", "--timeframe", "M1", "--from", "2026-01-01", "--to", "2026-01-31", "--out", str(tmp_path)]

    assert run(args, lambda: terminal, lambda: NOW) == 4
    assert list(tmp_path.iterdir()) == []

    assert run([*args, "--allow-partial"], lambda: terminal, lambda: NOW) == 0
    assert len(list(tmp_path.glob("*.manifest.json"))) == 1


def test_coverage_accepts_a_weekend_at_the_edges_and_refuses_a_missing_end() -> None:
    friday_close = epoch(datetime(2026, 1, 2, 23, 59, tzinfo=timezone.utc))
    monday_open = epoch(datetime(2026, 1, 5, 1, 0, tzinfo=timezone.utc))
    terminal = FakeTerminal(bars=[bar(monday_open), bar(friday_close + 7 * 86400)])
    bars = import_bars(terminal, "XAUUSD-VIP", "M1", Decimal("0.01"), datetime(2026, 1, 3, tzinfo=timezone.utc), datetime(2026, 1, 10, tzinfo=timezone.utc))
    check_coverage(bars, datetime(2026, 1, 3, tzinfo=timezone.utc), datetime(2026, 1, 10, tzinfo=timezone.utc))

    with pytest.raises(IncompleteHistory):
        check_coverage(bars, datetime(2026, 1, 3, tzinfo=timezone.utc), datetime(2026, 1, 20, tzinfo=timezone.utc))
    with pytest.raises(IncompleteHistory):
        check_coverage([], START, START + timedelta(days=1))


def test_filling_mode_flags() -> None:
    assert filling_modes(3) == ("FOK", "IOC", "RETURN")
    assert filling_modes(0) == ("RETURN",)


def test_package_has_no_order_functions() -> None:
    source = " ".join(path.read_text() for path in Path(__file__).parents[1].joinpath("src", "trademind_mt5").glob("*.py"))
    for forbidden in ("order_send", "order_check", "positions_get", "TRADE_ACTION"):
        assert forbidden not in source
