import unittest
from unittest.mock import patch

import signal_robustness as robust


class WeeklyStressTests(unittest.TestCase):
    def test_cost_stress_and_leave_best_week_out(self):
        horizon = {"non_overlapping_evaluated": 2, "non_overlapping_mean_net_points": 7,
                   "active_server_days": 2, "non_overlapping_days": [
                       {"server_day": 20454, "observations": 1, "signed_points_sum": 20, "cost_points_sum": 4},
                       {"server_day": 20461, "observations": 1, "signed_points_sum": 2, "cost_points_sum": 4}]}
        result = robust.stress(horizon)
        self.assertEqual(result["mean_net_2x_points"], 3)
        self.assertEqual(result["leave_best_week_out_mean_2x_points"], -6)
        self.assertEqual(result["positive_weeks_2x"], 1)
        self.assertIsNone(result["bootstrap_lower_2x_points"])

    def test_bootstrap_reproducible_and_family_quantile_fixed(self):
        horizon = {"non_overlapping_evaluated": 12, "non_overlapping_mean_net_points": 10,
                   "active_server_days": 12, "non_overlapping_days": [
                       {"server_day": 20454 + 7 * i, "observations": 1, "signed_points_sum": 15, "cost_points_sum": 5}
                       for i in range(12)]}
        with patch.object(robust, "DRAWS", 100):
            result = robust.stress(horizon)
            self.assertEqual(result, robust.stress(horizon))
        self.assertEqual(result["bootstrap_lower_2x_points"], 5)
        self.assertEqual(robust.FAMILY, 48)

    def test_prior_reproduction_is_required(self):
        prior = {"protocol": robust.V1, "horizons": [{"minutes": 15, "evaluated": 10}], "signals": 10}
        current = {"protocol": robust.V2, "horizons": [
            {"minutes": 15, "evaluated": 10, "non_overlapping_days": []}], "signals": 10}
        robust.compare(prior, current)
        current["horizons"][0]["evaluated"] = 9
        with self.assertRaisesRegex(ValueError, "reproduce"):
            robust.compare(prior, current)

    def test_count_mismatch_refused(self):
        with self.assertRaisesRegex(ValueError, "count"):
            robust.stress({"non_overlapping_evaluated": 1, "non_overlapping_mean_net_points": 0,
                           "active_server_days": 1, "non_overlapping_days": []})


if __name__ == "__main__":
    unittest.main()
