"""Only artificial terminals and temporary archive paths."""
import json
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path

import prospective_archive_family as family
import prospective_capture as capture
import prospective_draft_inputs as bridge
import prospective_quality as q
from test_prospective_archive_family import WeekTerminal
from test_prospective_quality import schedule


class DraftInputTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        self.schedules = {h: schedule() for h in q.HYPOTHESES}
        self.paths = {h: {} for h in q.HYPOTHESES}
        for h in q.HYPOTHESES:
            for w in range(q.WEEKS):
                folder = root / f"{h[0]}-{w:02d}"
                now = datetime.combine(q.START + timedelta(weeks=w+1, days=1),
                                       datetime.min.time(), timezone.utc)
                record = capture.capture_week(WeekTerminal(h, w), h, w,
                                              self.schedules[h], now=lambda: now)
                capture.archive_capture(folder, record)
                self.paths[h][w] = folder

    def test_complete_family_same_rows_for_both_input_shapes(self):
        ledger, markets = bridge._prepare_draft_inputs(self.schedules, self.paths)
        self.assertEqual(ledger, family.inspect_family(self.schedules, self.paths))
        self.assertEqual([m.instrument for m in markets], ["XAUUSD", "BTCUSD"])
        self.assertEqual([len(m.marker_rows) for m in markets], [260, 260])
        for market in markets:
            self.assertGreater(market.point, 0)
            for bar, observation in zip(market.marker_rows, market.observation_rows):
                self.assertEqual((bar[0], bar[1], bar[6]),
                                 (observation.timestamp, observation.open_points, observation.spread_points))
            self.assertEqual(sorted(set(r[0] for r in market.marker_rows)),
                             [r[0] for r in market.marker_rows])
        self.assertIs(ledger["evaluation_authorized"], False)
        self.assertIs(ledger["execution_authorized"], False)
        self.assertNotIn("marker_rows", json.dumps(ledger))

    def test_last_archive_failure_refuses_complete_input(self):
        (self.paths[q.BTC][25] / "complete.json").unlink()
        with self.assertRaises(ValueError):
            bridge._prepare_draft_inputs(self.schedules, self.paths)

    def test_duplicate_directory_refused(self):
        self.paths[q.BTC][25] = self.paths[q.GOLD][0]
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            bridge._prepare_draft_inputs(self.schedules, self.paths)
