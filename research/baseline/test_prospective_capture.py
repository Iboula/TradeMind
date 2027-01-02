import json
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from dataclasses import replace
from pathlib import Path
from types import SimpleNamespace

from trademind_mt5.terminal import AccountSnapshot

import prospective_capture as capture
import prospective_quality as q
from test_prospective_quality import schedule


class FakeTerminal:
    def __init__(self):
        self.demo = True
        self.calls = []
        self.spec_calls = 0
        self.change_contract = False
        self.mutation = lambda index, rows: rows
        self.spec = SimpleNamespace(
            name="XAUUSD-VIP", digits=2, point=0.01, trade_tick_size=0.01,
            trade_tick_value=1, trade_contract_size=100, volume_min=0.01,
            volume_step=0.01, volume_max=10, trade_stops_level=0,
            trade_freeze_level=0, filling_mode=1, currency_profit="USD",
            currency_margin="USD", spread=33, spread_float=True,
            swap_long=0, swap_short=0)

    def account(self):
        return AccountSnapshot("EUR", self.demo, q.SERVER)

    def symbol_info(self, symbol):
        self.spec_calls += 1
        if self.change_contract and self.spec_calls == 2:
            self.spec.trade_contract_size = 101
        return self.spec

    def rates_range(self, symbol, timeframe, start, end):
        index = len(self.calls)
        self.calls.append((symbol, timeframe, start, end))
        rows = []
        for i in range(5):
            for minute in range(2):
                t = q._epoch(q.START + timedelta(days=i)) + minute * 60
                if start.timestamp() <= t <= end.timestamp():
                    rows.append({"time": t, "open": 1.0, "high": 1.1, "low": 0.9,
                                 "close": 1.05, "tick_volume": 5, "spread": 33,
                                 "real_volume": 0})
        return self.mutation(index, rows)


class CaptureTests(unittest.TestCase):
    def setUp(self):
        self.terminal = FakeTerminal()
        self.now = lambda: datetime(2027, 1, 19, tzinfo=timezone.utc)

    def collect(self):
        return capture.capture_week(self.terminal, q.GOLD, 0, schedule(), now=self.now)

    def test_exact_windows_and_raw_evidence(self):
        result = self.collect()
        self.assertEqual(len(self.terminal.calls), 7)
        self.assertEqual(self.terminal.calls[0][3], self.terminal.calls[1][2])
        self.assertEqual(self.terminal.calls[-1][3], datetime(2027, 1, 17, 23, 59, tzinfo=timezone.utc))
        evidence = json.loads(result.evidence)
        self.assertEqual(len(evidence["raw_windows"]), 7)
        self.assertEqual(len(evidence["raw_windows"][0]["rows"]), 3)
        self.assertEqual(json.loads(result.export.manifest)["rows"], 10)
        self.assertFalse(evidence["registration_verified"])
        self.assertFalse(evidence["execution_authorized"])

    def test_conflicting_or_missing_boundary_refused(self):
        for mutate in (lambda rows: rows[1:],
                       lambda rows: [{**rows[0], "close": 1.04}, *rows[1:]]):
            self.terminal = FakeTerminal()
            self.terminal.mutation = lambda i, rows: mutate(rows) if i == 1 else rows
            with self.assertRaisesRegex(ValueError, "boundary"):
                self.collect()

    def test_raw_duplicate_and_off_grid_refused(self):
        self.terminal.mutation = lambda i, rows: [rows[0], *rows] if i == 0 else rows
        with self.assertRaisesRegex(ValueError, "timestamps"):
            self.collect()
        self.terminal = FakeTerminal()
        self.terminal.mutation = lambda i, rows: [{**rows[0], "open": 1.001}, *rows[1:]] if i == 0 else rows
        with self.assertRaisesRegex(ValueError, "aligned"):
            self.collect()

    def test_missing_interior_and_zero_spread_refused(self):
        for mutate in (lambda rows: [rows[0], *rows[2:]],
                       lambda rows: [{**rows[0], "spread": 0}, *rows[1:]]):
            self.terminal = FakeTerminal()
            self.terminal.mutation = lambda i, rows: mutate(rows) if i == 0 else rows
            with self.assertRaisesRegex(ValueError, "missing/unexpected"):
                self.collect()

    def test_account_and_unclosed_week_refused(self):
        self.now = lambda: datetime(2027, 1, 12, tzinfo=timezone.utc)
        with self.assertRaisesRegex(ValueError, "not yet closed"):
            self.collect()
        self.assertEqual(self.terminal.spec_calls, 0)
        self.now = lambda: datetime(2027, 1, 19, tzinfo=timezone.utc)
        self.terminal.demo = False
        with self.assertRaisesRegex(ValueError, "demo"):
            self.collect()
        self.assertEqual(self.terminal.calls, [])

    def test_contract_change_refused(self):
        self.terminal.change_contract = True
        with self.assertRaisesRegex(ValueError, "Contract changed"):
            self.collect()

    def test_btc_explicitly_closed_week_is_not_missing_export(self):
        self.terminal.spec.name = "BTCUSD"
        closed = tuple(replace(d, sessions=()) if i < 7 else d for i, d in enumerate(schedule()))
        self.terminal.mutation = lambda i, rows: []
        result = capture.capture_week(self.terminal, q.BTC, 0, closed, now=self.now)
        self.assertEqual(json.loads(result.export.manifest)["rows"], 0)
        self.assertEqual(len(self.terminal.calls), 7)
        self.assertEqual(json.loads(result.evidence)["broker_symbol"], "BTCUSD")

    def test_changed_account_after_request_refused(self):
        def change(i, rows):
            self.terminal.demo = False
            return rows
        self.terminal.mutation = change
        with self.assertRaisesRegex(ValueError, "demo"):
            self.collect()
        self.assertEqual(len(self.terminal.calls), 1)

    def test_archive_create_once_and_hashes(self):
        result = self.collect()
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp) / "week"
            capture.archive_capture(folder, result)
            index = json.loads((folder / "complete.json").read_text())
            self.assertEqual(len(index["files"]), 4)
            for name, sha in index["files"].items():
                self.assertEqual(q._digest((folder / name).read_bytes()), sha)
            with self.assertRaises(FileExistsError):
                capture.archive_capture(folder, result)


if __name__ == "__main__":
    unittest.main()
