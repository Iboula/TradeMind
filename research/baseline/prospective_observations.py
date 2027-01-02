"""Draft pure observation accounting for spec 035.

No I/O, strategy implementation, scoring, collection or registration. Use
synthetic fixtures only until an independently reviewed end-only runner exists.
Inputs are server-clock integer M1 price points and unverified direction markers.
"""
from dataclasses import dataclass
from datetime import date, timedelta

from prospective_statistics import START, END, HYPOTHESES, Day

EPOCH = date(1970, 1, 1)
MINUTE = 60
DECISION = 900
DAY = 86400
START_SECONDS = (START - EPOCH).days * DAY
END_SECONDS = (END - EPOCH).days * DAY
MAX_ROWS = (END - START).days * 1440


@dataclass(frozen=True)
class Minute:
    timestamp: int
    open_points: int
    spread_points: int


@dataclass(frozen=True)
class Direction:
    entry_timestamp: int  # close of previous complete M15 decision
    side: int  # +1 long or -1 short; not an order


def _validate(rows, markers):
    if not isinstance(rows, (list, tuple)) or len(rows) > MAX_ROWS:
        raise ValueError("Bounded M1 sequence required")
    if not isinstance(markers, (list, tuple)) or len(markers) > MAX_ROWS // 15:
        raise ValueError("Bounded direction sequence required")
    previous = START_SECONDS - MINUTE
    for row in rows:
        if (type(row) is not Minute or type(row.timestamp) is not int or row.timestamp % MINUTE
                or not START_SECONDS <= row.timestamp < END_SECONDS or row.timestamp <= previous
                or type(row.open_points) is not int or not 0 < row.open_points < 10**18
                or type(row.spread_points) is not int or not 0 < row.spread_points < 10**18):
            raise ValueError("Invalid sorted M1 point observation")
        previous = row.timestamp
    previous = START_SECONDS - DECISION
    for marker in markers:
        if (type(marker) is not Direction or type(marker.entry_timestamp) is not int
                or marker.entry_timestamp % DECISION
                or not START_SECONDS + DECISION <= marker.entry_timestamp < END_SECONDS
                or marker.entry_timestamp <= previous
                or type(marker.side) is not int or marker.side not in (-1, 1)):
            raise ValueError("Invalid sorted direction identity")
        previous = marker.entry_timestamp


def _one(hypothesis, rows, markers):
    horizon, floor = hypothesis[-2:]
    index = {r.timestamp: i for i, r in enumerate(rows)}
    reasons = {k: 0 for k in ("incomplete_decision", "missing_entry", "tail",
                              "gap", "cross_server_day", "overlap", "disjoint")}
    daily = {}
    last_exit = START_SECONDS
    for marker in markers:
        t, side = marker.entry_timestamp, marker.side
        # The aligned preceding 15 M1 rows must all exist. If the entry exists,
        # the bar immediately preceding it is also required, rejecting stale gaps.
        if any(t - j * MINUTE not in index for j in range(1, 16)):
            reasons["incomplete_decision"] += 1
            continue
        entry_i = index.get(t)
        if entry_i is None:
            reasons["missing_entry"] += 1
            continue
        exit_time = t + horizon * MINUTE
        if exit_time >= END_SECONDS or exit_time > rows[-1].timestamp:
            reasons["tail"] += 1
            continue
        exit_i = entry_i + horizon
        # Strictly increasing, aligned M1 timestamps and the exact index/time
        # distance jointly imply there is no missing intermediate observation.
        if exit_i >= len(rows) or rows[exit_i].timestamp != exit_time:
            reasons["gap"] += 1
            continue
        if t // DAY != exit_time // DAY:
            reasons["cross_server_day"] += 1
            continue
        if t < last_exit:
            reasons["overlap"] += 1
            continue
        entry, exit = rows[entry_i], rows[exit_i]
        signed = side * (exit.open_points - entry.open_points)
        cost = max(floor, entry.spread_points if side == 1 else exit.spread_points)
        day = EPOCH + timedelta(days=t // DAY)
        n, gross, spread = daily.get(day, (0, 0, 0))
        daily[day] = (n + 1, gross + signed, spread + cost)
        reasons["disjoint"] += 1
        last_exit = exit_time
    return [Day(day, *values) for day, values in sorted(daily.items())], reasons


def extract_draft(inputs):
    """Return sufficient daily statistics and exclusion counts, not a verdict.

    The caller cannot use this result as proof of coverage, signal causality
    or authorization. It is deliberately not wired to archive or scorer.
    """
    if not isinstance(inputs, dict) or set(inputs) != set(HYPOTHESES):
        raise ValueError("Both and only fixed hypotheses required")
    for h in HYPOTHESES:
        rows, markers = inputs[h]
        _validate(rows, markers)
    records = []
    for h in HYPOTHESES:
        days, reasons = _one(h, *inputs[h])
        records.append({"instrument": h[0], "hypothesis": h, "days": days,
                        "exclusions": reasons, "signals": len(inputs[h][1])})
    return {"protocol": "prospective-observation-kernel-draft-v1",
            "research_only": True, "coverage_verified": False,
            "strategy_causality_verified": False, "cost_evidence_verified": False,
            "registration_verified": False, "fixed_end_verified": False,
            "evaluation_authorized": False, "execution_authorized": False,
            "records": records}
