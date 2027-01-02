"""Synthetic integration of the prospective kernels. Never an operational runner.

Only internally generated artificial bars and direction fixtures are evaluated.
There is no input path, terminal, external data, provider, or authorization hook.
"""
from __future__ import annotations

import json

import prospective_observations as observations
import prospective_statistics as statistics

MARKER_PROTOCOL = "prospective-causal-marker-draft-v1"
FIXTURE_PROTOCOL = "prospective-synthetic-evaluation-v1"
FLAGS = ("coverage_verified", "independent_causality_verified", "registration_verified",
         "fixed_end_verified", "evaluation_authorized", "execution_authorized")
MARKET_KEYS = {"instrument", "strategy", "horizon_minutes", "spread_floor_points",
               "markers", "signals", "skipped_after_gap"}
MAX_MARKERS = observations.MAX_ROWS // 15


def _json_object(raw):
    if type(raw) is not bytes or len(raw) > 4_000_000:
        raise ValueError("Bounded marker JSON required")
    def unique(pairs):
        doc = {}
        for key, value in pairs:
            if key in doc:
                raise ValueError("Duplicate marker key")
            doc[key] = value
        return doc
    def reject(_):
        raise ValueError("Non-finite marker value")
    return json.loads(raw, object_pairs_hook=unique, parse_constant=reject)


def parse_draft_markers(raw):
    """Strict snake_case serialization contract for spec 047; not provenance.

    This parser is usable in synthetic contract tests. It never opens data or
    accepts a marker report as proof it came from the frozen .NET strategies.
    """
    doc = _json_object(raw)
    if (type(doc) is not dict or set(doc) != {"protocol", "research_only", "markets", *FLAGS}
            or doc["protocol"] != MARKER_PROTOCOL or doc["research_only"] is not True
            or any(doc[k] is not False for k in FLAGS)
            or type(doc["markets"]) is not list or len(doc["markets"]) != len(statistics.HYPOTHESES)):
        raise ValueError("Research-only marker envelope required")
    result = {}
    for h, market in zip(statistics.HYPOTHESES, doc["markets"]):
        if (type(market) is not dict or set(market) != MARKET_KEYS
                or (market["instrument"], market["strategy"], market["horizon_minutes"],
                    market["spread_floor_points"]) != (h[0], h[2], h[4], h[5])
                or any(type(market[k]) is not int for k in ("signals", "skipped_after_gap",
                        "horizon_minutes", "spread_floor_points"))
                or not 0 <= market["skipped_after_gap"] <= market["signals"] <= MAX_MARKERS
                or type(market["markers"]) is not list
                or len(market["markers"]) != market["signals"] - market["skipped_after_gap"]):
            raise ValueError("Invalid or reordered market marker identity")
        markers = []
        for item in market["markers"]:
            if type(item) is not dict or set(item) != {"entry_timestamp", "side"}:
                raise ValueError("Invalid marker fields")
            markers.append(observations.Direction(item["entry_timestamp"], item["side"]))
        observations._validate([], markers)
        result[h] = tuple(markers)
    return result


def synthetic_fixture():
    """Only deliberately fabricated one-session-per-week prices and markers."""
    bars = {}
    markets = []
    for h in statistics.HYPOTHESES:
        horizon, floor = h[-2:]
        rows = []
        markers = []
        # Ten non-overlapping observations across two sessions per week.
        # Five per session for both instruments keeps paired counts identical.
        for week in range(statistics.WEEKS):
            for day in (0, 1):
                base = observations.START_SECONDS + (week * 7 + day) * observations.DAY
                session_end = 15 + 5 * horizon
                for minute in range(session_end + 1):
                    # Intentionally monotone artificial prices; no market evidence.
                    rows.append(observations.Minute(base + minute * 60, 1_000_000 + minute * 100, floor))
                for offset in range(5):
                    markers.append({"entry_timestamp": base + (15 + offset * horizon) * 60, "side": 1})
        bars[h] = tuple(rows)
        markets.append({"instrument": h[0], "strategy": h[2], "horizon_minutes": horizon,
                        "spread_floor_points": floor, "markers": markers, "signals": len(markers),
                        "skipped_after_gap": 0})
    doc = {"protocol": MARKER_PROTOCOL, "research_only": True, "markets": markets,
           **{key: False for key in FLAGS}}
    return bars, json.dumps(doc, sort_keys=True, separators=(",", ":")).encode()


def run_synthetic():
    """Evaluate the fixed synthetic fixture only; no arguments or file I/O."""
    bars, marker_raw = synthetic_fixture()
    markers = parse_draft_markers(marker_raw)
    observation_report = observations.extract_draft({h: (bars[h], markers[h]) for h in statistics.HYPOTHESES})
    rows = {}
    counts = []
    for h, record in zip(statistics.HYPOTHESES, observation_report["records"]):
        n = sum(day.observations for day in record["days"])
        if n != record["exclusions"]["disjoint"] or sum(record["exclusions"].values()) != record["signals"]:
            raise ValueError("Observation accounting identity mismatch")
        rows[h] = record["days"]
        counts.append({"instrument": h[0], "observations": n,
                       "exclusions": record["exclusions"]})
    # Intentionally keep the artificial performance values inside this test
    # harness, rather than presenting them as actual research findings.
    scored = statistics.evaluate_kernel(rows)
    return {"protocol": FIXTURE_PROTOCOL, "synthetic_only": True, "research_only": True,
            "market_data_accessed": False, "model_calls": 0,
            "registration_verified": False, "provenance_verified": False,
            "coverage_verified": False, "cost_evidence_verified": False,
            "fixed_end_verified": False, "evaluation_authorized": False,
            "execution_authorized": False, "counts": counts,
            "synthetic_kernel_statuses": [r["status"] for r in scored["results"]]}
