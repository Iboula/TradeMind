"""Replay a draft weekly capture's local evidence without MT5 or signal scoring.

The supplied archive and schedule are not independently authenticated. A clean
replay is only a mechanical verification, not registration or permission.
"""
from __future__ import annotations

import csv
import gzip
import io
import json
from datetime import timedelta
from decimal import Decimal
from pathlib import Path

import prospective_capture as capture
import prospective_quality as quality

MAX_EVIDENCE_BYTES = 16 * 1024 * 1024
MAX_METADATA_BYTES = 128 * 1024


def _read(path: Path, limit: int) -> bytes:
    if path.is_symlink() or not path.is_file():
        raise ValueError("Archive requires regular files, no symlinks")
    with path.open("rb") as handle:
        content = handle.read(limit + 1)
    if len(content) > limit:
        raise ValueError("Archive member exceeds size bound")
    return content



def _static_digest(static):
    # Canonicalize exact decimals without context rounding or expanding exponents.
    normalized = []
    for value in static:
        if isinstance(value, Decimal):
            sign, digits, exponent = value.as_tuple()
            digits = list(digits)
            while len(digits) > 1 and digits[-1] == 0:
                digits.pop()
                exponent += 1
            normalized.append([sign, digits, exponent])
        else:
            normalized.append(value)
    return quality._digest(json.dumps(normalized, separators=(",", ":")).encode())


def verify_archive(directory: Path, hypothesis, week: int, schedule) -> dict:
    """Existing coverage-only public API; never expose prices."""
    report, _, _ = _replay_archive(directory, hypothesis, week, schedule)
    return report


def _replay_archive(directory: Path, hypothesis, week: int, schedule):
    """Internal one-read replay snapshot for draft synthetic integration only."""
    if hypothesis not in quality.HYPOTHESES or type(week) is not int or not 0 <= week < quality.WEEKS:
        raise ValueError("Unknown frozen market/week")
    if directory.is_symlink() or not directory.is_dir():
        raise ValueError("Regular archive directory required")
    start = quality.START + timedelta(weeks=week)
    end = start + timedelta(days=7)
    stem = f"{hypothesis[0]}_M1_{start:%Y%m%d}_{end:%Y%m%d}"
    limits = {stem + ".csv.gz": quality.MAX_ARCHIVE_BYTES, stem + ".manifest.json": MAX_METADATA_BYTES,
              "contract.json": MAX_METADATA_BYTES, "raw-evidence.json": MAX_EVIDENCE_BYTES}
    if {p.name for p in directory.iterdir()} != set(limits) | {"complete.json"}:
        raise ValueError("Missing or unexpected archive member")
    index_data = _read(directory / "complete.json", MAX_METADATA_BYTES)
    index = quality._document(index_data)
    if (index["protocol"] != "prospective-capture-archive-v1" or index["research_only"] is not True
            or index["registration_verified"] is not False or index["execution_authorized"] is not False
            or set(index["files"]) != set(limits)):
        raise ValueError("Unrecognized archive completion index")
    data = {}
    for name, limit in limits.items():
        data[name] = _read(directory / name, limit)
        if quality._digest(data[name]) != index["files"][name]:
            raise ValueError("Archive member digest mismatch")
    export = quality.WeekExport(data[stem + ".manifest.json"], data["contract.json"], data[stem + ".csv.gz"])
    expected, calendar_digest = quality.calendar(schedule)
    static, report = quality._read_week(hypothesis, week, export, expected)
    if any(d["missing_minutes"] or d["unexpected_minutes"] or d["zero_spread_minutes"]
           for d in report["days"]):
        raise ValueError("Archive coverage or spread review required")
    evidence = quality._document(data["raw-evidence.json"])
    manifest = quality._document(export.manifest)
    contract = quality._document(export.contract)
    if (evidence["protocol"] != "prospective-capture-draft-v1" or evidence["research_only"] is not True
            or evidence["registration_verified"] is not False or evidence["execution_authorized"] is not False
            or (evidence["instrument"], evidence["broker_symbol"]) != hypothesis[:2]
            or evidence["week_start"] != start.isoformat() or evidence["calendar_sha256"] != calendar_digest
            or evidence["quality"] != report or evidence["contract_after"] != contract["specification"]
            or evidence["finished_utc"] != manifest["generated_at"] or manifest["generated_at"] != contract["generated_at"]):
        raise ValueError("Raw evidence identity mismatch")
    before, after = evidence["contract_before"], evidence["contract_after"]
    if any(before[k] != after[k] for k in (*quality.STATIC_FIELDS, "instrument", "broker_symbol")):
        raise ValueError("Contract changed during archived capture")
    begun, finished = quality._utc(evidence["started_utc"]), quality._utc(evidence["finished_utc"])
    if begun > finished or begun.timestamp() < quality._epoch(end) + 14*3600:
        raise ValueError("Invalid capture time envelope")
    point = quality._positive(after["point"])
    windows = evidence["raw_windows"]
    if len(windows) != 7:
        raise ValueError("Expected seven raw windows")
    bars = {}
    prior_boundary = None
    for i, window in enumerate(windows):
        lo = quality._epoch(start) + i*86400
        hi = lo + 86400 - (60 if i == 6 else 0)
        rows = window["rows"]
        if (window["from_inclusive_epoch"] != lo or window["to_inclusive_epoch"] != hi
                or len(rows) > 1441 or window["rows_sha256"] != quality._digest(capture._json(rows))):
            raise ValueError("Raw window range/count/digest mismatch")
        converted = {}
        previous = None
        for row in rows:
            if not isinstance(row, list) or len(row) != len(quality.HEADER):
                raise ValueError("Invalid raw evidence row")
            fields = dict(zip(quality.HEADER, row))
            raw, bar = capture._raw(fields, point)
            t = raw[0]
            if raw != row or t % 60 or not lo <= t <= hi or (previous is not None and t <= previous):
                raise ValueError("Invalid raw evidence timestamp or field")
            converted[t] = (raw, bar)
            previous = t
        if i and converted.get(lo, (None,))[0] != prior_boundary:
            raise ValueError("Raw boundary replay mismatch")
        prior_boundary = converted.get(hi, (None,))[0]
        for t, (_, bar) in converted.items():
            if t in bars and bars[t] != bar:
                raise ValueError("Conflicting raw replay duplicate")
            bars[t] = bar
    text = io.StringIO(newline="")
    writer = csv.writer(text, lineterminator="\n")
    writer.writerow(quality.HEADER)
    writer.writerows(bars[t] for t in sorted(bars))
    with gzip.GzipFile(fileobj=io.BytesIO(export.payload)) as archive:
        if archive.read(quality.MAX_CSV_BYTES + 1) != text.getvalue().encode():
            raise ValueError("Raw evidence does not reproduce archived bars")
    static_digest = _static_digest(static)
    report = {"protocol": "prospective-archive-replay-draft-v1", "status": "mechanical_replay_passed",
            "research_only": True, "registration_verified": False, "provenance_verified": False,
            "fixed_end_verified": False, "execution_authorized": False,
            "instrument": hypothesis[0], "week_start": start.isoformat(),
            "index_sha256": quality._digest(index_data), "calendar_sha256": calendar_digest,
            "rows": len(bars), "static_contract_sha256": static_digest}
    return report, tuple(tuple(bars[t]) for t in sorted(bars)), point
