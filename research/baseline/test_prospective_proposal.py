import copy
import unittest
from pathlib import Path

import check_prospective_proposal as proposal
import run


class ProposalTests(unittest.TestCase):
    def setUp(self):
        self.plan = run.document(Path(__file__).with_name("prospective-signal-proposal.json"))
        self.digest = self.plan["source"]["stress_sha256"]
        self.report = {"protocol": "signal-weekly-stress-v1", "research_only": True, "diagnostic_only": True,
                       "family_size": 48, "bootstrap_draws_requested": 20000,
                       "prior_summary_sha256": self.plan["source"]["prior_summary_sha256"],
                       "current_summary_sha256": self.plan["source"]["current_summary_sha256"],
                       "results": [{"instrument": s, "strategy": f, "minutes": m, "status": "descriptive_only",
                                    "mean_net_2x_points": 10, "leave_best_week_out_mean_2x_points": 1,
                                    "bootstrap_lower_2x_points": -5}
                                   for s in run.INSTRUMENTS for f in run.FAMILIES for m in (15, 60, 240)]}

    def test_proposal_only(self):
        proposal.check(self.plan, self.report, self.digest)
        self.assertFalse(self.plan["execution_authorized"])

    def test_changes_fail_closed(self):
        for mutate in (
            lambda p: p.update(execution_authorized=True),
            lambda p: p["hypotheses"][0].update(horizon_minutes=240),
            lambda p: p["window"].update(start_server_day="2027-01-04"),
            lambda p: p["design"].update(cost_multiplier=1),
        ):
            altered = copy.deepcopy(self.plan)
            mutate(altered)
            with self.assertRaises(ValueError):
                proposal.check(altered, self.report, self.digest)

    def test_digest_change_refused(self):
        with self.assertRaisesRegex(ValueError, "digest"):
            proposal.check(self.plan, self.report, "changed")

    def test_no_reclassification_of_failed_historical_bound(self):
        for row in self.report["results"]:
            row["bootstrap_lower_2x_points"] = 1
        with self.assertRaisesRegex(ValueError, "historical results|Historical results"):
            proposal.check(self.plan, self.report, self.digest)


if __name__ == "__main__":
    unittest.main()
