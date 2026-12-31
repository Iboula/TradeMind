"""Descriptive weekly-block and cost stress on the frozen v1-reproduced signal audit."""
from __future__ import annotations

import argparse
import math
import random
import sys
from pathlib import Path

import run

V1 = "signal-direction-audit-v1"
V2 = "signal-direction-audit-v2"
FAMILY = len(run.INSTRUMENTS) * len(run.FAMILIES) * 3
ALPHA = 0.05 / FAMILY
DRAWS = 20_000
MIN_WEEKS = 12
SEED = 20261231


def verified(directory: Path, protocol: str) -> tuple[dict, dict]:
    summary = run.document(directory / "summary.json")
    if (summary["protocol"] != protocol or summary["status"] != "complete"
            or summary["research_only"] is not True or summary["diagnostic_only"] is not True):
        raise ValueError("Complete research signal audit required")
    expected = {(s, f) for s in run.INSTRUMENTS for f in run.FAMILIES}
    reports = {}
    for job in summary["jobs"]:
        key = job["instrument"], job["strategy"]
        if key not in expected or key in reports or job["status"] != "completed":
            raise ValueError("Unknown, duplicate or failed signal audit")
        path = directory / f"{key[0]}-{key[1]}.json"
        if run.sha256(path) != job["report_sha256"]:
            raise ValueError("Signal report hash mismatch")
        report = run.document(path)
        if (report["protocol"] != protocol or report["research_only"] is not True or report["diagnostic_only"] is not True
                or (report["instrument"], report["strategy"]) != key
                or report["variant"] != job["variant"]
                or tuple(h["minutes"] for h in report["horizons"]) != (15, 60, 240)
                or report["horizons"] != job["horizons"]
                or any(report[k] != job[k] for k in ("signals", "skipped_after_gap", "stale_signals"))):
            raise ValueError("Signal report identity mismatch")
        reports[key] = report
    if set(reports) != expected:
        raise ValueError("Incomplete signal audit family")
    return summary, reports


def compare(prior: dict, current: dict) -> None:
    """Exact frozen v1 metrics must reproduce; only protocol and additive day rows may differ."""
    old = {k: v for k, v in prior.items() if k not in ("protocol", "horizons")}
    new = {k: v for k, v in current.items() if k not in ("protocol", "horizons")}
    if old != new or prior["horizons"] != [
            {k: v for k, v in h.items() if k != "non_overlapping_days"} for h in current["horizons"]]:
        raise ValueError("v2 does not reproduce v1 metrics; stop comparison")


def stress(horizon: dict) -> dict:
    days = horizon["non_overlapping_days"]
    count = 0
    previous = None
    weeks = {}
    for row in days:
        day, n = row["server_day"], row["observations"]
        gross, cost = float(row["signed_points_sum"]), float(row["cost_points_sum"])
        if (type(day) is not int or (previous is not None and day <= previous) or type(n) is not int
                or n <= 0 or not math.isfinite(gross) or not math.isfinite(cost) or cost < 0):
            raise ValueError("Invalid day rows")
        previous = day
        count += n
        # UTC epoch day zero is Thursday; server-day numbering uses the same calendar arithmetic.
        week = (day + 3) // 7
        before = weeks.get(week, (0, 0.0, 0.0))
        weeks[week] = before[0] + n, before[1] + gross, before[2] + cost
    if count != horizon["non_overlapping_evaluated"] or len(days) > horizon["active_server_days"]:
        raise ValueError("Disjoint count mismatch")
    if count == 0:
        if horizon["non_overlapping_mean_net_points"] is not None:
            raise ValueError("Unexpected mean with no observations")
        return {"observations": 0, "active_weeks": 0, "status": "no_observations"}
    gross_total = sum(w[1] for w in weeks.values())
    cost_total = sum(w[2] for w in weeks.values())
    base = (gross_total - cost_total) / count
    if not math.isclose(base, horizon["non_overlapping_mean_net_points"], rel_tol=1e-8, abs_tol=1e-8):
        raise ValueError("Disjoint mean mismatch")
    doubled = (gross_total - 2 * cost_total) / count
    stress_weeks = [(n, g - 2 * c) for n, g, c in weeks.values()]
    best_n, best_sum = max(stress_weeks, key=lambda w: w[1])
    result = {"observations": count, "active_days": len(days), "active_weeks": len(weeks),
              "mean_net_1x_points": base, "mean_net_1_5x_points": (gross_total - 1.5 * cost_total) / count,
              "mean_net_2x_points": doubled, "positive_weeks_2x": sum(net > 0 for _, net in stress_weeks),
              "leave_best_week_out_mean_2x_points": None if count == best_n else
                  (gross_total - 2 * cost_total - best_sum) / (count - best_n),
              "bootstrap_lower_2x_points": None, "bootstrap_draws": 0, "status": "insufficient_active_weeks"}
    if len(weeks) < MIN_WEEKS:
        return result
    # Resample active calendar weeks, not individual signals; this still assumes exchangeability across weeks.
    rng = random.Random(SEED)
    samples = []
    for _ in range(DRAWS):
        chosen = rng.choices(stress_weeks, k=len(stress_weeks))
        samples.append(sum(w[1] for w in chosen) / sum(w[0] for w in chosen))
    samples.sort()
    result.update(status="descriptive_only", bootstrap_draws=len(samples),
                  bootstrap_lower_2x_points=samples[math.floor(ALPHA * (len(samples) - 1))])
    return result


def analyze(prior: Path, current: Path, output: Path) -> dict:
    old_summary, old_reports = verified(prior, V1)
    new_summary, new_reports = verified(current, V2)
    if (old_summary["plan"] != new_summary["plan"] or
            old_summary["baseline_summary_sha256"] != new_summary["baseline_summary_sha256"]):
        raise ValueError("Different historical plan or baseline")
    for key in old_reports:
        compare(old_reports[key], new_reports[key])
    results = []
    for key in sorted(new_reports):
        for h in new_reports[key]["horizons"]:
            results.append({"instrument": key[0], "strategy": key[1], "minutes": h["minutes"],
                            **stress(h)})
    summary = {"protocol": "signal-weekly-stress-v1", "research_only": True, "diagnostic_only": True,
               "prior_summary_sha256": run.sha256(prior / "summary.json"),
               "current_summary_sha256": run.sha256(current / "summary.json"),
               "family_size": FAMILY, "one_sided_quantile": ALPHA, "bootstrap_seed": SEED,
               "bootstrap_draws_requested": DRAWS, "minimum_active_weeks": MIN_WEEKS,
               "limitations": "Previously examined window; active-week bootstrap is descriptive, not a calibrated test or promotion.",
               "results": results}
    # Do not overwrite prior analysis.
    import json
    with output.open("x", encoding="utf-8") as handle:
        json.dump(summary, handle, indent=2, allow_nan=False)
        handle.write("\n")
    return summary


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--prior", type=Path, required=True)
    parser.add_argument("--current", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    try:
        analyze(args.prior, args.current, args.output)
        return 0
    except (OSError, ValueError, KeyError, TypeError, OverflowError) as error:
        print(f"REFUSED: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
