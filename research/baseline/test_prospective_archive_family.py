import json
import tempfile
import unittest
from dataclasses import replace
from datetime import datetime, timedelta, timezone
from pathlib import Path
from decimal import Decimal
from unittest.mock import patch

import prospective_archive_family as family
import prospective_capture as capture
import prospective_quality as q
from test_prospective_capture import FakeTerminal
from test_prospective_quality import schedule


class WeekTerminal(FakeTerminal):
    def __init__(self, h, week):
        super().__init__()
        self.spec.name = h[1]
        self.offset = timedelta(weeks=week)

    def rates_range(self, symbol, timeframe, start, end):
        rows = super().rates_range(symbol, timeframe, start-self.offset, end-self.offset)
        return [{**r, "time": r["time"] + int(self.offset.total_seconds())} for r in rows]


class ArchiveFamilyTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.schedules = {h: schedule() for h in q.HYPOTHESES}
        self.paths = {h: {w: self.root / f"{h[0]}-{w:02d}" for w in range(q.WEEKS)}
                      for h in q.HYPOTHESES}
        for h in q.HYPOTHESES:
            for w in range(q.WEEKS):
                self.paths[h][w].mkdir()

    def synthetic_result(self, path, h, week, sched):
        return {"status": "mechanical_replay_passed", "instrument": h[0],
                "week_start": (q.START + timedelta(weeks=week)).isoformat(),
                "calendar_sha256": q.calendar(sched)[1], "rows": 10,
                "static_contract_sha256": "a"*64, "index_sha256": "b"*64,
                "registration_verified": False, "provenance_verified": False,
                "fixed_end_verified": False, "execution_authorized": False}

    def test_real_full_family_replay_synthetic_archives(self):
        for h in q.HYPOTHESES:
            for week, folder in self.paths[h].items():
                folder.rmdir()
                now = datetime.combine(q.START+timedelta(weeks=week+1, days=1),
                                       datetime.min.time(), timezone.utc)
                record = capture.capture_week(WeekTerminal(h, week), h, week,
                                              self.schedules[h], now=lambda: now)
                capture.archive_capture(folder, record)
        report = family.inspect_family(self.schedules, self.paths)
        self.assertEqual(report["archives_verified"], 52)
        self.assertEqual(sum(w["rows"] for m in report["markets"] for w in m["weeks"]), 520)
        for key in ("registration_verified", "fixed_end_verified", "evaluation_authorized",
                    "execution_authorized", "provenance_verified", "calendar_evidence_verified",
                    "cost_evidence_verified"):
            self.assertIs(report[key], False)
        self.assertNotIn('"net_points"', json.dumps(report))
        (self.paths[q.BTC][25]/"complete.json").unlink()
        with self.assertRaises(ValueError):
            family.inspect_family(self.schedules, self.paths)

    def test_incomplete_or_duplicate_fails_before_replay(self):
        with patch.object(family.archive, "verify_archive") as verify:
            original = self.paths[q.GOLD][0]
            self.paths[q.GOLD][0] = self.paths[q.BTC][0]
            with self.assertRaisesRegex(ValueError, "Duplicate"):
                family.inspect_family(self.schedules, self.paths)
            self.paths[q.GOLD][0] = original
            del self.paths[q.BTC][25]
            with self.assertRaisesRegex(ValueError, "26 weekly"):
                family.inspect_family(self.schedules, self.paths)
            verify.assert_not_called()

    def test_conflicting_clock(self):
        self.schedules[q.BTC] = tuple(replace(d, sessions=tuple(replace(s, utc_offset_minutes=180)
            for s in d.sessions)) for d in self.schedules[q.BTC])
        with self.assertRaisesRegex(ValueError, "clock"):
            family.inspect_family(self.schedules, self.paths)

    def test_static_contract_drift(self):
        def drift(path, h, week, sched):
            out = self.synthetic_result(path, h, week, sched)
            if week == 25:
                out["static_contract_sha256"] = "c"*64
            return out
        with patch.object(family.archive, "verify_archive", side_effect=drift):
            with self.assertRaisesRegex(ValueError, "Static contract"):
                family.inspect_family(self.schedules, self.paths)

    def test_static_fingerprint_is_exact_and_decimal_spelling_independent(self):
        fp = family.archive._static_digest
        self.assertEqual(fp((Decimal("100"), Decimal("0.010"))),
                         fp((Decimal("1E+2"), Decimal("0.01"))))
        self.assertNotEqual(fp((Decimal("100"),)), fp((Decimal("101"),)))
        self.assertNotEqual(fp((Decimal("1.000000000000000000000000000001"),)),
                            fp((Decimal("1"),)))

    def test_replay_claim_cannot_grant_permission(self):
        def bad(path, h, week, sched):
            out = self.synthetic_result(path, h, week, sched)
            out["execution_authorized"] = True
            return out
        with patch.object(family.archive, "verify_archive", side_effect=bad):
            with self.assertRaisesRegex(ValueError, "frozen scope"):
                family.inspect_family(self.schedules, self.paths)


if __name__ == "__main__":
    unittest.main()
