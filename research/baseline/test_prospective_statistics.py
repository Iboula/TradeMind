import unittest
from datetime import timedelta, datetime
from dataclasses import replace
import json
import random
from pathlib import Path

import prospective_statistics as ps


def fixture(h, n_weeks=26, margin=10):
    return [ps.Day(ps.START + timedelta(weeks=i), 5, 5 * (2 * h[-1] + margin), 5 * h[-1])
            for i in range(n_weeks)]


def evaluate(gold, btc=None):
    return ps.evaluate_kernel({ps.GOLD: gold, ps.BTC: [] if btc is None else btc})


class TestProspectiveStatistics(unittest.TestCase):
    def test_contract_matches_proposal(self):
        p = json.loads(Path(__file__).with_name("prospective-signal-proposal.json").read_text())
        self.assertEqual(p["window"]["start_server_day"], ps.START.isoformat())
        self.assertEqual(p["window"]["end_exclusive_server_day"], ps.END.isoformat())
        self.assertEqual(p["design"]["bootstrap_draws"], ps.DRAWS)
        self.assertEqual(p["design"]["seed"], ps.SEED)
        self.assertEqual(p["design"]["primary_block_weeks"], 2)
        self.assertEqual(p["design"]["one_sided_per_hypothesis_alpha"], 0.025)
        self.assertEqual(p["window"]["minimum_active_weeks"], 20)
        self.assertEqual(p["window"]["minimum_observations"], 100)
        self.assertEqual(p["design"]["cost_multiplier"], 2)
        self.assertEqual(p["design"]["commission_proxy_per_lot_round_trip"], "0")
        self.assertEqual(tuple(tuple(h[k] for k in ("instrument", "broker_symbol", "strategy", "variant",
                                                    "horizon_minutes", "spread_floor_points"))
                               for h in p["hypotheses"]), ps.HYPOTHESES)

    def test_fixed_positive_and_negative_with_both_results(self):
        result = evaluate(fixture(ps.GOLD), fixture(ps.BTC, margin=-10))
        a, b = result["results"]
        self.assertEqual(a["mean_net_2x_points"], 10)
        self.assertEqual(a["bootstrap_lower_2x_points"], 10)
        self.assertEqual(a["leave_best_week_out_mean_2x_points"], 10)
        self.assertEqual(a["removed_week_start"], ps.START.isoformat())
        self.assertEqual(a["status"], "meets_draft_signal_thresholds")
        self.assertEqual(b["status"], "does_not_meet_draft_signal_thresholds")
        self.assertEqual(b["bootstrap_lower_2x_points"], -10)
        self.assertEqual(a["bootstrap_draws_valid"], 20000)
        for k in ("registration_verified", "data_quality_verified", "fixed_end_verified", "execution_authorized"):
            self.assertIs(result[k], False)

    def test_sample_thresholds_and_empty(self):
        a, b = evaluate(fixture(ps.GOLD, 19))["results"]
        self.assertEqual(a["status"], "insufficient_sample")
        self.assertEqual(a["bootstrap_draws_attempted"], 0)
        self.assertIsNone(b["mean_net_2x_points"])
        rows = fixture(ps.GOLD, 20)
        rows[0] = replace(rows[0], observations=4)
        self.assertEqual(evaluate(rows)["results"][0]["status"], "insufficient_sample")
        self.assertEqual(evaluate(fixture(ps.GOLD, 20))["results"][0]["status"], "meets_draft_signal_thresholds")

    def test_strict_positive_and_best_week_removal(self):
        zero = evaluate(fixture(ps.GOLD, margin=0))["results"][0]
        self.assertEqual(zero["bootstrap_lower_2x_points"], 0)
        self.assertEqual(zero["status"], "does_not_meet_draft_signal_thresholds")
        rows = fixture(ps.GOLD, margin=-1)
        rows[0] = replace(rows[0], signed_points_sum=rows[0].signed_points_sum + 1000)
        a = evaluate(rows)["results"][0]
        self.assertGreater(a["mean_net_2x_points"], 0)
        self.assertEqual(a["leave_best_week_out_mean_2x_points"], -1)
        self.assertEqual(a["status"], "does_not_meet_draft_signal_thresholds")

    def test_calendar_slots_pairing_and_weighted_endpoint(self):
        rows = fixture(ps.GOLD, 20)
        rows[1] = replace(rows[1], observations=10, signed_points_sum=1000, cost_points_sum=330)
        weeks = ps._weeks(rows, ps.GOLD)
        self.assertEqual(weeks[0], (5, 50))
        self.assertEqual(weeks[1], (10, 340))
        self.assertEqual(weeks[20:], [(0, 0)] * 6)
        result = evaluate(rows)["results"][0]
        self.assertAlmostEqual(result["mean_net_2x_points"], (19*50+340)/105)
        self.assertEqual(result, evaluate(rows)["results"][0])

    def test_reference_bootstrap_with_inactive_weeks_and_unequal_counts(self):
        rows = []
        for i in range(20):
            n = 5 + i % 4
            margin = -100 if i < 8 else 90
            rows.append(ps.Day(ps.START + timedelta(weeks=i), n,
                               n * (66 + margin), n * 33))
        # Independent direct reconstruction from per-day rows: select indices of
        # two-week blocks, then pool every included observation.
        blocks = [[] for _ in range(13)]
        for row in rows:
            blocks[(row.server_day - ps.START).days // 14].append(row)
        rng = random.Random(20261231)
        samples = []
        for _ in range(20000):
            selected = [row for i in rng.choices(range(13), k=13) for row in blocks[i]]
            count = sum(r.observations for r in selected)
            if count:
                samples.append(sum(r.signed_points_sum - 2*r.cost_points_sum for r in selected)/count)
        samples.sort()
        a = evaluate(rows)["results"][0]
        self.assertAlmostEqual(a["bootstrap_lower_2x_points"], samples[int(.025*(len(samples)-1))])
        self.assertEqual(a["bootstrap_draws_valid"], len(samples))
        self.assertGreater(a["mean_net_2x_points"], 0)
        self.assertLess(a["bootstrap_lower_2x_points"], 0)
        self.assertEqual(a["status"], "does_not_meet_draft_signal_thresholds")

    def test_reject_invalid_daily_rows(self):
        row = fixture(ps.GOLD)[0]
        for rows in ([row, row], [replace(row, server_day=ps.END)],
                     [replace(row, server_day=ps.START-timedelta(days=1))],
                     [replace(row, server_day=datetime(2027, 1, 11))],
                     [replace(row, observations=True)], [replace(row, observations=24)],
                     [replace(row, cost_points_sum=164)], [replace(row, signed_points_sum=float("nan"))],
                     [replace(row, observations=0)], [replace(row, cost_points_sum=-1)]):
            with self.subTest(rows=rows), self.assertRaises(ValueError):
                evaluate(rows)
        with self.assertRaises(ValueError):
            evaluate([], [replace(fixture(ps.BTC)[0], observations=6)])

    def test_exact_family_required(self):
        with self.assertRaises(ValueError):
            ps.evaluate_kernel({ps.GOLD: []})
        with self.assertRaises(ValueError):
            ps.evaluate_kernel({ps.GOLD: [], ps.BTC: [], ("Other",): []})


if __name__ == "__main__":
    unittest.main()
