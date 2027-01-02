import json
import tempfile
import unittest
from datetime import datetime, timezone
from pathlib import Path

import prospective_archive as archive
import prospective_capture as capture
import prospective_quality as q
from test_prospective_capture import FakeTerminal
from test_prospective_quality import schedule


class ArchiveReplayTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = Path(tmp.name) / "week"
        result = capture.capture_week(FakeTerminal(), q.GOLD, 0, schedule(),
                                      now=lambda: datetime(2027, 1, 19, tzinfo=timezone.utc))
        capture.archive_capture(self.folder, result)

    def verify(self):
        return archive.verify_archive(self.folder, q.GOLD, 0, schedule())

    def rewrite_evidence(self, mutation):
        path = self.folder / "raw-evidence.json"
        doc = json.loads(path.read_bytes())
        mutation(doc)
        path.write_bytes(capture._json(doc))
        index = self.folder / "complete.json"
        d = json.loads(index.read_bytes())
        d["files"][path.name] = q._digest(path.read_bytes())
        index.write_bytes(capture._json(d))

    def test_exact_replay(self):
        result = self.verify()
        self.assertEqual(result["rows"], 10)
        self.assertEqual(result["status"], "mechanical_replay_passed")
        self.assertFalse(result["registration_verified"])
        self.assertFalse(result["execution_authorized"])

    def test_digest_or_missing_marker_fails(self):
        path = self.folder / "raw-evidence.json"
        path.write_bytes(path.read_bytes()+b" ")
        with self.assertRaisesRegex(ValueError, "digest"):
            self.verify()
        (self.folder / "complete.json").unlink()
        with self.assertRaisesRegex(ValueError, "member"):
            self.verify()

    def test_rehashed_tamper_fails_replay(self):
        def mutation(doc):
            window = doc["raw_windows"][0]
            window["rows"][1][4] = "1.04"
            window["rows_sha256"] = q._digest(capture._json(window["rows"]))
        self.rewrite_evidence(mutation)
        with self.assertRaisesRegex(ValueError, "does not reproduce"):
            self.verify()

    def test_rehashed_boundary_tamper_fails(self):
        def mutation(doc):
            window = doc["raw_windows"][1]
            window["rows"][0][4] = "1.04"
            window["rows_sha256"] = q._digest(capture._json(window["rows"]))
        self.rewrite_evidence(mutation)
        with self.assertRaisesRegex(ValueError, "boundary"):
            self.verify()

    def test_changed_calendar_or_start_refused(self):
        self.rewrite_evidence(lambda doc: doc.update(calendar_sha256="b"*64))
        with self.assertRaisesRegex(ValueError, "identity"):
            self.verify()


if __name__ == "__main__":
    unittest.main()
