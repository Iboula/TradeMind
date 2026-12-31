import hashlib
import json
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace

import run


class BaselineTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.plan_path = self.root / "plan.json"
        self.cli = self.root / "fake.dll"
        self.cli.write_bytes(b"fake build")
        markets = {}
        for symbol in run.INSTRUMENTS:
            payload = self.root / f"{symbol}.csv.gz"
            payload.write_bytes(b"test bytes")
            manifest = self.root / f"{symbol}.manifest.json"
            self.write(manifest, {
                "schema_version": 1, "dataset": "bars", "instrument": symbol, "broker_symbol": run.BROKER_SYMBOLS[symbol], "source": {"account": "demo", "server": "VTMarkets-Demo"},
                "time_basis": "broker_server_time", "timeframe": "M1", "price_unit": "points",
                "requested_from": run.START.isoformat(), "requested_to": run.END.isoformat(),
                "file": payload.name, "sha256": hashlib.sha256(b"test bytes").hexdigest(), "point": "0.01"
            })
            contract = self.root / f"{symbol}_spec.json"
            self.write(contract, {"schema_version": 1, "source": {"account": "demo", "server": "VTMarkets-Demo"},
                                  "specification": {"instrument": symbol, "broker_symbol": run.BROKER_SYMBOLS[symbol], "account_currency": "EUR", "point": "0.01"}})
            markets[symbol] = {"manifest": manifest.name, "contract": contract.name,
                               "spread_points": 20, "commission_per_lot": "0", "cost_source": "synthetic"}
        self.write(self.plan_path, {"account_currency": "EUR", "capital": 300, "markets": markets})

    @staticmethod
    def write(path, value):
        path.write_text(json.dumps(value), encoding="utf-8")

    def test_mixed_manifest_refused_before_any_payload_read(self):
        (self.root / "XAUUSD.csv.gz").unlink()
        path = self.root / "BTCUSD.manifest.json"
        m = run.document(path)
        m["requested_to"] = "2026-09-02T00:00:00Z"
        self.write(path, m)
        with self.assertRaisesRegex(ValueError, "separate demo M1"):
            run.preflight(self.plan_path)

    def test_exact_vt_markets_symbols_and_server(self):
        plan = run.preflight(self.plan_path)
        self.assertEqual(plan["markets"]["XAUUSD"]["broker_symbol"], "XAUUSD-VIP")
        self.assertEqual(plan["markets"]["BTCUSD"]["broker_symbol"], "BTCUSD")
        path = self.root / "BTCUSD_spec.json"
        spec = run.document(path)
        spec["source"]["server"] = "Different-Demo"
        self.write(path, spec)
        with self.assertRaisesRegex(ValueError, "contract and dataset disagree"):
            run.preflight(self.plan_path)
        spec["source"]["server"] = "VTMarkets-Demo"
        spec["specification"]["broker_symbol"] = "BTCUSD-VIP"
        self.write(path, spec)
        with self.assertRaisesRegex(ValueError, "contract and dataset disagree"):
            run.preflight(self.plan_path)
        spec["specification"]["broker_symbol"] = "BTCUSD"
        spec["source"]["server"] = "Different-Demo"
        self.write(path, spec)
        manifest = self.root / "BTCUSD.manifest.json"
        m = run.document(manifest)
        m["source"]["server"] = "Different-Demo"
        self.write(manifest, m)
        with self.assertRaisesRegex(ValueError, "same demo server"):
            run.preflight(self.plan_path)

    def test_example_costs_refused(self):
        plan = run.document(self.plan_path)
        plan["markets"]["XAUUSD"]["cost_source"] = "EXAMPLE ONLY: placeholder"
        self.write(self.plan_path, plan)
        with self.assertRaisesRegex(ValueError, "Record the source"):
            run.preflight(self.plan_path)

    def test_hash_and_currency_mismatch(self):
        (self.root / "XAUUSD.csv.gz").write_bytes(b"wrong")
        with self.assertRaisesRegex(ValueError, "hash mismatch"):
            run.preflight(self.plan_path)
        (self.root / "XAUUSD.csv.gz").write_bytes(b"test bytes")
        path = self.root / "BTCUSD_spec.json"
        contract = run.document(path)
        contract["specification"]["account_currency"] = "USD"
        self.write(path, contract)
        with self.assertRaisesRegex(ValueError, "contract and dataset disagree"):
            run.preflight(self.plan_path)

    def test_fixed_matrix_records_all_outcomes_and_refusals(self):
        plan = run.preflight(self.plan_path)
        calls = []

        def fake(command, **kwargs):
            calls.append(command)
            self.assertEqual(command[2], "validate")
            self.assertNotIn("--restart", command)
            self.assertEqual(command[command.index("--research-family-size") + 1], "16")
            self.assertEqual(command[command.index("--random-runs") + 1], "999")
            family = command[command.index("--strategy") + 1]
            symbol = Path(command[command.index("--bars") + 1]).name.split(".")[0]
            if family == "ict-liquidity":
                return SimpleNamespace(returncode=6)
            path = Path(command[command.index("--out") + 1])
            self.write(path, {"instrument": symbol, "strategy": family, "capital_mode": "continuous",
                              "verdict": "no_edge", "selected_variant": "synthetic",
                              "significance": 0.003125, "benchmark": {"runs": 999, "p_value_average_r": 0.04},
                              "out_of_sample": {"trades": 30, "net_profit": -3, "average_r": -0.1,
                                                "mark_to_market_drawdown_percent": 2, "incomplete_decision_bars": 1}})
            return SimpleNamespace(returncode=7)

        output = self.root / "out"
        self.assertEqual(run.run_batch(plan, output, self.cli, fake), 1)
        self.assertEqual(len(calls), 16)
        summary = run.document(output / "summary.json")
        self.assertEqual(summary["family_status"], "incomplete")
        self.assertEqual(summary["family_screen_candidates"], [])
        jobs = summary["jobs"]
        self.assertEqual(len(jobs), 16)
        self.assertEqual(sum(job["status"] == "completed" for job in jobs), 14)
        self.assertEqual(sum(job["status"] == "failed" for job in jobs), 2)
        with self.assertRaises(FileExistsError):
            run.run_batch(plan, output, self.cli, fake)

    def test_inputs_changed_after_preflight_are_not_executed(self):
        plan = run.preflight(self.plan_path)
        (self.root / "BTCUSD.csv.gz").write_bytes(b"changed")
        calls = []

        def fake(command, **kwargs):
            calls.append(command)
            return SimpleNamespace(returncode=6)

        output = self.root / "out"
        self.assertEqual(run.run_batch(plan, output, self.cli, fake), 1)
        self.assertEqual(len(calls), 8)
        self.assertTrue(all("XAUUSD" in command[command.index("--bars") + 1] for command in calls))

    def test_family_threshold_and_report_verification(self):
        plan = run.preflight(self.plan_path)
        self.assertEqual(plan["case_alpha"], "0.003125")
        self.assertGreater(1 / 201, float(run.CASE_ALPHA))
        self.assertLess(1 / 1000, float(run.CASE_ALPHA))

        def fake_report(p, alpha):
            def fake(command, **kwargs):
                path = Path(command[command.index("--out") + 1])
                symbol = Path(command[command.index("--bars") + 1]).name.split(".")[0]
                self.write(path, {"instrument": symbol, "strategy": command[command.index("--strategy") + 1],
                                  "capital_mode": "continuous", "verdict": "edge", "selected_variant": "synthetic",
                                  "significance": alpha, "benchmark": {"runs": 999, "p_value_average_r": p},
                                  "out_of_sample": {"trades": 30, "net_profit": 3, "average_r": 0.1,
                                                    "mark_to_market_drawdown_percent": 2, "incomplete_decision_bars": 1}})
                return SimpleNamespace(returncode=0)
            return fake

        for label, p, alpha in [("old", 0.001, 0.05), ("too_high", 0.004, 0.003125),
                                ("impossible", 0, 0.003125)]:
            path = self.root / label
            self.assertEqual(run.run_batch(plan, path, self.cli, fake_report(p, alpha)), 1)
            self.assertEqual(run.document(path / "summary.json")["family_screen_candidates"], [])
        path = self.root / "valid"
        self.assertEqual(run.run_batch(plan, path, self.cli, fake_report(0.002, 0.003125)), 0)
        summary = run.document(path / "summary.json")
        self.assertEqual(summary["family_status"], "complete")
        self.assertEqual(len(summary["family_screen_candidates"]), 16)
        self.assertEqual(summary["jobs"][0]["family_adjusted_p"], "0.032")
        self.assertEqual(summary["jobs"][0]["incomplete_decision_bars"], 1)

    def test_legacy_report_is_refused(self):
        plan = run.preflight(self.plan_path)

        def fake(command, **kwargs):
            path = Path(command[command.index("--out") + 1])
            symbol = Path(command[command.index("--bars") + 1]).name.split(".")[0]
            self.write(path, {"instrument": symbol, "strategy": command[command.index("--strategy") + 1],
                              "capital_mode": "independent-monthly", "verdict": "edge"})
            return SimpleNamespace(returncode=0)

        output = self.root / "out"
        self.assertEqual(run.run_batch(plan, output, self.cli, fake), 1)
        self.assertTrue(all(job["status"] == "failed" for job in run.document(output / "summary.json")["jobs"]))


if __name__ == "__main__":
    unittest.main()
