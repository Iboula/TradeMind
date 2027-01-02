"""Offline design-review records; never an evaluator or authorization gate."""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import re
import sys

PROTOCOL = "quant-lab-independent-design-review-v1"
FIELDS = ("causal_formula", "signal_timing", "missing_data", "parameter_budget",
          "cost_and_risk", "benchmark_and_falsification", "future_only_validation")
REQUIRED_FIELDS = ["exact causal feature formula", "signal and entry/exit rules",
                   "data timing and missing-data policy", "fixed parameter budget and family size",
                   "cost model and risk feasibility", "benchmark and falsification criterion",
                   "independent future-only validation protocol"]
MAX_BYTES = 400_000
FEATURES = {"volatility_regime", "session_relative", "volume_relative", "liquidity_reentry",
            "trend_efficiency", "return_autocorrelation", "forecast_residual"}


def load(raw):
    if not isinstance(raw, bytes) or len(raw) > MAX_BYTES:
        raise ValueError("Invalid input size")
    def unique(pairs):
        doc = {}
        for key, value in pairs:
            if key in doc:
                raise ValueError("Duplicate key")
            doc[key] = value
        return doc
    def invalid(_):
        raise ValueError("Non-finite value")
    return json.loads(raw, object_pairs_hook=unique, parse_constant=invalid)


def exact(doc, fields):
    if not isinstance(doc, dict) or set(doc) != set(fields):
        raise ValueError("Unexpected fields")


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def text(value, maximum=2000):
    if (not isinstance(value, str) or not 12 <= len(value.strip()) <= maximum
            or any(ord(c) < 32 for c in value)):
        raise ValueError("Invalid review text")
    return value.strip()


def inspect_handoff(raw):
    """Inspect the *structure*, not the provenance, of spec 043 output."""
    doc = load(raw)
    exact(doc, ("protocol", "research_only", "execution_authorized", "automatic_promotion",
                "registration_verified", "debate_result_sha256", "evidence_sha256", "tickets"))
    if (doc["protocol"] != "quant-lab-design-handoff-v1" or doc["research_only"] is not True
            or any(doc[k] is not False for k in ("execution_authorized", "automatic_promotion",
                                                   "registration_verified"))):
        raise ValueError("Research-only handoff required")
    for key in ("debate_result_sha256", "evidence_sha256"):
        if not isinstance(doc[key], str) or not re.fullmatch(r"[0-9a-f]{64}", doc[key]):
            raise ValueError("Invalid digest")
    tickets = doc["tickets"]
    if not isinstance(tickets, list) or len(tickets) > 4:
        raise ValueError("Invalid ticket count")
    identities = set()
    candidates = set()
    for index, ticket in enumerate(tickets, 1):
        exact(ticket, ("ticket", "instrument", "feature_family", "horizon_minutes", "status",
                       "evidence", "required_design_fields", "implementation_authorized",
                       "execution_authorized", "protected_period_access"))
        if (ticket["ticket"] != f"R{index:02d}" or ticket["instrument"] not in ("XAUUSD", "BTCUSD")
                or ticket["feature_family"] not in FEATURES
                or type(ticket["horizon_minutes"]) is not int
                or ticket["horizon_minutes"] not in (15, 60, 240)
                or any(ticket[k] is not False for k in ("implementation_authorized",
                      "execution_authorized", "protected_period_access"))):
            raise ValueError("Invalid ticket")
        key = (ticket["instrument"], ticket["feature_family"], ticket["horizon_minutes"])
        if key in identities:
            raise ValueError("Duplicate ticket identity")
        identities.add(key)
        items = ticket["evidence"]
        if not isinstance(items, list) or not 1 <= len(items) <= 2:
            raise ValueError("Invalid evidence count")
        verdicts = set()
        authors = set()
        for item in items:
            exact(item, ("candidate", "author", "hypothesis", "falsification", "leakage_risk", "review"))
            author = item["author"]
            candidate = item["candidate"]
            if (author not in ("openai", "claude") or author in authors
                    or candidate not in (f"{author}-1", f"{author}-2") or candidate in candidates):
                raise ValueError("Invalid candidate identity")
            authors.add(author)
            candidates.add(candidate)
            for field in ("hypothesis", "falsification", "leakage_risk"):
                text(item[field], 360)
            review = item["review"]
            exact(review, ("id", "verdict", "reason", "required_test"))
            if review["id"] != candidate or review["verdict"] not in ("reject", "revise", "investigate"):
                raise ValueError("Invalid critique")
            text(review["reason"], 360)
            text(review["required_test"], 360)
            verdicts.add(review["verdict"])
        expected = ("design_required" if verdicts == {"investigate"} else
                    "rejected" if verdicts == {"reject"} else "dissent_or_revision_required")
        if ticket["status"] != expected:
            raise ValueError("Critique disposition mismatch")
        required = ticket["required_design_fields"]
        if required != REQUIRED_FIELDS:
            raise ValueError("Missing design requirements")
    return tickets


def review_packet(handoff_raw, review_raw):
    tickets = inspect_handoff(handoff_raw)
    review = load(review_raw)
    exact(review, ("protocol", "handoff_sha256", "reviewer", "decisions"))
    if review["protocol"] != "quant-lab-human-review-input-v1" or review["handoff_sha256"] != digest(handoff_raw):
        raise ValueError("Review is not bound to this handoff")
    reviewer = text(review["reviewer"], 120)
    decisions = review["decisions"]
    if not isinstance(decisions, list) or len(decisions) != len(tickets):
        raise ValueError("Every ticket requires a decision")
    by_id = {t["ticket"]: t for t in tickets}
    records = []
    for entry in decisions:
        exact(entry, ("ticket", "disposition", "reason", "design"))
        ticket = by_id.pop(entry["ticket"], None)
        if ticket is None:
            raise ValueError("Unknown or duplicate review ticket")
        disposition = entry["disposition"]
        if disposition not in ("reject", "revise", "design_documented"):
            raise ValueError("Unknown review disposition")
        design = entry["design"]
        if disposition == "design_documented":
            if ticket["status"] != "design_required":
                raise ValueError("Dissent or rejection cannot be cleared by this record")
            exact(design, FIELDS)
            design = {k: text(design[k]) for k in FIELDS}
        elif design != {}:
            raise ValueError("Rejected or revision records must not carry a design")
        records.append({"ticket": ticket["ticket"], "source_status": ticket["status"],
                        "disposition": disposition, "reason": text(entry["reason"]), "design": design})
    return {"protocol": PROTOCOL, "research_only": True, "reviewer_claim": reviewer,
            "reviewer_identity_verified": False, "independence_verified": False,
            "source_provenance_verified": False, "registration_verified": False,
            "implementation_authorized": False, "execution_authorized": False,
            "protected_period_access": False, "automatic_promotion": False,
            "handoff_sha256": digest(handoff_raw), "review_sha256": digest(review_raw),
            "records": sorted(records, key=lambda r: r["ticket"])}


def bounded(path):
    if path.is_symlink() or not path.is_file():
        raise ValueError("Require regular input file")
    with path.open("rb") as handle:
        return handle.read(MAX_BYTES + 1)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--handoff", type=Path)
    p.add_argument("--review", type=Path)
    p.add_argument("--output", type=Path)
    args = p.parse_args()
    if not any((args.handoff, args.review, args.output)):
        print(json.dumps({"protocol": PROTOCOL, "research_only": True,
                          "execution_authorized": False, "external_calls": False}))
        return 0
    if not all((args.handoff, args.review, args.output)):
        p.error("Provide handoff, review and output together")
    try:
        root = (Path(__file__).resolve().parents[2] / "data").resolve()
        supplied = (args.handoff, args.review, args.output)
        if any(x.is_symlink() or not x.resolve().is_relative_to(root) or x.resolve() == root for x in supplied):
            raise ValueError("Use ignored data storage")
        report = review_packet(bounded(args.handoff), bounded(args.review))
        with args.output.open("x", encoding="utf-8") as handle:
            json.dump(report, handle, sort_keys=True, indent=2, allow_nan=False)
            handle.write("\n")
        return 0
    except (OSError, ValueError, TypeError, KeyError) as exc:
        print(f"REFUSED: {type(exc).__name__}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
