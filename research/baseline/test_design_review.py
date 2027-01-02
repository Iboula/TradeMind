import json
import unittest

import design_review as d


def raw(doc):
    return json.dumps(doc).encode()


def fixture(verdict="investigate"):
    ticket = {"ticket": "R01", "instrument": "XAUUSD", "feature_family": "volatility_regime",
              "horizon_minutes": 15, "status": {"investigate": "design_required", "reject": "rejected",
              "revise": "dissent_or_revision_required"}[verdict],
              "implementation_authorized": False, "execution_authorized": False,
              "protected_period_access": False, "required_design_fields": list(d.REQUIRED_FIELDS),
              "evidence": [{"candidate": "openai-1", "author": "openai", "hypothesis": "Synthetic hypothesis",
                            "falsification": "Synthetic falsification", "leakage_risk": "Synthetic leakage concern",
                            "review": {"id": "openai-1", "verdict": verdict, "reason": "Synthetic review",
                                       "required_test": "Synthetic test requirement"}}]}
    return {"protocol": "quant-lab-design-handoff-v1", "research_only": True,
            "execution_authorized": False, "automatic_promotion": False, "registration_verified": False,
            "debate_result_sha256": "1" * 64, "evidence_sha256": "2" * 64, "tickets": [ticket]}


def review(handoff, disposition="design_documented"):
    return {"protocol": "quant-lab-human-review-input-v1", "handoff_sha256": d.digest(raw(handoff)),
            "reviewer": "Synthetic reviewer", "decisions": [{"ticket": "R01", "disposition": disposition,
            "reason": "Synthetic review reason",
            "design": {k: "Synthetic design description" for k in d.FIELDS}
            if disposition == "design_documented" else {}}]}


class DesignReviewTests(unittest.TestCase):
    def test_complete_record_is_never_authority(self):
        handoff = fixture()
        report = d.review_packet(raw(handoff), raw(review(handoff)))
        self.assertEqual(report["records"][0]["disposition"], "design_documented")
        for key in ("implementation_authorized", "execution_authorized", "registration_verified",
                    "independence_verified", "reviewer_identity_verified", "protected_period_access",
                    "automatic_promotion", "source_provenance_verified"):
            self.assertIs(report[key], False)

    def test_rejected_and_dissent_cannot_be_documented(self):
        for verdict in ("reject", "revise"):
            handoff = fixture(verdict)
            with self.assertRaises(ValueError):
                d.review_packet(raw(handoff), raw(review(handoff)))
            self.assertEqual(d.review_packet(raw(handoff), raw(review(handoff, "reject")))
                             ["records"][0]["disposition"], "reject")

    def test_missing_and_extra_design_fields(self):
        handoff = fixture()
        for key in ("causal_formula", "broker_command"):
            doc = review(handoff)
            design = doc["decisions"][0]["design"]
            if key in design:
                del design[key]
            else:
                design[key] = "Unexpected text field"
            with self.assertRaises(ValueError):
                d.review_packet(raw(handoff), raw(doc))

    def test_binding_to_exact_bytes(self):
        handoff = fixture()
        with self.assertRaises(ValueError):
            d.review_packet(raw(handoff) + b" ", raw(review(handoff)))

    def test_missing_review_and_unknown_authority(self):
        handoff = fixture()
        doc = review(handoff)
        doc["decisions"] = []
        with self.assertRaises(ValueError):
            d.review_packet(raw(handoff), raw(doc))
        handoff["execution_authorized"] = True
        with self.assertRaises(ValueError):
            d.inspect_handoff(raw(handoff))

    def test_forged_status_and_duplicate_json_rejected(self):
        handoff = fixture("reject")
        handoff["tickets"][0]["status"] = "design_required"
        with self.assertRaises(ValueError):
            d.inspect_handoff(raw(handoff))
        with self.assertRaises(ValueError):
            d.load(b'{"x":1,"x":2}')


if __name__ == "__main__":
    unittest.main()
