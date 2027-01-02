import unittest
from dataclasses import replace
from datetime import timedelta

import prospective_observations as o
from prospective_statistics import GOLD, BTC, START


def rows(start=0, end=300, *, gap=None):
    return [o.Minute(o.START_SECONDS + m*60, 100_000 + m*10, 100 if m == 15 else 120)
            for m in range(start, end+1) if m != gap]


def mark(minute, side=1):
    return o.Direction(o.START_SECONDS + minute*60, side)


def evaluate(gold=(), markers=(), btc=(), btc_markers=()):
    return o.extract_draft({GOLD: (gold, markers), BTC: (btc, btc_markers)})


class ObservationTests(unittest.TestCase):
    def test_exact_long_short_and_side_specific_cost(self):
        gold = rows()
        report = evaluate(gold, [mark(15), mark(75, -1)], rows(), [mark(15, -1)])
        a, b = report["records"]
        self.assertEqual(a["days"][0].observations, 2)
        self.assertEqual(a["days"][0].signed_points_sum, 0)
        self.assertEqual(a["days"][0].cost_points_sum, 220)
        self.assertEqual(b["days"][0].signed_points_sum, -2400)
        self.assertEqual(b["days"][0].cost_points_sum, BTC[-1])
        self.assertEqual(a["days"][0].server_day, START)
        for k in ("coverage_verified", "strategy_causality_verified", "cost_evidence_verified",
                  "registration_verified", "fixed_end_verified", "evaluation_authorized",
                  "execution_authorized"):
            self.assertIs(report[k], False)

    def test_greedy_overlap_and_exact_touch(self):
        a = evaluate(rows(), [mark(15), mark(30), mark(75)])["records"][0]
        self.assertEqual(a["exclusions"]["overlap"], 1)
        self.assertEqual(a["exclusions"]["disjoint"], 2)

    def test_incomplete_decision_and_missing_entry(self):
        for gap, expected in ((14, "incomplete_decision"), (15, "missing_entry")):
            a = evaluate(rows(gap=gap), [mark(15)])["records"][0]
            self.assertEqual(a["exclusions"][expected], 1)
            self.assertEqual(a["days"], [])

    def test_intermediate_gap_tail_and_cross_day(self):
        for bars, marker, expected in ((rows(gap=40), mark(15), "gap"),
            (rows(end=60), mark(15), "tail"),
            (rows(1350, 1500), mark(1395), "cross_server_day")):
            a = evaluate(bars, [marker])["records"][0]
            self.assertEqual(a["exclusions"][expected], 1)
            self.assertEqual(a["days"], [])

    def test_aggregation_preserves_separate_server_days(self):
        a = evaluate(rows(end=1600), [mark(15), mark(1455)])["records"][0]
        self.assertEqual([x.server_day for x in a["days"]], [START, START+timedelta(days=1)])
        self.assertEqual([x.observations for x in a["days"]], [1, 1])

    def test_strict_order_window_and_boolean_rejection(self):
        for bad in ([rows()[0], rows()[0]], list(reversed(rows())),
                    [replace(rows()[0], open_points=True)],
                    [replace(rows()[0], timestamp=o.END_SECONDS)]):
            with self.assertRaises(ValueError):
                evaluate(bad, [])
        for invalid in ([mark(15), mark(15)], [mark(16)], [mark(15, True)]):
            with self.assertRaises(ValueError):
                evaluate(rows(), invalid)
        with self.assertRaises(ValueError):
            o.extract_draft({GOLD: (rows(), [])})

    def test_end_exclusive_and_empty_cases(self):
        t = o.END_SECONDS - 15*60
        bars = [o.Minute(t + i*60, 100, 30) for i in range(-15,15)]
        a = evaluate(bars, [o.Direction(t, 1)])["records"][0]
        self.assertEqual(a["exclusions"]["tail"], 1)
        self.assertEqual(evaluate()["records"][0]["days"], [])


if __name__ == "__main__":
    unittest.main()
