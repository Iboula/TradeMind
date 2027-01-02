"""Draft weekly capture adapter; synthetic validation only until independent registration.

No terminal construction, CLI, order methods or strategy scoring. The caller owns
the terminal lifecycle and must separately verify the pre-start anchor.
"""
from __future__ import annotations

import csv
import gzip
import io
import json
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from decimal import Decimal
from pathlib import Path

from trademind_mt5.specs import read_contract_spec

import prospective_quality as quality


@dataclass(frozen=True)
class Capture:
    export: quality.WeekExport
    evidence: bytes


def _json(value) -> bytes:
    return (json.dumps(value, sort_keys=True, separators=(",", ":"), allow_nan=False) + "\n").encode()


def _account(terminal):
    account = terminal.account()
    if (account.is_demo is not True or account.server != quality.SERVER
            or account.currency != quality.CURRENCY):
        raise ValueError("Frozen demo server and EUR account required")


def _contract(terminal, hypothesis):
    _account(terminal)
    spec = read_contract_spec(terminal, hypothesis[1], hypothesis[0])
    _account(terminal)
    if (spec.instrument != hypothesis[0] or spec.broker_symbol != hypothesis[1]
            or spec.account_currency != quality.CURRENCY):
        raise ValueError("Contract identity changed")
    return spec.to_dict()


def _integer(value):
    # Accept numpy integer scalars but reject booleans and fractional values.
    from numbers import Integral
    if isinstance(value, bool) or not isinstance(value, Integral):
        raise ValueError("Expected integer raw MT5 field")
    result = int(value)
    if not 0 <= result < 10**18:
        raise ValueError("Raw MT5 integer outside bounds")
    return result


def _raw(row, point):
    time = _integer(row["time"])
    prices = []
    points = []
    for field in ("open", "high", "low", "close"):
        n = Decimal(str(row[field]))
        if not n.is_finite() or n <= 0:
            raise ValueError("Invalid raw MT5 price")
        # Exact conversion: never round a discrepant quote to the anchored point.
        ratio = n / point
        if ratio != ratio.to_integral_value() or ratio >= 10**18 or ratio <= 0:
            raise ValueError("Raw price is not aligned to contract point")
        prices.append(format(n, "f"))
        points.append(int(ratio))
    rest = [_integer(row[k]) for k in ("tick_volume", "spread", "real_volume")]
    return [time, *prices, *rest], [time, *points, *rest]


def _stamp(dt):
    if not isinstance(dt, datetime) or dt.utcoffset() != timedelta(0):
        raise ValueError("Capture clock must return explicit real UTC")
    return dt


def capture_week(terminal, hypothesis, week: int, schedule, *, now) -> Capture:
    """Capture one frozen week from an injected read-only adapter.

    The caller MUST verify an independent pre-start anchor before actual use.
    The supplied clock is not a trusted timestamp, and the returned bytes are
    mechanical evidence only. No real connector is instantiated by this module.
    """
    if hypothesis not in quality.HYPOTHESES or type(week) is not int or not 0 <= week < quality.WEEKS:
        raise ValueError("Unknown frozen market or week")
    expected, schedule_digest = quality.calendar(schedule)
    start = quality.START + timedelta(weeks=week)
    end = start + timedelta(days=7)
    lower_epoch, upper_epoch = quality._epoch(start), quality._epoch(end)
    earliest = datetime.combine(end, datetime.min.time(), timezone.utc) + timedelta(hours=14)
    begun = _stamp(now())
    if begun < earliest:
        raise ValueError("Week not yet closed; no terminal request")
    before = _contract(terminal, hypothesis)
    point = quality._positive(before["point"])
    raw_windows = []
    bars = {}
    prior_boundary = None
    for index in range(7):
        lo = lower_epoch + index * 86400
        # MT5 endpoints are inclusive. Internal midnight is queried twice;
        # the final request never touches the next week's first minute.
        hi = lo + 86400 - (60 if index == 6 else 0)
        _account(terminal)
        rows = terminal.rates_range(hypothesis[1], "M1",
                                    datetime.fromtimestamp(lo, timezone.utc),
                                    datetime.fromtimestamp(hi, timezone.utc))
        _account(terminal)
        raw_rows, converted = [], {}
        previous = None
        for row in rows:
            raw, bar = _raw(row, point)
            t = raw[0]
            if (t % 60 or not lo <= t <= hi or (previous is not None and t <= previous)):
                raise ValueError("Raw request timestamps duplicate, unordered or outside requested interval")
            raw_rows.append(raw)
            converted[t] = (raw, bar)
            previous = t
        # Both inclusive calls must agree, even if one side omits a boundary.
        if index and converted.get(lo, (None,))[0] != prior_boundary:
            raise ValueError("Conflicting inclusive-window boundary")
        prior_boundary = converted.get(hi, (None,))[0]
        for t, (_, bar) in converted.items():
            if t in bars and bars[t] != bar:
                raise ValueError("Conflicting duplicate")
            bars[t] = bar
        raw_windows.append({"from_inclusive_epoch": lo, "to_inclusive_epoch": hi,
                            "rows": raw_rows, "rows_sha256": quality._digest(_json(raw_rows))})
    after = _contract(terminal, hypothesis)
    for field in quality.STATIC_FIELDS:
        if before[field] != after[field]:
            raise ValueError("Contract changed during capture")
    finished = _stamp(now())
    if finished < begun:
        raise ValueError("Capture clock moved backwards")
    text = io.StringIO(newline="")
    writer = csv.writer(text, lineterminator="\n")
    writer.writerow(quality.HEADER)
    writer.writerows(bars[t] for t in sorted(bars))
    payload = gzip.compress(text.getvalue().encode(), mtime=0)
    instrument, symbol = hypothesis[:2]
    source = {"server": quality.SERVER, "account": "demo"}
    fmt = lambda t: datetime.fromtimestamp(t, timezone.utc).strftime("%Y-%m-%dT%H:%M:%S")
    stem = f"{instrument}_M1_{start:%Y%m%d}_{end:%Y%m%d}"
    manifest = {"schema_version": 1, "generated_at": finished.isoformat(), "source": source,
                "dataset": "bars", "instrument": instrument, "broker_symbol": symbol,
                "timeframe": "M1", "requested_from": datetime.fromtimestamp(lower_epoch, timezone.utc).isoformat(),
                "requested_to": datetime.fromtimestamp(upper_epoch, timezone.utc).isoformat(),
                "first_time": fmt(min(bars)) if bars else None,
                "last_time": fmt(max(bars)) if bars else None, "rows": len(bars),
                "columns": list(quality.HEADER), "file": stem + ".csv.gz",
                "sha256": quality._digest(payload), "price_unit": "points", "point": after["point"],
                "time_basis": "broker_server_time"}
    contract = {"schema_version": 1, "generated_at": finished.isoformat(), "source": source,
                "specification": after}
    export = quality.WeekExport(_json(manifest), _json(contract), payload)
    _, report = quality._read_week(hypothesis, week, export, expected)
    if any(d["missing_minutes"] or d["unexpected_minutes"] or d["zero_spread_minutes"]
           for d in report["days"]):
        raise ValueError("Weekly export has missing/unexpected minutes or zero spread; refused")
    evidence = {"protocol": "prospective-capture-draft-v1", "instrument": instrument, "broker_symbol": symbol,
                "week_start": start.isoformat(), "research_only": True, "registration_verified": False,
                "execution_authorized": False, "started_utc": begun.isoformat(),
                "finished_utc": finished.isoformat(), "calendar_sha256": schedule_digest,
                "contract_before": before, "contract_after": after, "raw_windows": raw_windows,
                "quality": report}
    return Capture(export, _json(evidence))


def archive_capture(directory: Path, capture: Capture) -> None:
    """Create-once local archive; index marker written last. No overwrite/resume.

    Keep under ignored data storage with host-level ACLs/backups. This is not
    tamper-proof storage or an external registration anchor.
    """
    manifest = quality._document(capture.export.manifest)
    name = manifest["file"]
    if not isinstance(name, str) or not name.endswith(".csv.gz") or Path(name).name != name or any(
            x in name for x in ("/", "\\", "..")):
        raise ValueError("Unsafe payload name")
    stem = name[:-7]
    files = {name: capture.export.payload, stem + ".manifest.json": capture.export.manifest,
             "contract.json": capture.export.contract, "raw-evidence.json": capture.evidence}
    directory.mkdir(parents=False, exist_ok=False)
    index = {"protocol": "prospective-capture-archive-v1", "research_only": True,
             "registration_verified": False, "execution_authorized": False, "files": {}}
    for filename, data in files.items():
        with (directory / filename).open("xb") as handle:
            handle.write(data)
        index["files"][filename] = quality._digest(data)
    with (directory / "complete.json").open("xb") as handle:
        handle.write(_json(index))
