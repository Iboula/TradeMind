import json
import inspect
import unittest

import prospective_synthetic_evaluation as e
import prospective_statistics as s


class SyntheticEvaluationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.encoded = e.synthetic_fixture()[1]

    def test_complete_synthetic_only_pipeline(self):
        report = e.run_synthetic()
        self.assertIs(report["synthetic_only"], True)
        self.assertEqual([x["observations"] for x in report["counts"]], [260, 260])
        self.assertEqual(report["synthetic_kernel_statuses"], ["meets_draft_signal_thresholds"] * 2)
        for key in ("market_data_accessed", "registration_verified", "provenance_verified",
                    "coverage_verified", "cost_evidence_verified", "fixed_end_verified",
                    "evaluation_authorized", "execution_authorized"):
            self.assertIs(report[key], False)
        self.assertEqual(report["model_calls"], 0)
        self.assertEqual(report, e.run_synthetic())
        self.assertEqual(len(inspect.signature(e.run_synthetic).parameters), 0)

    def test_exact_frozen_contract(self):
        markers = e.parse_draft_markers(self.encoded)
        self.assertEqual(tuple(markers), s.HYPOTHESES)
        self.assertEqual([len(markers[h]) for h in s.HYPOTHESES], [260, 260])

    def changed(self, fn):
        doc = json.loads(self.encoded)
        fn(doc)
        return json.dumps(doc).encode()

    def test_permission_and_unknown_field_refused(self):
        for key in e.FLAGS:
            with self.assertRaises(ValueError):
                e.parse_draft_markers(self.changed(lambda d: d.update({key: True})))
        with self.assertRaises(ValueError):
            e.parse_draft_markers(self.changed(lambda d: d.update(source="claimed authentic")))

    def test_wrong_market_order_identity_count_and_type(self):
        for mutate in (lambda d: d["markets"].reverse(),
                       lambda d: d["markets"][0].update(horizon_minutes=240),
                       lambda d: d["markets"][0].update(signals=1),
                       lambda d: d["markets"][0].update(skipped_after_gap=True),
                       lambda d: d["markets"].pop()):
            with self.assertRaises(ValueError):
                e.parse_draft_markers(self.changed(mutate))

    def test_invalid_marker_order_side_and_duplicate_json(self):
        for mutation in (lambda d: d["markets"][0]["markers"].reverse(),
                         lambda d: d["markets"][0]["markers"][0].update(side=True),
                         lambda d: d["markets"][0]["markers"][0].update(entry_timestamp=0)):
            with self.assertRaises(ValueError):
                e.parse_draft_markers(self.changed(mutation))
        with self.assertRaises(ValueError):
            e.parse_draft_markers(b'{"protocol": "a", "protocol": "b"}')


if __name__ == "__main__":
    unittest.main()
