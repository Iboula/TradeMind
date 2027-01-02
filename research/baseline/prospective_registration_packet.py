"""Draft pre-registration digest packet; no attestation, registration or evaluation."""
from datetime import datetime, timedelta, timezone
import hashlib
import json
import re

PROTOCOL = "prospective-registration-packet-draft-v1"
START = datetime(2027, 1, 11, tzinfo=timezone.utc)
END = datetime(2027, 7, 12, tzinfo=timezone.utc)
# Calendar contract permits server UTC offset up to +14h. This conservative
# deadline is before *any* allowed server-time observation, not a trusted clock.
ANCHOR_DEADLINE = START - timedelta(hours=14)
MAX_SOURCE = 2_000_000
MAX_EVIDENCE = 8_000_000
SOURCE_PATHS = (
    "research/baseline/prospective-signal-proposal.json",
    "research/baseline/check_prospective_proposal.py",
    "research/baseline/prospective_statistics.py",
    "research/baseline/prospective_quality.py",
    "research/baseline/prospective_capture.py",
    "research/baseline/prospective_archive.py",
    "research/baseline/prospective_archive_family.py",
    "research/baseline/prospective_observations.py",
    "research/baseline/prospective_synthetic_evaluation.py",
    "src/TradeMind.Backtesting.Application/BarStrategy.cs",
    "src/TradeMind.Backtesting.Application/Strategies/ResearchStrategies.cs",
    "src/TradeMind.Backtesting.Application/Strategies/ReferenceStrategies.cs",
    "src/TradeMind.Backtesting.Application/Validation/ProspectiveDirectionMarkers.cs",
    "specs/035-prospective-signal-proposal/spec.md",
    "specs/036-prospective-statistical-core/spec.md",
    "specs/037-prospective-data-quality/spec.md",
    "specs/038-prospective-capture/spec.md",
    "specs/040-prospective-archive-replay/spec.md",
    "specs/045-prospective-archive-family/spec.md",
    "specs/046-prospective-observation-kernel/spec.md",
    "specs/047-prospective-causal-markers/spec.md",
    "specs/048-prospective-synthetic-evaluation/spec.md",
)
EVIDENCE_NAMES = (
    "original_historical_stress_report",
    "independently_reviewed_gold_calendar",
    "independently_reviewed_btc_calendar",
    "broker_clock_and_quote_basis",
    "commission_spread_slippage_and_currency_basis",
    "broker_contract_and_symbol_identity",
    "independent_protocol_and_causality_review",
    "verified_runtime_and_build_manifest",
    "independent_capture_and_provenance_review",
    "independent_end_only_evaluator_review",
)


def _digest(raw):
    return hashlib.sha256(raw).hexdigest()


def _canonical(doc):
    return json.dumps(doc, sort_keys=True, separators=(",", ":"), ensure_ascii=True,
                      allow_nan=False).encode("ascii")


def _inventory(items, expected, limit):
    if type(items) is not dict or set(items) != set(expected):
        raise ValueError("Missing or unexpected packet component")
    records = []
    for name in sorted(expected):
        raw = items[name]
        if type(raw) is not bytes or not 0 < len(raw) <= limit:
            raise ValueError("Nonempty bounded bytes required per packet component")
        records.append({"name": name, "sha256": _digest(raw), "bytes": len(raw)})
    return records


def build_draft_packet(commit_sha, prepared_at_utc, sources, evidence):
    """Bind exact supplied bytes; do not assert commit, time, or evidence authentic.

    This inventory is not complete registration: reviewed final evaluator,
    transitive runtime/build and independent timestamped anchor are required.
    No files, secrets, data source, network or model calls occur here.
    """
    if type(commit_sha) is not str or not re.fullmatch(r"[0-9a-f]{40}", commit_sha):
        raise ValueError("Exact Git commit identity claim required")
    if type(prepared_at_utc) is not str or not re.fullmatch(
            r"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z", prepared_at_utc):
        raise ValueError("Explicit UTC second required")
    prepared = datetime.fromisoformat(prepared_at_utc.replace("Z", "+00:00"))
    if prepared >= ANCHOR_DEADLINE:
        raise ValueError("Draft has missed its earliest possible start; issue a new window")
    source_records = _inventory(sources, SOURCE_PATHS, MAX_SOURCE)
    evidence_records = _inventory(evidence, EVIDENCE_NAMES, MAX_EVIDENCE)
    manifest = {
        "protocol": PROTOCOL, "research_only": True,
        "status": "draft_needs_final_evaluator_and_independent_anchor",
        "commit_sha_claim": commit_sha, "prepared_at_utc_claim": prepared_at_utc,
        "window_start_server_day": START.date().isoformat(),
        "window_end_exclusive_server_day": END.date().isoformat(),
        "conservative_anchor_deadline_utc": ANCHOR_DEADLINE.isoformat(),
        "sources": source_records, "evidence": evidence_records,
        "source_commit_verified": False, "source_inventory_complete_verified": False,
        "clock_verified": False, "reviewer_identity_verified": False,
        "independence_verified": False, "evidence_provenance_verified": False,
        "final_evaluator_verified": False, "anchor_verified": False,
        "registration_verified": False, "collection_authorized": False,
        "evaluation_authorized": False, "execution_authorized": False,
    }
    return {"manifest": manifest, "manifest_sha256": _digest(_canonical(manifest))}


def verify_draft_packet(packet, commit_sha, prepared_at_utc, sources, evidence):
    """Detect local byte changes only. No independent proof or authorization."""
    expected = build_draft_packet(commit_sha, prepared_at_utc, sources, evidence)
    if type(packet) is not dict or _canonical(packet) != _canonical(expected):
        raise ValueError("Draft packet differs from supplied component bytes or claims")
    return {"protocol": "prospective-registration-packet-check-v1",
            "manifest_sha256": expected["manifest_sha256"],
            "local_consistency_verified": True, "source_commit_verified": False,
            "evidence_provenance_verified": False, "anchor_verified": False,
            "registration_verified": False, "collection_authorized": False,
            "evaluation_authorized": False, "execution_authorized": False}
