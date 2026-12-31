import json
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace

import diagnose
import run


class DiagnosticTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.cli = self.root / "test.dll"
        self.cli.write_bytes(b"fake cli")
        self.baseline = self.root / "baseline"
        self.baseline.mkdir()
        self.plan = {"capital": "100", "account_currency": "EUR", "markets": {}}
        self.originals = {}
        jobs = []
        for instrument in run.INSTRUMENTS:
            item = {"spread_points": 33, "commission_per_lot": "0"}
            for role in ("manifest", "contract", "payload"):
                path = self.root / f"{instrument}.{role}"
                path.write_bytes(b"fixture")
                item[role] = str(path)
                item[role + "_sha256"] = run.sha256(path)
            self.plan["markets"][instrument] = item
            for family in run.FAMILIES:
                original = {"instrument": instrument, "strategy": family, "selected_variant": "frozen",
                            "capital_mode": "continuous", "verdict": "inconclusive",
                            "significance": 0.003125, "benchmark": {"runs": 999},
                            "out_of_sample_from_utc": "2026-01-01T00:00:00+00:00",
                            "to_utc": "2026-08-31T00:00:00+00:00",
                            "out_of_sample": self.stats(100)}
                path = self.baseline / f"{instrument}-{family}.json"
                run.write_json(path, original)
                self.originals[instrument, family] = original
                jobs.append({"instrument": instrument, "strategy": family, "status": "completed",
                             "variant": "frozen", "verdict": "inconclusive", "report_sha256": run.sha256(path)})
        run.write_json(self.baseline / "summary.json", {"protocol": "sprint3-baseline-v3", "research_only": True,
                       "family_status": "complete", "plan": self.plan, "jobs": jobs})

    @staticmethod
    def stats(capital):
        return {"starting_capital": capital, "signals": 2, "rejected_signals": 1, "signals_skipped_after_gap": 1,
                "trades": 0, "net_profit": 0, "average_r": 0, "mark_to_market_drawdown_percent": 0}

    def report(self, original, capital):
        return {"protocol": diagnose.PROTOCOL, "research_only": True, "capital_mode": "continuous",
                "instrument": original["instrument"], "strategy": original["strategy"], "variant": "frozen",
                "currency": "EUR", "dataset_sha256": self.plan["markets"][original["instrument"]]["payload_sha256"],
                "out_of_sample_from_utc": original["out_of_sample_from_utc"], "to_utc": original["to_utc"],
                "decision_timeframe": "15m", "spread_points": 33, "commission_per_lot": 0,
                "out_of_sample": self.stats(capital), "rejection_counts": {"QuantityBelowMinimum": 1}}

    def fake(self, command, **kwargs):
        self.assertEqual(command[2], "diagnose")
        self.assertNotIn("--restart", command)
        self.assertNotIn("--random-runs", command)
        instrument = Path(command[command.index("--bars") + 1]).stem
        family = command[command.index("--strategy") + 1]
        self.assertEqual(command[command.index("--variant") + 1], "frozen")
        capital = int(command[command.index("--capital") + 1])
        report = self.report(self.originals[instrument, family], capital)
        run.write_json(Path(command[command.index("--out") + 1]), report)
        return SimpleNamespace(returncode=0)

    def test_complete_fixed_matrix_and_no_verdict(self):
        output = self.root / "diagnostic"
        self.assertEqual(diagnose.run_diagnostic(self.plan, self.baseline, output, self.cli, self.fake), 0)
        summary = run.document(output / "summary.json")
        self.assertEqual(summary["status"], "complete")
        self.assertTrue(summary["diagnostic_only"])
        self.assertEqual(len(summary["jobs"]), 64)
        self.assertTrue(all(job["status"] == "completed" and "verdict" not in job for job in summary["jobs"]))

    def test_mismatched_baseline_replay_blocks_higher_capitals(self):
        def mismatch(command, **kwargs):
            result = self.fake(command, **kwargs)
            path = Path(command[command.index("--out") + 1])
            report = run.document(path)
            if report["instrument"] == "XAUUSD" and report["strategy"] == "donchian":
                report["out_of_sample"]["net_profit"] = 0.01
                run.write_json(path, report)
            return result

        output = self.root / "diagnostic"
        self.assertEqual(diagnose.run_diagnostic(self.plan, self.baseline, output, self.cli, mismatch), 1)
        jobs = run.document(output / "summary.json")["jobs"]
        self.assertEqual([j["status"] for j in jobs[:4]], ["failed", "blocked", "blocked", "blocked"])

    def test_modified_report_refused_before_execution(self):
        path = self.baseline / "XAUUSD-donchian.json"
        path.write_text("{}", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "hash mismatch"):
            diagnose.load_baseline(self.plan, self.baseline)

    def test_wrong_rejection_counts_and_window_are_rejected(self):
        original = self.originals["BTCUSD", "donchian"]
        item = self.plan["markets"]["BTCUSD"]
        report = self.report(original, 100)
        report["rejection_counts"]["QuantityBelowMinimum"] = 2
        with self.assertRaisesRegex(ValueError, "accounting"):
            diagnose.verify_report(report, original, item, 100, "EUR")
        report = self.report(original, 100)
        report["to_utc"] = "2026-09-01T00:00:00Z"
        with self.assertRaisesRegex(ValueError, "window"):
            diagnose.verify_report(report, original, item, 100, "EUR")


if __name__ == "__main__":
    unittest.main()
