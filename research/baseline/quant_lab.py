"""Bounded, research-only orchestration over the already examined v3 window.

Default CLI is describe-only. Execution requires explicit opt-in and a validated
local plan; no MT5, model-generated commands, protected-period access or trades.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
import time
from datetime import datetime, timezone
from decimal import Decimal, InvalidOperation
from pathlib import Path

import diagnose
import run
import signal_audit
import signal_robustness

PROTOCOL = "quant-lab-exploratory-v1"
MAX_JOBS = run.FAMILY_SIZE * (2 + len(diagnose.CAPITALS))
MAX_HOURS = 24
STEPS = ("baseline", "capital-diagnostic", "signal-audit", "weekly-stress")


class BudgetExhausted(RuntimeError):
    pass


def describe() -> dict:
    return {"protocol": PROTOCOL, "research_only": True, "execution_authorized": False,
            "historical_window": [run.START.date().isoformat(), run.END.date().isoformat()],
            "steps": list(STEPS), "weekly_stress_requires_original_v1": True,
            "maximum_subprocesses": MAX_JOBS, "maximum_hours": MAX_HOURS,
            "automatic_promotion": False, "protected_period_access": False}


def _inside(path: Path, root: Path) -> Path:
    p = path.resolve()
    if p == root or not p.is_relative_to(root):
        raise ValueError("All research inputs and outputs must be under the ignored data directory")
    return p


def _write_once(path: Path, doc: dict):
    with path.open("x", encoding="utf-8") as handle:
        json.dump(doc, handle, indent=2, allow_nan=False)
        handle.write("\n")


class Budget:
    def __init__(self, cli: Path, hours: float, execute, clock):
        if isinstance(hours, bool) or not 0 < hours <= MAX_HOURS:
            raise ValueError("Hours must be between zero and 24")
        self.cli = str(cli)
        self.deadline = clock() + hours * 3600
        self.execute = execute
        self.clock = clock
        self.calls = 0

    def check(self):
        remaining = self.deadline - self.clock()
        if remaining <= 0:
            raise BudgetExhausted("Exploration time budget exhausted")
        return remaining

    def __call__(self, command, **kwargs):
        if (len(command) < 3 or command[:2] != ["dotnet", self.cli]
                or command[2] not in ("validate", "diagnose", "signal-audit")
                or kwargs.get("shell") or "timeout" not in kwargs):
            raise BudgetExhausted("Non-allowlisted command refused")
        if self.calls >= MAX_JOBS:
            raise BudgetExhausted("Exploration subprocess budget exhausted")
        kwargs["timeout"] = min(kwargs["timeout"], self.check())
        self.calls += 1
        return self.execute(command, **kwargs)


def _preflight(plan_path, data_root):
    # Validate local path confinement before existing preflight opens payloads.
    raw = run.document(plan_path)
    for item in raw["markets"].values():
        for role in ("manifest", "contract"):
            _inside(plan_path.parent / item[role], data_root)
        manifest_path = (plan_path.parent / item["manifest"]).resolve()
        manifest = run.document(manifest_path)
        _inside(manifest_path.parent / manifest["file"], data_root)
    plan = run.preflight(plan_path)
    if Decimal(plan["capital"]) != 100 or plan["account_currency"] != "EUR":
        raise ValueError("Frozen exploratory workflow requires 100 EUR simulated capital")
    return plan


def orchestrate(plan_path: Path, output: Path, *, baseline: Path | None = None,
                prior_v1: Path | None = None, hours=12, cli=run.CLI,
                data_root=run.ROOT / "data", execute=subprocess.run, clock=time.monotonic) -> dict:
    """One bounded attempt, with an append-only stage journal and no automatic retries."""
    root = data_root.resolve()
    plan_path, output = _inside(plan_path, root), _inside(output, root)
    baseline = _inside(baseline, root) if baseline is not None else None
    prior_v1 = _inside(prior_v1, root) if prior_v1 is not None else None
    if output.exists():
        raise FileExistsError("New output directory required; no overwrite/resume")
    if baseline is not None and (output.is_relative_to(baseline) or baseline.is_relative_to(output)):
        raise ValueError("Baseline and output must be separate")
    if prior_v1 is not None and (output.is_relative_to(prior_v1) or prior_v1.is_relative_to(output)):
        raise ValueError("Prior audit and output must be separate")
    cli = cli.resolve()
    budget = Budget(cli, hours, execute, clock)
    plan_sha = run.sha256(plan_path)
    plan = _preflight(plan_path, root)
    if run.sha256(plan_path) != plan_sha:
        raise ValueError("Plan changed during preflight")
    build_sha = run.sha256(cli)
    if baseline is not None:
        baseline_sha, _ = diagnose.load_baseline(plan, baseline)
    else:
        baseline_sha = None
    prior_sha = None
    if prior_v1 is not None:
        if baseline is None:
            raise ValueError("Original v1 comparison requires its existing original baseline")
        prior, _ = signal_robustness.verified(prior_v1, signal_robustness.V1)
        if prior["plan"] != plan or prior["baseline_summary_sha256"] != baseline_sha:
            raise ValueError("Prior v1 does not match frozen baseline")
        prior_sha = run.sha256(prior_v1 / "summary.json")
    budget.check()
    output.mkdir(parents=True, exist_ok=False)
    events = output / "events"
    events.mkdir()
    meta = {**describe(), "status": "running", "plan_sha256": plan_sha,
            "cli_sha256": build_sha, "prior_v1_sha256": prior_sha,
            "configured_hours": hours, "baseline_summary_sha256": baseline_sha,
            "stages": [], "subprocesses": 0}
    _write_once(output / "start.json", meta)
    count = 0
    previous = None

    def event(stage, status, **fields):
        nonlocal count, previous
        count += 1
        doc = {"sequence": count, "previous_sha256": previous, "stage": stage, "status": status,
               "utc": datetime.now(timezone.utc).isoformat(), **fields}
        path = events / f"{count:03d}.json"
        _write_once(path, doc)
        previous = run.sha256(path)
        meta["stages"].append(doc)

    def verify():
        budget.check()
        if run.sha256(plan_path) != plan_sha or run.sha256(cli) != build_sha:
            raise ValueError("Plan or executable changed during orchestration")
        for item in plan["markets"].values():
            run.verify_inputs(item)
        if baseline is not None and baseline_sha is not None:
            digest, _ = diagnose.load_baseline(plan, baseline)
            if digest != baseline_sha:
                raise ValueError("Baseline changed during orchestration")
        if prior_v1 is not None:
            signal_robustness.verified(prior_v1, signal_robustness.V1)
            if run.sha256(prior_v1 / "summary.json") != prior_sha:
                raise ValueError("Prior v1 changed during orchestration")

    stage = "baseline"
    try:
        verify()
        event(stage, "started")
        if baseline is None:
            baseline = output / "baseline"
            if run.run_batch(plan, baseline, cli, budget) != 0:
                raise ValueError("Baseline incomplete")
            baseline_sha, _ = diagnose.load_baseline(plan, baseline)
            meta["baseline_summary_sha256"] = baseline_sha
        verify()
        event(stage, "completed", report_sha256=baseline_sha)
        stage = "capital-diagnostic"
        event(stage, "started")
        diagnostic = output / "diagnostic"
        if diagnose.run_diagnostic(plan, baseline, diagnostic, cli, budget) != 0:
            raise ValueError("Capital diagnostic incomplete")
        verify()
        event(stage, "completed", report_sha256=run.sha256(diagnostic / "summary.json"))
        stage = "signal-audit"
        event(stage, "started")
        audit = output / "signal-audit"
        if signal_audit.run_audit(plan, baseline, audit, cli, budget) != 0:
            raise ValueError("Signal audit incomplete")
        verify()
        event(stage, "completed", report_sha256=run.sha256(audit / "summary.json"))
        stage = "weekly-stress"
        if prior_v1 is None:
            event(stage, "skipped", reason="Original v1 audit required for reproduction")
            meta["status"] = "completed_without_stress"
        else:
            event(stage, "started")
            report = output / "weekly-stress.json"
            signal_robustness.analyze(prior_v1, audit, report)
            verify()
            event(stage, "completed", report_sha256=run.sha256(report))
            meta["status"] = "completed_exploratory"
    except (OSError, ValueError, TypeError, KeyError, InvalidOperation, RuntimeError, subprocess.SubprocessError) as error:
        event(stage, "refused", reason=str(error))
        meta.update(status="incomplete", error=str(error))
    meta.update(subprocesses=budget.calls, last_event_sha256=previous)
    _write_once(output / "result.json", meta)
    return meta


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--execute-exploratory", action="store_true")
    parser.add_argument("--plan", type=Path)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--baseline", type=Path)
    parser.add_argument("--prior-v1", type=Path)
    parser.add_argument("--hours", type=float, default=12)
    args = parser.parse_args()
    if not args.execute_exploratory:
        print(json.dumps(describe(), indent=2))
        return 0
    if args.plan is None or args.output is None:
        parser.error("Execution requires --plan and --output")
    try:
        result = orchestrate(args.plan, args.output, baseline=args.baseline,
                             prior_v1=args.prior_v1, hours=args.hours)
        print(json.dumps({"status": result["status"], "report": str(args.output / "result.json"),
                          "execution_authorized": False}, indent=2))
        return 0 if result["status"].startswith("completed") else 1
    except (OSError, ValueError, KeyError, TypeError, InvalidOperation, RuntimeError) as error:
        print(f"REFUSED: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
