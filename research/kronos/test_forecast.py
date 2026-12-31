import hashlib
import json
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path

import forecast


class KronosCausalityTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.payload = self.root / "bars.csv.gz"
        self.payload.write_bytes(b"test")
        self.manifest = self.root / "bars.manifest.json"
        self.metadata = {
            "schema_version": 1, "dataset": "bars", "instrument": "BTCUSD", "broker_symbol": "BTCUSD",
            "source": {"account": "demo"}, "time_basis": "broker_server_time",
            "timeframe": "M1", "price_unit": "points", "point": "0.1",
            "requested_from": "2026-01-01T00:00:00Z",
            "requested_to": "2026-09-01T00:00:00Z", "file": self.payload.name,
            "sha256": hashlib.sha256(b"test").hexdigest()
        }

    def write(self):
        self.manifest.write_text(json.dumps(self.metadata), encoding="utf-8")

    def test_replay_expiry_is_fixed_and_latency_is_explicit(self):
        origin = datetime(2026, 1, 1, 12, tzinfo=timezone.utc)
        self.assertEqual(forecast.replay_times(origin, 15),
                         ("2026-01-01T12:00:00Z", "2026-01-01T12:15:00Z", "2026-01-01T13:00:00Z"))
        self.assertEqual(forecast.replay_times(origin, 45)[1], "2026-01-01T12:45:00Z")
        with self.assertRaises(ValueError):
            forecast.replay_times(origin, 0)
        with self.assertRaisesRegex(ValueError, "reserved"):
            forecast.replay_times(forecast.UTC_END - timedelta(hours=1), 15)
        with self.assertRaisesRegex(ValueError, "ambiguous"):
            forecast.replay_times(datetime(2025, 11, 2, 5, tzinfo=timezone.utc), 15)

    def test_snapshot_pin_detects_file_and_path_changes(self):
        directory = self.root / "model"
        directory.mkdir()
        artifact = directory / "weights"
        artifact.write_bytes(b"weights")
        digest = forecast.snapshot_hash(directory)
        forecast.require_snapshot(directory, digest)
        artifact.write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "snapshot hash mismatch"):
            forecast.require_snapshot(directory, digest)
        artifact.write_bytes(b"weights")
        artifact.rename(directory / "other")
        with self.assertRaisesRegex(ValueError, "snapshot hash mismatch"):
            forecast.require_snapshot(directory, digest)

    def test_source_pin_refuses_non_commit_before_git(self):
        with self.assertRaisesRegex(ValueError, "exact lower-case Git commit"):
            forecast.require_commit(self.root, "main")

    def test_manifest_uses_actual_point_and_refuses_tampering(self):
        self.write()
        payload, point, _, _ = forecast.research_manifest(self.manifest)
        self.assertEqual(payload, self.payload)
        self.assertEqual(point, 0.1)
        self.payload.write_bytes(b"tampered")
        with self.assertRaisesRegex(ValueError, "hash mismatch"):
            forecast.research_manifest(self.manifest)

    def test_mixed_export_rejected_before_opening_payload(self):
        self.payload.unlink()
        self.metadata["requested_to"] = "2026-09-02T00:00:00Z"
        self.write()
        with self.assertRaisesRegex(ValueError, "reserved period"):
            forecast.research_manifest(self.manifest)

    def test_reject_wrong_instrument_or_real_account(self):
        self.metadata["instrument"] = "XAUUSD"
        self.write()
        with self.assertRaisesRegex(ValueError, "BTCUSD demo"):
            forecast.research_manifest(self.manifest)
        self.metadata["instrument"] = "BTCUSD"
        self.metadata["source"]["account"] = "real"
        self.write()
        with self.assertRaisesRegex(ValueError, "BTCUSD demo"):
            forecast.research_manifest(self.manifest)

    def test_exact_closed_windows_never_consume_future_or_gap(self):
        t = datetime(2026, 1, 1, 12, tzinfo=timezone.utc)
        step = timedelta(minutes=15)
        index = [t - 3 * step, t - 2 * step, t - step, t, t + step]
        self.assertEqual(list(forecast.complete_windows(index, [t], 3)), [(t, 2)])
        self.assertEqual(list(forecast.complete_windows(index[:3], [t], 3)), [(t, 2)])
        self.assertEqual(list(forecast.complete_windows([t - 4 * step, t - 3 * step, t - step, t], [t], 3)), [])
        self.assertEqual(list(forecast.complete_windows(index[:2], [t], 3)), [])


if __name__ == "__main__":
    unittest.main()
