"""Writes datasets as gzip CSV with a manifest (row count, range, SHA-256) so every file can be verified."""

from __future__ import annotations

import csv
import gzip
import hashlib
import io
import json
from dataclasses import astuple, fields
from datetime import datetime, timezone
from pathlib import Path
from typing import Sequence

from .models import Bar, ContractSpec, Tick

MANIFEST_SCHEMA_VERSION = 1


def _csv_bytes(header: Sequence[str], rows: Sequence[Sequence[object]]) -> bytes:
    text = io.StringIO(newline="")
    writer = csv.writer(text, lineterminator="\n")
    writer.writerow(header)
    writer.writerows(rows)
    raw = io.BytesIO()
    # mtime=0 keeps the archive byte-identical for identical data, so hashes are reproducible.
    with gzip.GzipFile(fileobj=raw, mode="wb", mtime=0) as archive:
        archive.write(text.getvalue().encode("utf-8"))
    return raw.getvalue()


def _iso(epoch_seconds: float) -> str:
    return datetime.fromtimestamp(epoch_seconds, tz=timezone.utc).strftime("%Y-%m-%dT%H:%M:%S")


def write_bars(directory: Path, spec: ContractSpec, timeframe: str, bars: Sequence[Bar], start: datetime, end: datetime, server: str, generated_at: datetime) -> Path:
    header = [field.name for field in fields(Bar)]
    first = bars[0].time if bars else None
    last = bars[-1].time if bars else None
    return _write(directory, f"{spec.instrument}_{timeframe}_{start:%Y%m%d}_{end:%Y%m%d}", header, [astuple(bar) for bar in bars],
                  spec, "bars", timeframe, start, end, server, generated_at, first, last)


def write_ticks(directory: Path, spec: ContractSpec, ticks: Sequence[Tick], start: datetime, end: datetime, server: str, generated_at: datetime) -> Path:
    header = [field.name for field in fields(Tick)] + ["spread"]
    rows = [astuple(tick) + (tick.spread,) for tick in ticks]
    first = ticks[0].time_msc / 1000 if ticks else None
    last = ticks[-1].time_msc / 1000 if ticks else None
    return _write(directory, f"{spec.instrument}_TICKS_{start:%Y%m%d}_{end:%Y%m%d}", header, rows,
                  spec, "ticks", None, start, end, server, generated_at, first, last)


def write_spec(directory: Path, spec: ContractSpec, server: str, generated_at: datetime) -> Path:
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / f"{spec.instrument}_spec.json"
    document = {
        "schema_version": MANIFEST_SCHEMA_VERSION,
        "generated_at": generated_at.astimezone(timezone.utc).isoformat(),
        "source": {"server": server, "account": "demo"},
        "specification": spec.to_dict(),
        "note": "Commission is not exposed by MT5 symbol data; record it from the broker's account conditions.",
    }
    path.write_text(json.dumps(document, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return path


def _write(directory: Path, stem: str, header: Sequence[str], rows: Sequence[Sequence[object]], spec: ContractSpec, kind: str,
           timeframe: str | None, start: datetime, end: datetime, server: str, generated_at: datetime,
           first: float | None, last: float | None) -> Path:
    directory.mkdir(parents=True, exist_ok=True)
    data = _csv_bytes(header, rows)
    data_path = directory / f"{stem}.csv.gz"
    data_path.write_bytes(data)
    manifest = {
        "schema_version": MANIFEST_SCHEMA_VERSION,
        "generated_at": generated_at.astimezone(timezone.utc).isoformat(),
        "source": {"server": server, "account": "demo"},
        "dataset": kind,
        "instrument": spec.instrument,
        "broker_symbol": spec.broker_symbol,
        "timeframe": timeframe,
        "requested_from": start.isoformat(),
        "requested_to": end.isoformat(),
        "first_time": _iso(first) if first is not None else None,
        "last_time": _iso(last) if last is not None else None,
        "rows": len(rows),
        "columns": list(header),
        "file": data_path.name,
        "sha256": hashlib.sha256(data).hexdigest(),
        "price_unit": "points",
        "point": format(spec.point, "f"),
        "time_basis": "broker_server_time",
        "time_note": "MT5 returns broker server time encoded as UTC epoch; the offset to real UTC is resolved during data quality checks.",
    }
    manifest_path = directory / f"{stem}.manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    return manifest_path


def verify(manifest_path: Path) -> bool:
    """True when the data file next to the manifest still matches its recorded hash and row count."""
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    data = (manifest_path.parent / manifest["file"]).read_bytes()
    if hashlib.sha256(data).hexdigest() != manifest["sha256"]:
        return False
    lines = gzip.decompress(data).decode("utf-8").splitlines()
    return len(lines) - 1 == manifest["rows"]
