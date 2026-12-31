"""Read-only draft integrity check. Never reads market data or authorizes a forward evaluation."""
from __future__ import annotations

import argparse
import json
import math
import sys
from datetime import date
from pathlib import Path

import run

EXPECTED = {
    ("XAUUSD", "time-of-day", 60): ("XAUUSD-VIP", "entry=03h, lookback=4 bars, target=1R", 33),
    ("BTCUSD", "rsi2-pullback", 240): ("BTCUSD", "rsi=5, stop=1xATR, target=1R", 1894),
}
DESIGN = {"decision_minutes": 15, "base_minutes": 1, "currency": "EUR", "capital_sizing": False,
          "always_flat": True, "greedy_nonoverlap": True, "cost_multiplier": 2,
          "primary_endpoint": "mean_net_points_per_disjoint_observation", "primary_block_weeks": 2,
          "bootstrap_draws": 20000, "seed": 20261231, "nominal_family_alpha": 0.05,
          "one_sided_per_hypothesis_alpha": 0.025, "leave_best_week_out_required": True,
          "commission_proxy_per_lot_round_trip": "0", "no_interim_outcomes": True}


def check(proposal: dict, stress: dict, digest: str) -> None:
    if (proposal["protocol"] != "prospective-signal-proposal-v1"
            or proposal["status"] != "draft_requires_independent_anchor"
            or proposal["research_only"] is not True or proposal["market_access"] is not False
            or proposal["execution_authorized"] is not False):
        raise ValueError("Draft-only research proposal required")
    source = proposal["source"]
    if (source["research_commit"] != "27b5195e0482616adea06a247810662d2984768b"
            or digest != "33e29f374c9f6dec4f977074d51ed40e06568a9b185ee8281f1663bdb804e2fb"
            or source["stress_sha256"] != digest or source["prior_summary_sha256"] != stress["prior_summary_sha256"]
            or source["current_summary_sha256"] != stress["current_summary_sha256"]):
        raise ValueError("Historical report digest mismatch")
    if (stress["protocol"] != "signal-weekly-stress-v1" or stress["research_only"] is not True
            or stress["diagnostic_only"] is not True or stress["family_size"] != 48
            or stress["bootstrap_draws_requested"] != 20000 or len(stress["results"]) != 48):
        raise ValueError("Expected complete original historical stress diagnostic")
    keys = {(r["instrument"], r["strategy"], r["minutes"]) for r in stress["results"]}
    expected_family = {(s, f, m) for s in run.INSTRUMENTS for f in run.FAMILIES for m in (15, 60, 240)}
    if keys != expected_family:
        raise ValueError("Historical family identity mismatch")
    window = proposal["window"]
    if (window != {"start_server_day": "2027-01-11", "end_exclusive_server_day": "2027-07-12",
                   "minimum_active_weeks": 20, "minimum_observations": 100, "decision_at_end_only": True}
            or (date.fromisoformat(window["end_exclusive_server_day"]) -
                date.fromisoformat(window["start_server_day"])).days != 182):
        raise ValueError("Fixed future window and stopping rules required; expired draft must be replaced, never backdated")
    if proposal["design"] != DESIGN:
        raise ValueError("Frozen analysis design mismatch")
    actual = {(h["instrument"], h["strategy"], h["horizon_minutes"]):
              (h["broker_symbol"], h["variant"], h["spread_floor_points"]) for h in proposal["hypotheses"]}
    if len(proposal["hypotheses"]) != 2 or actual != EXPECTED:
        raise ValueError("Frozen hypothesis identity mismatch")
    for key in EXPECTED:
        row = next(r for r in stress["results"] if (r["instrument"], r["strategy"], r["minutes"]) == key)
        values = [row["mean_net_2x_points"], row["leave_best_week_out_mean_2x_points"], row["bootstrap_lower_2x_points"]]
        if (row["status"] != "descriptive_only" or not all(isinstance(v, (int, float)) and not isinstance(v, bool)
                and math.isfinite(v) for v in values) or values[0] <= 0 or values[1] <= 0 or values[2] > 0):
            raise ValueError("Historical results no longer match selected exploratory hypotheses")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--proposal", type=Path, required=True)
    parser.add_argument("--stress", type=Path, required=True)
    args = parser.parse_args()
    try:
        digest = run.sha256(args.stress)
        check(run.document(args.proposal), run.document(args.stress), digest)
        print(json.dumps({"status": "draft_integrity_verified", "proposal_sha256": run.sha256(args.proposal),
                          "stress_sha256": digest, "registration_verified": False, "execution_authorized": False}, indent=2))
        return 0
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"REFUSED: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
