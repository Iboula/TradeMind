"""Private draft bridge from replayed snapshots to evaluator input shapes.

No standalone CLI, live connector, scoring, external authorization or trusted
time. Exercise only synthetic archives until independent registration and the
reviewed end-only orchestration exist.
"""
from dataclasses import dataclass
from decimal import Decimal

import prospective_archive as archive
import prospective_archive_family as family
import prospective_observations as observations
import prospective_quality as quality


@dataclass(frozen=True)
class _MarketInput:
    instrument: str
    point: Decimal
    # Exact HistoricalBar constructor field order (spec 047).
    marker_rows: tuple[tuple[int, ...], ...]
    observation_rows: tuple[observations.Minute, ...]


def _prepare_draft_inputs(schedules, directories):
    """Return both markets only following complete 52-archive mechanical replay.

    The rows originate from the same verified raw bytes, not a second disk
    read. This private seam is not a gate, attestation, or operational runner.
    """
    rows = {h: [] for h in quality.HYPOTHESES}
    points = {}

    def replay(path, h, week, schedule):
        report, snapshot, point = archive._replay_archive(path, h, week, schedule)
        if len(snapshot) != report["rows"] or point <= 0:
            raise ValueError("Replay snapshot metadata mismatch")
        if h in points and points[h] != point:
            raise ValueError("Replay point changed")
        points[h] = point
        target = rows[h]
        for row in snapshot:
            if (len(row) != 8 or any(type(v) is not int for v in row)
                    or (target and row[0] <= target[-1][0])):
                raise ValueError("Invalid replay row identity or ordering")
            target.append(row)
        if len(target) > observations.MAX_ROWS:
            raise ValueError("Full market row bound exceeded")
        return report

    ledger = family._inspect_family(schedules, directories, replay)
    if ledger["archives_verified"] != 2 * quality.WEEKS:
        raise ValueError("Incomplete draft replay")
    markets = []
    for h, record in zip(quality.HYPOTHESES, ledger["markets"]):
        marker_rows = tuple(rows[h])
        if (record["instrument"] != h[0]
                or sum(w["rows"] for w in record["weeks"]) != len(marker_rows)):
            raise ValueError("Family row accounting mismatch")
        price_rows = tuple(observations.Minute(r[0], r[1], r[6]) for r in marker_rows)
        observations._validate(price_rows, ())
        markets.append(_MarketInput(h[0], points[h], marker_rows, price_rows))
    return ledger, tuple(markets)
