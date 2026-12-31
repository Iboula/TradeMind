"""Fixed-capital feasibility replay of a completed v3 baseline; historical diagnostics only."""
from __future__ import annotations

import argparse
import subprocess
import sys
from decimal import Decimal, InvalidOperation
from pathlib import Path

import run

CAPITALS = (100, 300, 1000, 3000)
PROTOCOL = "capital-diagnostic-v1"


def load_baseline(plan: dict, directory: Path) -> tuple[str, dict]:
    """Verify every report before replaying any case. Paths/costs must match the original plan."""
    summary_path = directory / "summary.json"
    digest = run.sha256(summary_path)
    summary = run.document(summary_path)
    if (summary["protocol"] != "sprint3-baseline-v3" or summary["research_only"] is not True
            or summary["family_status"] != "complete" or summary["plan"] != plan
            or Decimal(plan["capital"]) != 100 or plan["account_currency"] != "EUR"):
        raise ValueError("Requires the original complete 100 EUR v3 baseline and identical preflight plan")
    expected = {(symbol, family) for symbol in run.INSTRUMENTS for family in run.FAMILIES}
    reports = {}
    for job in summary["jobs"]:
        key = (job["instrument"], job["strategy"])
        if key not in expected or key in reports or job["status"] != "completed":
            raise ValueError("Missing, duplicate or failed baseline case")
        report_path = directory / f"{key[0]}-{key[1]}.json"
        if run.sha256(report_path) != job["report_sha256"]:
            raise ValueError(f"Baseline report hash mismatch: {key}")
        report = run.document(report_path)
        if (report["instrument"] != key[0] or report["strategy"] != key[1]
                or report["selected_variant"] != job["variant"] or report["capital_mode"] != "continuous"
                or report["verdict"] != job["verdict"] or report["out_of_sample"]["starting_capital"] != 100
                or Decimal(str(report["significance"])) != run.CASE_ALPHA
                or report["benchmark"]["runs"] != run.RANDOM_RUNS):
            raise ValueError(f"Baseline report identity mismatch: {key}")
        reports[key] = report
    if set(reports) != expected:
        raise ValueError("Incomplete baseline family")
    return digest, reports


def verify_report(report: dict, original: dict, item: dict, capital: int, currency: str) -> dict:
    if (report["protocol"] != PROTOCOL or report["research_only"] is not True
            or report["capital_mode"] != "continuous" or "verdict" in report
            or report["instrument"] != original["instrument"] or report["strategy"] != original["strategy"]
            or report["variant"] != original["selected_variant"] or report["currency"] != currency
            or report["dataset_sha256"].lower() != item["payload_sha256"]
            or report["out_of_sample_from_utc"] != original["out_of_sample_from_utc"]
            or report["to_utc"] != original["to_utc"] or report["decision_timeframe"] != "15m"
            or report["spread_points"] != item["spread_points"]
            or Decimal(str(report["commission_per_lot"])) != Decimal(item["commission_per_lot"])):
        raise ValueError("Diagnostic report identity, costs or evaluation window mismatch")
    stats = report["out_of_sample"]
    counts = report["rejection_counts"]
    if (stats["starting_capital"] != capital or not isinstance(counts, dict)
            or any(not isinstance(code, str) or not code or type(n) is not int or n <= 0 for code, n in counts.items())
            or sum(counts.values()) != stats["rejected_signals"]
            or stats["signals"] != stats["rejected_signals"] + stats["signals_skipped_after_gap"] + stats["trades"]):
        raise ValueError("Diagnostic signal accounting mismatch")
    if capital == 100 and stats != original["out_of_sample"]:
        raise ValueError("100 EUR replay does not reproduce baseline statistics; stop comparison")
    return stats


def run_diagnostic(plan: dict, baseline: Path, output: Path, cli: Path = run.CLI, execute=subprocess.run) -> int:
    digest, originals = load_baseline(plan, baseline)
    cli = cli.resolve()
    build = run.sha256(cli)
    output.mkdir(parents=True, exist_ok=False)
    jobs = [{"instrument": symbol, "strategy": family, "capital": capital, "status": "pending"}
            for symbol in run.INSTRUMENTS for family in run.FAMILIES for capital in CAPITALS]
    summary = {"protocol": PROTOCOL, "research_only": True, "diagnostic_only": True,
               "status": "incomplete", "baseline_summary_sha256": digest, "cli_sha256": build,
               "plan": plan, "jobs": jobs}
    run.write_json(output / "summary.json", summary)
    reproduced = set()
    for job in jobs:
        symbol, family, capital = job["instrument"], job["strategy"], job["capital"]
        key = (symbol, family)
        original = originals[key]
        item = plan["markets"][symbol]
        job["variant"] = original["selected_variant"]
        if capital != 100 and key not in reproduced:
            job.update(status="blocked", error="Baseline capital replay did not reproduce")
            run.write_json(output / "summary.json", summary)
            continue
        path = output / f"{symbol}-{family}-{capital}.json"
        command = ["dotnet", str(cli), "diagnose", "--bars", item["manifest"], "--spec", item["contract"],
                   "--strategy", family, "--variant", job["variant"], "--capital", str(capital),
                   "--spread", str(item["spread_points"]), "--commission", item["commission_per_lot"],
                   "--timeframe", "15", "--out", str(path.resolve())]
        job.update(status="running", command=command)
        run.write_json(output / "summary.json", summary)
        try:
            run.verify_inputs(item)
            if run.sha256(cli) != build:
                raise ValueError("CLI changed during diagnostic")
            with path.with_suffix(".log").open("w", encoding="utf-8") as log:
                result = execute(command, stdout=log, stderr=subprocess.STDOUT, check=False, timeout=7200)
            job["exit_code"] = result.returncode
            run.verify_inputs(item)
            if run.sha256(cli) != build or result.returncode != 0:
                raise ValueError(f"CLI changed, refused or failed: {result.returncode}")
            report = run.document(path)
            stats = verify_report(report, original, item, capital, plan["account_currency"])
            job.update(status="completed", report_sha256=run.sha256(path), rejection_counts=report["rejection_counts"],
                       **{k: stats[k] for k in ("signals", "rejected_signals", "signals_skipped_after_gap", "trades",
                                               "net_profit", "average_r", "mark_to_market_drawdown_percent")})
            if capital == 100:
                reproduced.add(key)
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
        return run_diagnostic(run.preflight(args.plan), args.baseline.resolve(), args.output.resolve())
    except (OSError, ValueError, KeyError, TypeError, InvalidOperation) as error:
        print(f"REFUSED: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
