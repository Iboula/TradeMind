import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

import quant_lab as lab
import run


class QuantLabTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.plan_path = self.root / "plan.json"
        self.cli = self.root / "cli.dll"
        self.cli.write_bytes(b"fake")
        self.output = self.root / "result"
        markets = {}
        for name in run.INSTRUMENTS:
            payload = self.root / f"{name}.csv.gz"
            payload.write_bytes(b"fake data")
            m = self.root / f"{name}.json"
            c = self.root / f"{name}-spec.json"
            src = {"server": "VTMarkets-Demo", "account": "demo"}
            run.write_json(m, {"schema_version": 1, "dataset": "bars", "timeframe": "M1",
                              "instrument": name, "broker_symbol": run.BROKER_SYMBOLS[name],
                              "source": src, "price_unit": "points", "time_basis": "broker_server_time",
                              "requested_from": run.START.isoformat(), "requested_to": run.END.isoformat(),
                              "point": "0.01", "file": payload.name, "sha256": run.sha256(payload)})
            run.write_json(c, {"schema_version": 1, "source": src,
                              "specification": {"instrument": name, "broker_symbol": run.BROKER_SYMBOLS[name],
                                                "account_currency": "EUR", "point": "0.01"}})
            markets[name] = {"manifest": m.name, "contract": c.name, "spread_points": 33,
                             "commission_per_lot": "0", "cost_source": "synthetic"}
        run.write_json(self.plan_path, {"account_currency": "EUR", "capital": 100, "markets": markets})
        self.calls = []
        self.stages = []

    def fake(self, argv, **kwargs):
        self.calls.append(argv)
        self.assertLessEqual(kwargs["timeout"], 3600)
        return SimpleNamespace(returncode=0)

    def baseline_stage(self, plan, output, cli, execute):
        self.stages.append("baseline")
        execute(["dotnet", str(cli), "validate"], timeout=7200)
        output.mkdir()
        run.write_json(output / "summary.json", {"plan": plan})
        return 0

    def stage(self, name, fail=False, tamper=False):
        def fn(plan, baseline, output, cli, execute):
            self.stages.append(name)
            execute(["dotnet", str(cli), name], timeout=7200)
            output.mkdir()
            run.write_json(output / "summary.json", {"status": "complete"})
            if tamper:
                self.plan_path.write_text("{}")
            return int(fail)
        return fn

    def load(self, plan, directory):
        return run.sha256(directory / "summary.json"), {}

    def go(self, **kwargs):
        return lab.orchestrate(self.plan_path, self.output, data_root=self.root,
                               cli=self.cli, execute=self.fake, hours=1, **kwargs)

    def patches(self, *, fail=False, tamper=False):
        stack = contextlib.ExitStack()
        stack.enter_context(patch.object(run, "run_batch", side_effect=self.baseline_stage))
        stack.enter_context(patch.object(lab.diagnose, "load_baseline", side_effect=self.load))
        stack.enter_context(patch.object(lab.diagnose, "run_diagnostic", side_effect=self.stage("diagnose", fail, tamper)))
        stack.enter_context(patch.object(lab.signal_audit, "run_audit", side_effect=self.stage("signal-audit")))
        return stack

    def test_journal_and_no_stress_without_original(self):
        with self.patches():
            result = self.go()
        self.assertEqual(result["status"], "completed_without_stress")
        self.assertEqual(self.stages, ["baseline", "diagnose", "signal-audit"])
        self.assertEqual(result["subprocesses"], 3)
        self.assertFalse(result["execution_authorized"])
        self.assertFalse(result["automatic_promotion"])
        previous = None
        for index, path in enumerate(sorted((self.output / "events").glob("*.json")), 1):
            row = run.document(path)
            self.assertEqual(row["sequence"], index)
            self.assertEqual(row["previous_sha256"], previous)
            previous = run.sha256(path)
        self.assertEqual(result["last_event_sha256"], previous)
        with self.assertRaises(FileExistsError):
            self.go()

    def test_failed_stage_blocks_remaining(self):
        with self.patches(fail=True):
            result = self.go()
        self.assertEqual(result["status"], "incomplete")
        self.assertEqual(self.stages, ["baseline", "diagnose"])
        self.assertFalse((self.output / "signal-audit").exists())

    def test_changed_input_blocks_remaining(self):
        with self.patches(tamper=True):
            result = self.go()
        self.assertEqual(result["status"], "incomplete")
        self.assertIn("changed", result["error"])
        self.assertEqual(len(self.calls), 2)

    def test_original_baseline_and_v1_required_and_matched(self):
        baseline = self.root / "prior-baseline"
        prior = self.root / "v1"
        baseline.mkdir()
        prior.mkdir()
        run.write_json(baseline / "summary.json", {})
        run.write_json(prior / "summary.json", {})
        plan = run.preflight(self.plan_path)
        old = {"plan": plan, "baseline_summary_sha256": run.sha256(baseline / "summary.json")}
        def stress(p, a, out):
            self.assertEqual(p, prior)
            run.write_json(out, {"research_only": True})
        with self.patches(), patch.object(lab.signal_robustness, "verified", return_value=(old, {})), \
                patch.object(lab.signal_robustness, "analyze", side_effect=stress):
            result = self.go(baseline=baseline, prior_v1=prior)
        self.assertEqual(result["status"], "completed_exploratory")
        self.assertEqual(self.stages, ["diagnose", "signal-audit"])

    def test_protected_window_and_outside_paths_refused(self):
        manifest = self.root / "XAUUSD.json"
        m = run.document(manifest)
        m["requested_to"] = "2027-07-12T00:00:00+00:00"
        run.write_json(manifest, m)
        with self.assertRaises(ValueError):
            self.go()
        self.assertFalse(self.output.exists())
        with self.assertRaises(ValueError):
            lab._inside(self.root.parent / "external", self.root)
        self.assertEqual(self.calls, [])

    def test_budget_and_command_allowlist(self):
        now = [0]
        budget = lab.Budget(self.cli, 1, self.fake, lambda: now[0])
        with self.assertRaises(lab.BudgetExhausted):
            budget(["dotnet", str(self.cli), "trade"], timeout=10)
        budget(["dotnet", str(self.cli), "validate"], timeout=7200)
        now[0] = 3601
        with self.assertRaises(lab.BudgetExhausted):
            budget(["dotnet", str(self.cli), "validate"], timeout=7200)
        self.assertEqual(len(self.calls), 1)

    def test_default_cli_only_describes(self):
        with patch("sys.argv", ["quant_lab.py"]), patch.object(lab, "orchestrate") as execute, \
                contextlib.redirect_stdout(io.StringIO()) as stream:
            self.assertEqual(lab.main(), 0)
        execute.assert_not_called()
        self.assertFalse(json.loads(stream.getvalue())["protected_period_access"])


if __name__ == "__main__":
    unittest.main()
