import copy
import unittest

import prospective_registration_packet as p


class RegistrationPacketTests(unittest.TestCase):
    def setUp(self):
        self.sources = {k: ("Synthetic source " + k).encode() for k in p.SOURCE_PATHS}
        self.evidence = {k: ("Synthetic evidence " + k).encode() for k in p.EVIDENCE_NAMES}
        self.sha = "a" * 40
        self.time = "2027-01-02T12:00:00Z"

    def build(self):
        return p.build_draft_packet(self.sha, self.time, self.sources, self.evidence)

    def test_deterministic_commit_and_inventory(self):
        packet = self.build()
        self.sources = dict(reversed(list(self.sources.items())))
        self.evidence = dict(reversed(list(self.evidence.items())))
        self.assertEqual(packet, self.build())
        check = p.verify_draft_packet(packet, self.sha, self.time, self.sources, self.evidence)
        self.assertIs(check["local_consistency_verified"], True)
        self.assertEqual(len(packet["manifest_sha256"]), 64)
        for k in ("registration_verified", "anchor_verified", "collection_authorized",
                  "evaluation_authorized", "execution_authorized", "evidence_provenance_verified"):
            self.assertIs(packet["manifest"][k], False)
            self.assertIs(check[k], False)

    def test_missing_or_extra_inventory_rejected(self):
        key = p.SOURCE_PATHS[0]
        del self.sources[key]
        with self.assertRaises(ValueError):
            self.build()
        self.sources[key] = b"synthetic"
        self.evidence["unreviewed-extra"] = b"extra"
        with self.assertRaises(ValueError):
            self.build()

    def test_strict_bound_and_type(self):
        for invalid in (b"", "not bytes", b"x"*(p.MAX_EVIDENCE+1)):
            self.evidence[p.EVIDENCE_NAMES[0]] = invalid
            with self.assertRaises(ValueError):
                self.build()

    def test_timestamp_must_precede_conservative_deadline(self):
        for t in ("2027-01-10T10:00:00Z", "2027-01-11T00:00:00Z", "2027-01-02",
                  "2027-01-02T12:00:00-05:00"):
            self.time = t
            with self.assertRaises(ValueError):
                self.build()
        self.time = "2027-01-10T09:59:59Z"
        self.assertEqual(self.build()["manifest"]["conservative_anchor_deadline_utc"],
                         "2027-01-10T10:00:00+00:00")

    def test_tampered_claim_bytes_and_authority(self):
        packet = self.build()
        for value in (True, 0):
            modified = copy.deepcopy(packet)
            modified["manifest"]["registration_verified"] = value
            with self.assertRaises(ValueError):
                p.verify_draft_packet(modified, self.sha, self.time, self.sources, self.evidence)
        self.sources[p.SOURCE_PATHS[0]] += b" changed"
        with self.assertRaises(ValueError):
            p.verify_draft_packet(packet, self.sha, self.time, self.sources, self.evidence)
        self.sha = "invalid-sha"
        with self.assertRaises(ValueError):
            self.build()


if __name__ == "__main__":
    unittest.main()
