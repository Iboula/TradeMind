import hashlib
import json
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace

import collect_vtmarkets as collector
import run


class CollectorTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.output = Path(temp.name) / "collection"
        self.calls = []

    @staticmethod
    def write(path, data):
        path.write_text(json.dumps(data), encoding="utf-8")

    def fake(self, quality="pass", fail_export=False):
        def execute(command, **kwargs):
            self.calls.append(command)
            if command[0] == "trademind-mt5":
                self.assertNotIn("--allow-partial", command)
                instrument = command[command.index("--instrument") + 1]
                symbol = command[command.index("--symbol") + 1]
                self.assertEqual(symbol, run.BROKER_SYMBOLS[instrument])
                directory = Path(command[command.index("--out") + 1])
                source = {"account": "demo", "server": "VT-Demo"}
                if command[1] == "specs":
                    if fail_export:
                        return SimpleNamespace(returncode=2)
                    self.write(directory / f"{instrument}_spec.json", {
                        "schema_version": 1, "source": source, "specification": {
                            "instrument": instrument, "broker_symbol": symbol, "point": "0.010",
                            "account_currency": "USD"}})
                else:
                    self.assertEqual(command[command.index("--to") + 1], "2026-09-01")
                    stem = f"{instrument}_M1_20250101_20260901"
                    payload = directory / (stem + ".csv.gz")
                    payload.write_bytes(b"synthetic bytes")
                    self.write(directory / (stem + ".manifest.json"), {
                        "schema_version": 1, "dataset": "bars", "instrument": instrument, "broker_symbol": symbol,
                        "source": source, "timeframe": "M1", "price_unit": "points", "time_basis": "broker_server_time",
                        "point": "0.01", "requested_from": run.START.isoformat(), "requested_to": run.END.isoformat(),
                        "first_time": "2025-01-01T00:00:00", "last_time": "2026-08-31T23:59:00",
                        "rows": 2, "file": payload.name, "sha256": hashlib.sha256(b"synthetic bytes").hexdigest()
                    })
                return SimpleNamespace(returncode=0)
            self.assertEqual(command[0], "dotnet")
            self.assertEqual(command[-2], "quality")
            path = Path(command[-1])
            instrument = path.name.split("_")[0]
            report_path = path.with_name(path.name.replace(".manifest.json", ".quality.json"))
            self.write(report_path, {"instrument": instrument, "timeframe": "M1", "bars": 2,
                                     "verdict": quality, "missing_bars_in_session": 0,
                                     "spread": {"percentile99": 33}})
            return SimpleNamespace(returncode={"pass": 0, "review": 4, "fail": 5}[quality])
        return execute

    def test_collection_orders_and_unpriced_plan(self):
        self.assertEqual(collector.collect(self.output, "100", self.fake()), 0)
        self.assertEqual([c[0] for c in self.calls], ["trademind-mt5"] * 4 + ["dotnet"] * 2)
        summary = run.document(self.output / "collection.json")
        self.assertEqual(summary["status"], "costs_required")
        self.assertEqual(summary["markets"]["XAUUSD"]["bar_spread_p99"], 33)
        plan = self.output / "plan.local.json"
        self.assertEqual(run.document(plan)["capital"], "100")
        with self.assertRaises(ValueError):
            run.preflight(plan)
        with self.assertRaises(FileExistsError):
            collector.collect(self.output, "100", self.fake())

    def test_quality_review_retained_without_any_backtest(self):
        self.assertEqual(collector.collect(self.output, "100", self.fake("review")), 4)
        self.assertEqual(run.document(self.output / "collection.json")["status"], "review_required")
        self.assertTrue((self.output / "plan.local.json").exists())
        self.assertEqual(len(self.calls), 6)

    def test_quality_failure_prevents_plan(self):
        self.assertEqual(collector.collect(self.output, "100", self.fake("fail")), 1)
        self.assertFalse((self.output / "plan.local.json").exists())
        self.assertEqual(run.document(self.output / "collection.json")["status"], "failed")

    def test_mixed_manifest_refused_before_payload_or_quality(self):
        base_execute = self.fake()
        def execute(command, **kwargs):
            result = base_execute(command, **kwargs)
            if command[:2] == ["trademind-mt5", "bars"]:
                directory = Path(command[command.index("--out") + 1])
                path = directory / "XAUUSD_M1_20250101_20260901.manifest.json"
                manifest = run.document(path)
                manifest["requested_to"] = "2026-09-02T00:00:00Z"
                self.write(path, manifest)
                (directory / manifest["file"]).unlink()
            return result
        self.assertEqual(collector.collect(self.output, "100", execute), 1)
        self.assertEqual(len(self.calls), 2)
        self.assertIn("identity", run.document(self.output / "collection.json")["error"])

    def test_demo_refusal_stops_before_quality(self):
        self.assertEqual(collector.collect(self.output, "100", self.fake(fail_export=True)), 1)
        self.assertEqual(len(self.calls), 1)
        self.assertFalse((self.output / "plan.local.json").exists())


if __name__ == "__main__":
    unittest.main()
