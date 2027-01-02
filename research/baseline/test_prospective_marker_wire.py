"""Shared C# wire fixture: synthetic contract and observation arithmetic only."""
from pathlib import Path
import unittest

import prospective_observations as o
import prospective_statistics as s
import prospective_synthetic_evaluation as e


class ProspectiveMarkerWireTests(unittest.TestCase):
    def setUp(self):
        self.raw = (Path(__file__).parent / "fixtures" / "prospective-marker-wire-v1.json").read_bytes()

    def test_shared_fixture_decodes_both_sides(self):
        markers = e.parse_draft_markers(self.raw)
        self.assertEqual(tuple(markers), s.HYPOTHESES)
        self.assertEqual(markers[s.HYPOTHESES[0]], (o.Direction(1799626500, 1),))
        self.assertEqual(markers[s.HYPOTHESES[1]], (o.Direction(1799627400, -1),))

    def test_shared_fixture_flows_through_observation_kernel(self):
        markers = e.parse_draft_markers(self.raw)
        inputs = {}
        for h in s.HYPOTHESES:
            horizon = h[-2]
            side = markers[h][0].side
            rows = tuple(o.Minute(o.START_SECONDS + i * o.MINUTE,
                                  1_000_000 + side * i * 10, 5)
                         for i in range(30 + horizon + 1))
            inputs[h] = (rows, markers[h])
        report = o.extract_draft(inputs)
        self.assertEqual([r["exclusions"]["disjoint"] for r in report["records"]], [1, 1])
        for h, record in zip(s.HYPOTHESES, report["records"]):
            day, = record["days"]
            self.assertEqual(day.signed_points_sum, h[-2] * 10)
            self.assertEqual(day.cost_points_sum, h[-1])
        self.assertIs(report["evaluation_authorized"], False)
        self.assertIs(report["execution_authorized"], False)
