import unittest
from pathlib import Path
from types import SimpleNamespace

import run
import signal_audit
import test_diagnose


class SignalAuditTests(unittest.TestCase):
    def setUp(self):
        self.fixture = test_diagnose.DiagnosticTests()
        self.fixture.setUp()
        self.addCleanup(self.fixture.doCleanups)

    def report(self, original):
        item = self.fixture.plan["markets"][original["instrument"]]
        return {"protocol": signal_audit.PROTOCOL, "research_only": True, "diagnostic_only": True,
                "instrument": original["instrument"], "strategy": original["strategy"], "variant": "frozen",
                "currency": "EUR", "dataset_sha256": item["payload_sha256"], "out_of_sample_from_utc": original["out_of_sample_from_utc"],
                "to_utc": original["to_utc"], "spread_points": 33, "commission_per_lot": 0,
                "signals": 2, "skipped_after_gap": 0, "stale_signals": 0,
                "horizons": [{"minutes": minutes, "evaluated": 1, "insufficient_window": 1, "gap": 0, "cross_server_day": 0,
                              "long_signals": 1, "short_signals": 0, "correct_direction": 1, "flat_price": 0,
                              "positive_after_costs": 0, "active_server_days": 1, "non_overlapping_evaluated": 1,
                              "mean_signed_points": 10, "mean_net_points": -23, "mean_inverted_net_points": -43,
                              "mean_symmetric_direction_net_points": -33, "non_overlapping_mean_net_points": -23, "non_overlapping_days": [{"server_day": 20454, "observations": 1, "signed_points_sum": 10, "cost_points_sum": 33}]}
                             for minutes in signal_audit.HORIZONS]}

    def fake(self, command, **kwargs):
        self.assertEqual(command[2], "signal-audit")
        self.assertNotIn("--random-runs", command)
        self.assertNotIn("--restart", command)
        self.assertEqual(command[command.index("--variant") + 1], "frozen")
        key = (Path(command[command.index("--bars") + 1]).stem, command[command.index("--strategy") + 1])
        report = self.report(self.fixture.originals[key])
        run.write_json(Path(command[command.index("--out") + 1]), report)
        return SimpleNamespace(returncode=0)

    def test_all_sixteen_variants_and_fixed_horizons_without_candidate_verdict(self):
        output = self.fixture.root / "signal"
        self.assertEqual(signal_audit.run_audit(self.fixture.plan, self.fixture.baseline, output, self.fixture.cli, self.fake), 0)
        summary = run.document(output / "summary.json")
        self.assertEqual(summary["status"], "complete")
        self.assertEqual(len(summary["jobs"]), 16)
        self.assertTrue(all(j["status"] == "completed" and "verdict" not in j for j in summary["jobs"]))

    def test_accounting_and_window_mismatch_refused(self):
        original = self.fixture.originals["XAUUSD", "donchian"]
        item = self.fixture.plan["markets"]["XAUUSD"]
        report = self.report(original)
        report["horizons"][0]["gap"] = 1
        with self.assertRaisesRegex(ValueError, "accounting"):
            signal_audit.verify_report(report, original, item, "EUR")
        report = self.report(original)
        report["to_utc"] = "wrong"
        with self.assertRaisesRegex(ValueError, "identity"):
            signal_audit.verify_report(report, original, item, "EUR")

    def test_invalid_horizon_grid_rejected(self):
        original = self.fixture.originals["BTCUSD", "donchian"]
        report = self.report(original)
        report["horizons"][0]["minutes"] = 5
        with self.assertRaisesRegex(ValueError, "horizon family"):
            signal_audit.verify_report(report, original, self.fixture.plan["markets"]["BTCUSD"], "EUR")


if __name__ == "__main__":
    unittest.main()
