"""Frozen-variant direction-only audit of the already examined v3 baseline window."""
from __future__ import annotations

import argparse
import subprocess
import sys
from decimal import Decimal, InvalidOperation
from pathlib import Path

import diagnose
import run

PROTOCOL = "signal-direction-audit-v2"
HORIZONS = (15, 60, 240)


def verify_report(report: dict, original: dict, item: dict, currency: str) -> None:
    if (report["protocol"] != PROTOCOL or report["research_only"] is not True or report["diagnostic_only"] is not True
            or "verdict" in report or report["instrument"] != original["instrument"]
            or report["strategy"] != original["strategy"] or report["variant"] != original["selected_variant"]
            or report["currency"] != currency or report["dataset_sha256"].lower() != item["payload_sha256"]
            or report["out_of_sample_from_utc"] != original["out_of_sample_from_utc"] or report["to_utc"] != original["to_utc"]
            or report["spread_points"] != item["spread_points"]
            or Decimal(str(report["commission_per_lot"])) != Decimal(item["commission_per_lot"])):
        raise ValueError("Signal audit identity, window or cost mismatch")
    if tuple(h["minutes"] for h in report["horizons"]) != HORIZONS:
        raise ValueError("Fixed horizon family required")
    total, skipped, stale = (report[k] for k in ("signals", "skipped_after_gap", "stale_signals"))
    if any(type(n) is not int or n < 0 for n in (total, skipped, stale)) or skipped + stale > total:
        raise ValueError("Invalid signal totals")
    for horizon in report["horizons"]:
        count_keys = ("evaluated", "insufficient_window", "gap", "cross_server_day", "long_signals", "short_signals",
                      "correct_direction", "flat_price", "positive_after_costs", "active_server_days", "non_overlapping_evaluated")
        if any(type(horizon[k]) is not int or horizon[k] < 0 for k in count_keys):
            raise ValueError("Invalid horizon counts")
        n = horizon["evaluated"]
        if (n + horizon["insufficient_window"] + horizon["gap"] + horizon["cross_server_day"] != total - skipped - stale
                or horizon["long_signals"] + horizon["short_signals"] != n
                or horizon["correct_direction"] + horizon["flat_price"] > n
                or any(horizon[k] > n for k in ("positive_after_costs", "active_server_days", "non_overlapping_evaluated"))):
            raise ValueError("Horizon accounting mismatch")
        for k in ("mean_signed_points", "mean_net_points", "mean_inverted_net_points", "mean_symmetric_direction_net_points",
                  "non_overlapping_mean_net_points"):
            samples = horizon["non_overlapping_evaluated"] if k.startswith("non_overlapping") else n
            value = horizon[k]
            if (samples == 0 and value is not None) or (samples > 0 and
                    (value is None or isinstance(value, bool) or not Decimal(str(value)).is_finite())):
                raise ValueError("Invalid horizon mean")
        days = horizon["non_overlapping_days"]
        previous = None
        count = 0
        net_sum = Decimal(0)
        for day in days:
            key = day["server_day"]
            n_day = day["observations"]
            gross = Decimal(str(day["signed_points_sum"]))
            cost = Decimal(str(day["cost_points_sum"]))
            if (type(key) is not int or (previous is not None and key <= previous)
                    or type(n_day) is not int or n_day <= 0 or not gross.is_finite() or not cost.is_finite() or cost < 0):
                raise ValueError("Invalid daily audit accounting")
            previous = key
            count += n_day
            net_sum += gross - cost
        if count != horizon["non_overlapping_evaluated"] or len(days) > horizon["active_server_days"]:
            raise ValueError("Daily audit count mismatch")
        if count:
            average = Decimal(str(horizon["non_overlapping_mean_net_points"]))
            if abs(net_sum / count - average) > Decimal("0.00000001") * max(1, abs(average)):
                raise ValueError("Daily audit mean mismatch")


def run_audit(plan: dict, baseline: Path, output: Path, cli: Path = run.CLI, execute=subprocess.run) -> int:
    digest, originals = diagnose.load_baseline(plan, baseline)
    cli = cli.resolve()
    build = run.sha256(cli)
    output.mkdir(parents=True, exist_ok=False)
    jobs = [{"instrument": symbol, "strategy": family, "status": "pending"}
            for symbol in run.INSTRUMENTS for family in run.FAMILIES]
    summary = {"protocol": PROTOCOL, "research_only": True, "diagnostic_only": True, "status": "incomplete",
               "baseline_summary_sha256": digest, "cli_sha256": build, "plan": plan, "jobs": jobs}
    run.write_json(output / "summary.json", summary)
    for job in jobs:
        symbol, family = job["instrument"], job["strategy"]
        original = originals[symbol, family]
        item = plan["markets"][symbol]
        path = output / f"{symbol}-{family}.json"
        command = ["dotnet", str(cli), "signal-audit", "--bars", item["manifest"], "--spec", item["contract"],
                   "--strategy", family, "--variant", original["selected_variant"], "--capital", "100",
                   "--spread", str(item["spread_points"]), "--commission", item["commission_per_lot"],
                   "--timeframe", "15", "--out", str(path.resolve())]
        job.update(status="running", command=command, variant=original["selected_variant"])
        run.write_json(output / "summary.json", summary)
        try:
            run.verify_inputs(item)
            if run.sha256(cli) != build:
                raise ValueError("CLI changed during audit")
            with path.with_suffix(".log").open("w", encoding="utf-8") as log:
                process = execute(command, stdout=log, stderr=subprocess.STDOUT, check=False, timeout=7200)
            job["exit_code"] = process.returncode
            run.verify_inputs(item)
            if run.sha256(cli) != build or process.returncode != 0:
                raise ValueError(f"CLI changed, refused or failed: {process.returncode}")
            report = run.document(path)
            verify_report(report, original, item, plan["account_currency"])
            job.update(status="completed", report_sha256=run.sha256(path), signals=report["signals"],
                       skipped_after_gap=report["skipped_after_gap"], stale_signals=report["stale_signals"],
                       horizons=report["horizons"])
        except (OSError, ValueError, KeyError, TypeError, InvalidOperation, subprocess.SubprocessError) as error:
            job.update(status="failed", error=str(error))
        run.write_json(output / "summary.json", summary)
    complete = all(job["status"] == "completed" for job in jobs)
    summary["status"] = "complete" if complete else "incomplete"
    run.write_json(output / "summary.json", summary)
    return 0 if complete else 1


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--plan", required=True, type=Path)
    parser.add_argument("--baseline", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    try:
        return run_audit(run.preflight(args.plan), args.baseline.resolve(), args.output.resolve())
    except (OSError, ValueError, KeyError, TypeError, InvalidOperation) as error:
        print(f"REFUSED: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
