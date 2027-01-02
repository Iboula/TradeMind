"""Mechanical full-family archive replay; no signal, score, market or registration."""
from datetime import timedelta
from pathlib import Path

import prospective_archive as archive
import prospective_quality as quality


def inspect_family(schedules, directories):
    """Require both frozen identities and every weekly archive exactly once.

    Output is a coverage ledger only. The supplied schedule and local archive
    digests cannot independently establish the source or time of collection.
    """
    return _inspect_family(schedules, directories, archive.verify_archive)


def _inspect_family(schedules, directories, replay):
    if set(schedules) != set(quality.HYPOTHESES) or set(directories) != set(quality.HYPOTHESES):
        raise ValueError("Both and only the frozen markets are required")
    calendars = {h: quality.calendar(schedules[h]) for h in quality.HYPOTHESES}
    gold, btc = (calendars[h][0] for h in quality.HYPOTHESES)
    if any(gold[t] != btc[t] for t in gold.keys() & btc.keys()):
        raise ValueError("Conflicting market clock")
    paths = set()
    for h in quality.HYPOTHESES:
        weeks = directories[h]
        if set(weeks) != set(range(quality.WEEKS)) or any(type(w) is not int for w in weeks):
            raise ValueError("All 26 weekly directories required per market")
        for week in range(quality.WEEKS):
            p = weeks[week]
            if not isinstance(p, Path) or p.is_symlink() or not p.is_dir():
                raise ValueError("Regular archive directory required")
            canonical = p.resolve()
            if canonical in paths:
                raise ValueError("Duplicate archive directory")
            paths.add(canonical)
    markets = []
    for h in quality.HYPOTHESES:
        first_static = None
        reports = []
        for week in range(quality.WEEKS):
            result = replay(directories[h][week], h, week, schedules[h])
            expected_day = (quality.START + timedelta(weeks=week)).isoformat()
            if (result["status"] != "mechanical_replay_passed"
                    or result["instrument"] != h[0] or result["week_start"] != expected_day
                    or result["calendar_sha256"] != calendars[h][1]
                    or any(result[k] is not False for k in ("registration_verified",
                        "provenance_verified", "fixed_end_verified", "execution_authorized"))):
                raise ValueError("Replay result does not match frozen scope")
            static = result["static_contract_sha256"]
            if not quality._is_sha(static):
                raise ValueError("Invalid static contract digest")
            if first_static is None:
                first_static = static
            elif static != first_static:
                raise ValueError("Static contract changed across archived weeks")
            reports.append({"week_start": expected_day, "rows": result["rows"],
                            "index_sha256": result["index_sha256"]})
        markets.append({"instrument": h[0], "broker_symbol": h[1],
                        "calendar_sha256": calendars[h][1],
                        "static_contract_sha256": first_static, "weeks": reports})
    return {"protocol": "prospective-archive-family-draft-v1",
            "status": "mechanical_family_replay_passed", "research_only": True,
            "archives_verified": len(paths), "registration_verified": False,
            "calendar_evidence_verified": False, "cost_evidence_verified": False,
            "provenance_verified": False, "fixed_end_verified": False,
            "evaluation_authorized": False, "execution_authorized": False,
            "markets": markets}
