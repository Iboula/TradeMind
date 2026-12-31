"""Draft, offline quality contract for the prospective study (spec 037).

No MT5, I/O, strategy, score or registration. Only synthetic inputs until the
calendar, clock, costs and collection pipeline have been independently reviewed.
"""
from __future__ import annotations

import csv
import gzip
import hashlib
import io
import json
from datetime import date, datetime, timedelta, timezone
from decimal import Decimal, InvalidOperation
from dataclasses import dataclass

from prospective_statistics import START, END, GOLD, BTC, HYPOTHESES, WEEKS

SERVER = "VTMarkets-Demo"
CURRENCY = "EUR"
HEADER = ("time", "open", "high", "low", "close", "tick_volume", "spread", "real_volume")
EPOCH = date(1970, 1, 1)
# Bound decompression to a comfortably larger size than a valid M1 week.
MAX_CSV_BYTES = 8 * 1024 * 1024
MAX_ARCHIVE_BYTES = MAX_CSV_BYTES
STATIC_FIELDS = ("digits", "point", "tick_size", "contract_size", "volume_min", "volume_step",
                 "volume_max", "profit_currency", "margin_currency", "account_currency")


@dataclass(frozen=True)
class Session:
    start_minute: int
    end_minute: int
    utc_offset_minutes: int  # server wall clock minus real UTC


@dataclass(frozen=True)
class DaySchedule:
    day: date
    sessions: tuple[Session, ...]  # empty ONLY for independently documented closure
    evidence_sha256: str  # reference to independently reviewed calendar / clock evidence


@dataclass(frozen=True)
class WeekExport:
    manifest: bytes
    contract: bytes
    payload: bytes


def _digest(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def _document(data: bytes) -> dict:
    def unique(pairs):
        result = {}
        for k, v in pairs:
            if k in result:
                raise ValueError("Duplicate JSON key")
            result[k] = v
        return result
    doc = json.loads(data, object_pairs_hook=unique)
    if not isinstance(doc, dict):
        raise ValueError("Expected JSON object")
    return doc


def _is_sha(value: str) -> bool:
    return isinstance(value, str) and len(value) == 64 and all(c in "0123456789abcdef" for c in value)


def _positive(value) -> Decimal:
    if not isinstance(value, str):
        raise ValueError("Expected decimal string")
    try:
        n = Decimal(value)
    except InvalidOperation as exc:
        raise ValueError("Invalid decimal string") from exc
    if not n.is_finite() or n <= 0:
        raise ValueError("Expected positive finite decimal")
    return n


def _epoch(day: date) -> int:
    return (day - EPOCH).days * 86400


def _utc(value: str) -> datetime:
    dt = datetime.fromisoformat(value)
    if dt.utcoffset() != timedelta(0):
        raise ValueError("Expected explicit UTC encoding")
    return dt


def calendar(schedule: tuple[DaySchedule, ...]) -> tuple[dict[int, int], str]:
    """Return expected wall minute -> real UTC second and digest; no closure inference."""
    if len(schedule) != (END - START).days:
        raise ValueError("A schedule row is required for every calendar day")
    expected = {}
    prior_utc = None
    canonical = []
    for i, entry in enumerate(schedule):
        if type(entry.day) is not date or entry.day != START + timedelta(days=i):
            raise ValueError("Schedule must cover exactly the ordered frozen window")
        if not _is_sha(entry.evidence_sha256):
            raise ValueError("Calendar/clock evidence digest required even for closures")
        prior_end = 0
        intervals = []
        for s in entry.sessions:
            a, b, offset = s.start_minute, s.end_minute, s.utc_offset_minutes
            if (any(type(x) is not int for x in (a, b, offset))
                    or not prior_end <= a < b <= 1440 or not -720 <= offset <= 840):
                raise ValueError("Invalid/overlapping server session or UTC offset")
            for minute in range(a, b):
                wall = _epoch(entry.day) + minute * 60
                utc = wall - offset * 60
                if prior_utc is not None and utc <= prior_utc:
                    raise ValueError("Ambiguous or non-monotonic real UTC schedule")
                expected[wall] = utc
                prior_utc = utc
            prior_end = b
            intervals.append([a, b, offset])
        canonical.append([entry.day.isoformat(), intervals, entry.evidence_sha256])
    if not expected:
        raise ValueError("Entirely closed market calendar is not admissible")
    return expected, _digest(json.dumps(canonical, separators=(",", ":")).encode())


def _metadata(hypothesis, week, export):
    m, c = _document(export.manifest), _document(export.contract)
    spec = c["specification"]
    instrument, symbol = hypothesis[:2]
    start = START + timedelta(weeks=week)
    end = start + timedelta(days=7)
    source = {"server": SERVER, "account": "demo"}
    filename = f"{instrument}_M1_{start:%Y%m%d}_{end:%Y%m%d}.csv.gz"
    if (type(m["schema_version"]) is not int or m["schema_version"] != 1
            or type(c["schema_version"]) is not int or c["schema_version"] != 1
            or m["source"] != source or c["source"] != source
            or m["instrument"] != instrument or spec["instrument"] != instrument
            or m["broker_symbol"] != symbol or spec["broker_symbol"] != symbol
            or spec["account_currency"] != CURRENCY or m["file"] != filename
            or m["dataset"] != "bars" or m["timeframe"] != "M1"
            or m["price_unit"] != "points" or m["time_basis"] != "broker_server_time"
            or m["columns"] != list(HEADER)
            or _utc(m["requested_from"]) != datetime.combine(start, datetime.min.time(), timezone.utc)
            or _utc(m["requested_to"]) != datetime.combine(end, datetime.min.time(), timezone.utc)
            or _positive(m["point"]) != _positive(spec["point"])
            or type(m["rows"]) is not int or not 0 <= m["rows"] <= 10080):
        raise ValueError("Unexpected prospective weekly export identity or contract")
    # A generation timestamp is only self-reported evidence, not a trusted time
    # gate. Use a conservative 14-hour buffer after server end to cover any offset.
    earliest = datetime.combine(end, datetime.min.time(), timezone.utc) + timedelta(hours=14)
    if _utc(m["generated_at"]) < earliest or _utc(c["generated_at"]) < earliest:
        raise ValueError("Weekly snapshot predates conservative server week close")
    digits = spec["digits"]
    if type(digits) is not int or not 0 <= digits <= 12 or _positive(spec["point"]) != Decimal(10) ** -digits:
        raise ValueError("Contract point/digits mismatch")
    for name in ("tick_size", "contract_size", "volume_min", "volume_step", "volume_max"):
        _positive(spec[name])
    if _positive(spec["volume_max"]) < _positive(spec["volume_min"]):
        raise ValueError("Invalid contract volume limits")
    for name in ("profit_currency", "margin_currency"):
        if not isinstance(spec[name], str) or len(spec[name]) != 3 or not spec[name].isalpha() or not spec[name].isupper():
            raise ValueError("Invalid contract currency")
    static = tuple(_positive(spec[k]) if k in ("point", "tick_size", "contract_size", "volume_min",
                                               "volume_step", "volume_max") else spec[k] for k in STATIC_FIELDS)
    if len(export.payload) > MAX_ARCHIVE_BYTES or not _is_sha(m["sha256"]) or _digest(export.payload) != m["sha256"]:
        raise ValueError("Payload size or digest mismatch")
    return m, static, start, end


def _read_week(hypothesis, week, export, expected):
    m, static, start, end = _metadata(hypothesis, week, export)
    with gzip.GzipFile(fileobj=io.BytesIO(export.payload)) as archive:
        raw = archive.read(MAX_CSV_BYTES + 1)
    if len(raw) > MAX_CSV_BYTES:
        raise ValueError("CSV exceeds prospective weekly size bound")
    reader = csv.reader(io.StringIO(raw.decode("utf-8"), newline=""), strict=True)
    if next(reader, None) != list(HEADER):
        raise ValueError("Unexpected CSV header")
    observed = set()
    zero_spread = {}
    last = None
    for row in reader:
        if len(row) != len(HEADER):
            raise ValueError("Invalid M1 row width")
        # Exact ASCII integer format, no floating or arbitrary text coercion.
        if any(not v.isascii() or not v.isdecimal() or len(v) > 18 for v in row):
            raise ValueError("Nonnegative integer M1 fields required")
        t, o, h, l, c, tv, spread, rv = map(int, row)
        if (t % 60 or not _epoch(start) <= t < _epoch(end)
                or (last is not None and t <= last) or not 0 < l <= min(o, c) <= max(o, c) <= h):
            raise ValueError("Invalid timestamp, duplicate, ordering or OHLC")
        observed.add(t)
        last = t
        if spread == 0:
            day = t // 86400
            zero_spread[day] = zero_spread.get(day, 0) + 1
    fmt = lambda t: datetime.fromtimestamp(t, timezone.utc).strftime("%Y-%m-%dT%H:%M:%S")
    if (len(observed) != m["rows"]
            or m["first_time"] != (fmt(min(observed)) if observed else None)
            or m["last_time"] != (fmt(max(observed)) if observed else None)):
        raise ValueError("Manifest row count or actual range mismatch")
    days = []
    for i in range(7):
        day = start + timedelta(days=i)
        slots = range(_epoch(day), _epoch(day) + 86400, 60)
        wanted = {t for t in slots if t in expected}
        actual = {t for t in slots if t in observed}
        days.append({"server_day": day.isoformat(), "expected_minutes": len(wanted),
                     "observed_minutes": len(actual), "missing_minutes": len(wanted-actual),
                     "unexpected_minutes": len(actual-wanted), "zero_spread_minutes": zero_spread.get(_epoch(day)//86400, 0)})
    return static, {"week_start": start.isoformat(), "manifest_sha256": _digest(export.manifest),
                    "contract_sha256": _digest(export.contract), "payload_sha256": _digest(export.payload),
                    "days": days}


def inspect_collection(schedules: dict, exports: dict) -> dict:
    """Require a full 2 x 26-week family; return mechanical coverage, not proof of provenance."""
    if set(schedules) != set(HYPOTHESES) or set(exports) != set(HYPOTHESES):
        raise ValueError("Both and only frozen market identities required")
    clocks = {h: calendar(schedules[h]) for h in HYPOTHESES}
    # Whenever both markets expect a quote at a wall minute, the broker clock must agree.
    a, b = (clocks[h][0] for h in HYPOTHESES)
    if any(a[t] != b[t] for t in a.keys() & b.keys()):
        raise ValueError("Broker UTC clock mismatch across symbols")
    results = []
    complete = True
    for h in HYPOTHESES:
        if set(exports[h]) != set(range(WEEKS)) or any(type(k) is not int for k in exports[h]):
            raise ValueError("All 26 weekly snapshots required for each instrument")
        expected, digest = clocks[h]
        reports = []
        first_static = None
        for week in range(WEEKS):
            static, report = _read_week(h, week, exports[h][week], expected)
            if first_static is None:
                first_static = static
            elif static != first_static:
                raise ValueError("Static contract changed during prospective interval")
            if any(d["missing_minutes"] or d["unexpected_minutes"] or d["zero_spread_minutes"]
                   for d in report["days"]):
                complete = False
            reports.append(report)
        results.append({"instrument": h[0], "broker_symbol": h[1], "calendar_sha256": digest,
                        "weeks": reports})
    return {"protocol": "prospective-quality-draft-v1", "research_only": True,
            "status": "mechanical_checks_passed" if complete else "quality_review_required",
            "registration_verified": False, "calendar_evidence_verified": False,
            "cost_evidence_verified": False, "provenance_verified": False,
            "fixed_end_verified": False, "execution_authorized": False, "markets": results}
