"""Research-only BTC Kronos forecasts, with verified demo manifest and closed, contiguous bars."""
import argparse
from bisect import bisect_right
import hashlib
import json
import os
import re
import subprocess
import importlib.metadata
import time
import csv
from datetime import datetime, timedelta, timezone
from decimal import Decimal
from pathlib import Path

RESERVED = datetime(2026, 9, 1, tzinfo=timezone.utc)  # server wall time encoded as epoch
UTC_END = datetime(2026, 8, 31, 21, tzinfo=timezone.utc)  # New York+7 in August
HEADER = ["origin_utc", "available_utc", "expires_utc", "last_close", "predicted_close_1h"]
LOOKBACK = 256
PRED_LEN = 4
BATCH = 32


def utc(value):
    result = datetime.fromisoformat(value)
    if result.utcoffset() is None:
        raise ValueError("Explicit timezone required")
    return result.astimezone(timezone.utc)


def replay_times(origin, delay_minutes):
    if origin.utcoffset() is None:
        raise ValueError("Explicit timezone required")
    origin = origin.astimezone(timezone.utc)
    if delay_minutes not in (15, 30, 45) or origin.minute or origin.second or origin.microsecond:
        raise ValueError("Require a UTC hourly origin and explicit 15/30/45 minute replay delay")
    available = origin + timedelta(minutes=delay_minutes)
    expiry = origin + timedelta(hours=1)
    if expiry >= UTC_END:
        raise ValueError("Forecast horizon reaches reserved period")
    # Broker wall-clock encoding cannot represent a repeated hour unambiguously.
    from zoneinfo import ZoneInfo
    zone = ZoneInfo("America/New_York")
    local = [instant.astimezone(zone) for instant in (origin, available, expiry)]
    if (len({instant.utcoffset() for instant in local}) != 1
            or any(instant.replace(fold=0).utcoffset() != instant.replace(fold=1).utcoffset() for instant in local)):
        raise ValueError("Forecast horizon crosses an ambiguous broker clock transition")
    return tuple(instant.strftime("%Y-%m-%dT%H:%M:%SZ") for instant in (origin, available, expiry))


def file_hash(path):
    with Path(path).open("rb") as handle:
        return hashlib.file_digest(handle, "sha256").hexdigest()


def require_commit(source, expected):
    """Refuse a moving or modified source checkout before importing model code."""
    source = Path(source).resolve()
    if not re.fullmatch(r"[0-9a-f]{40}", expected):
        raise ValueError("Expected exact lower-case Git commit SHA")
    def git(*args):
        return subprocess.check_output(["git", "-C", str(source), *args], text=True).strip()
    if (Path(git("rev-parse", "--show-toplevel")).resolve() != source
            or git("rev-parse", "HEAD") != expected
            or git("status", "--porcelain", "--untracked-files=all")):
        raise ValueError("Kronos source must be a clean checkout at the pinned commit")


def snapshot_hash(directory):
    """Fingerprint exact local artifact file paths and bytes; no model download."""
    directory = Path(directory).resolve(strict=True)
    if not directory.is_dir():
        raise ValueError("Expected local artifact directory")
    files = sorted(p for p in directory.rglob("*") if p.is_file())
    if not files:
        raise ValueError("Empty artifact directory")
    entries = [[p.relative_to(directory).as_posix(), file_hash(p)] for p in files]
    return hashlib.sha256(json.dumps(entries, separators=(",", ":"), ensure_ascii=False).encode()).hexdigest()


def require_snapshot(directory, expected):
    if not re.fullmatch(r"[0-9a-f]{64}", expected) or snapshot_hash(directory) != expected:
        raise ValueError("Artifact snapshot hash mismatch")


def research_manifest(path):
    """Check metadata before opening the gzip; never accept mixed/protected exports."""
    path = Path(path).resolve()
    m = json.loads(path.read_text(encoding="utf-8-sig"))
    if (m["schema_version"] != 1 or m["dataset"] != "bars" or m["instrument"] != "BTCUSD" or m["broker_symbol"] != "BTCUSD"
            or m["source"]["account"] != "demo" or m["time_basis"] != "broker_server_time"
            or m["timeframe"] != "M1" or m["price_unit"] != "points"):
        raise ValueError("Expected a BTCUSD demo M1 research manifest")
    start, end = utc(m["requested_from"]), utc(m["requested_to"])
    if start >= end or end > RESERVED:
        raise ValueError("Export extends into the reserved period or has invalid bounds")
    name = m["file"]
    if Path(name).name != name or "/" in name or "\\" in name or ".." in name:
        raise ValueError("Expected a local payload filename")
    point = Decimal(m["point"])
    if not point.is_finite() or point <= 0:
        raise ValueError("Invalid price point")
    payload = path.parent / name
    with payload.open("rb") as handle:
        if hashlib.file_digest(handle, "sha256").hexdigest() != m["sha256"].lower():
            raise ValueError("Payload hash mismatch")
    return payload, float(point), int(start.timestamp()), int(end.timestamp())


def complete_windows(index, times, lookback=LOOKBACK):
    """Only use exact, contiguous M15 histories ending at the forecast origin."""
    step = timedelta(minutes=15)
    for t in times:
        last = bisect_right(index, t - step) - 1
        if last < lookback - 1 or index[last] != t - step:
            continue
        window = index[last - lookback + 1:last + 1]
        if all(b - a == step for a, b in zip(window, window[1:])):
            yield t, last


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("start", help="UTC ISO timestamp with offset")
    parser.add_argument("end", help="exclusive UTC ISO timestamp with offset")
    parser.add_argument("--limit", type=int)
    parser.add_argument("--model-source", type=Path, required=True, help="reviewed local Kronos source checkout")
    parser.add_argument("--source-commit", required=True)
    parser.add_argument("--model-dir", type=Path, required=True)
    parser.add_argument("--model-sha256", required=True)
    parser.add_argument("--tokenizer-dir", type=Path, required=True)
    parser.add_argument("--tokenizer-sha256", required=True)
    parser.add_argument("--replay-delay-minutes", required=True, type=int, choices=(15, 30, 45))
    args = parser.parse_args()
    start, end = utc(args.start), utc(args.end)
    if (start >= end or end > UTC_END or start.minute or start.second or start.microsecond
            or end.minute or end.second or end.microsecond or (args.limit is not None and args.limit <= 0)):
        raise ValueError("Invalid forecast interval or limit; reserved period is excluded")
    provenance = args.output.with_suffix(args.output.suffix + ".provenance.json")
    if args.output.exists() or provenance.exists():
        raise FileExistsError("Output or provenance already exists")
    bars_path, point, server_start, server_end = research_manifest(args.manifest)

    manifest_sha = file_hash(args.manifest)
    payload_sha = file_hash(bars_path)
    require_commit(args.model_source, args.source_commit)
    require_snapshot(args.model_dir, args.model_sha256)
    require_snapshot(args.tokenizer_dir, args.tokenizer_sha256)

    # Heavy dependencies and model loading happen only after the research boundary checks.
    os.environ["HF_HUB_OFFLINE"] = "1"
    os.environ["TRANSFORMERS_OFFLINE"] = "1"
    import sys
    import numpy as np
    import pandas as pd
    import torch
    sys.path.insert(0, str(args.model_source.resolve()))
    torch.manual_seed(0)
    np.random.seed(0)
    torch.set_num_threads(4)

    df = pd.read_csv(bars_path, compression="gzip")
    stamps = df["time"]
    if (not pd.api.types.is_integer_dtype(stamps) or stamps.empty
            or not stamps.is_monotonic_increasing or stamps.duplicated().any()
            or (stamps % 60 != 0).any()
            or stamps.min() < server_start or stamps.max() >= server_end):
        raise ValueError("Unexpected M1 timestamps: require unique chronological minutes inside manifest")
    numeric = df[["open", "high", "low", "close", "tick_volume"]]
    if (not all(pd.api.types.is_numeric_dtype(numeric[col]) for col in numeric)
            or not np.isfinite(numeric.to_numpy()).all()
            or (numeric[["open", "high", "low", "close"]] <= 0).any().any()
            or (numeric["tick_volume"] < 0).any()
            or (numeric["high"] < numeric[["open", "close", "low"]].max(axis=1)).any()
            or (numeric["low"] > numeric[["open", "close", "high"]].min(axis=1)).any()):
        raise ValueError("Invalid OHLCV rows")
    server = pd.to_datetime(stamps, unit="s")
    ny = (server - pd.Timedelta(hours=7)).dt.tz_localize("America/New_York", ambiguous="NaT", nonexistent="NaT")
    df["utc"] = ny.dt.tz_convert("UTC")
    df = df.dropna(subset=["utc"]).set_index("utc")
    for col in ("open", "high", "low", "close"):
        df[col] = df[col] * point
    resampler = df.resample("15min", label="left", closed="left")
    m15 = resampler.agg({"open": "first", "high": "max", "low": "min", "close": "last", "tick_volume": "sum"})
    m15 = m15.loc[resampler.size() == 15].dropna().rename(columns={"tick_volume": "volume"})
    times = pd.date_range(start, end, freq="1h", inclusive="left")
    times = times[times + pd.Timedelta(hours=1) < pd.Timestamp(UTC_END)]
    jobs = []
    for t, last in complete_windows(m15.index, times):
        try:
            replay_times(t, args.replay_delay_minutes)
        except ValueError:
            continue
        jobs.append((t, last))
    if args.limit is not None:
        jobs = jobs[:args.limit]
    if not jobs:
        raise ValueError("No complete causal forecast windows")
    print(f"{len(jobs)} forecasts", flush=True)

    from model import Kronos, KronosTokenizer, KronosPredictor
    tokenizer = KronosTokenizer.from_pretrained(str(args.tokenizer_dir.resolve()))
    model = Kronos.from_pretrained(str(args.model_dir.resolve()))
    predictor = KronosPredictor(model, tokenizer, device="cpu", max_context=512)
    began = time.monotonic()
    batch_timings = []
    with args.output.open("x", newline="") as f:
        w = csv.writer(f)
        w.writerow(HEADER)
        for i in range(0, len(jobs), BATCH):
            chunk = jobs[i:i + BATCH]
            dfs, xs, ys = [], [], []
            for t, last in chunk:
                window = m15.iloc[last - LOOKBACK + 1:last + 1]
                dfs.append(window[["open", "high", "low", "close", "volume"]].reset_index(drop=True))
                xs.append(pd.Series(window.index.tz_localize(None)))
                ys.append(pd.Series(pd.date_range(t.tz_localize(None), periods=PRED_LEN, freq="15min")))
            batch_started = time.monotonic()
            preds = predictor.predict_batch(dfs, xs, ys, pred_len=PRED_LEN, T=1.0, top_p=0.9, sample_count=3, verbose=False)
            elapsed = time.monotonic() - batch_started
            batch_timings.append({"first_origin_utc": chunk[0][0].isoformat(), "last_origin_utc": chunk[-1][0].isoformat(),
                                  "batch_size": len(chunk), "elapsed_seconds": elapsed})
            if len(preds) != len(chunk):
                raise ValueError("Model returned an incomplete batch")
            for (t, last), p in zip(chunk, preds):
                w.writerow([*replay_times(t, args.replay_delay_minutes), m15["close"].iloc[last], p["close"].iloc[-1]])
            f.flush()
    require_commit(args.model_source, args.source_commit)
    require_snapshot(args.model_dir, args.model_sha256)
    require_snapshot(args.tokenizer_dir, args.tokenizer_sha256)
    if file_hash(args.manifest) != manifest_sha or file_hash(bars_path) != payload_sha:
        raise ValueError("Research inputs changed during generation")
    evidence = {
        "schema_version": 2, "diagnostic_only": True,
        "instrument": "BTCUSD", "broker_symbol": "BTCUSD", "replay_delay_minutes": args.replay_delay_minutes,
        "availability_verified": False, "training_cutoff_verified": False,
        "source_commit": args.source_commit, "model_snapshot_sha256": args.model_sha256,
        "tokenizer_snapshot_sha256": args.tokenizer_sha256, "manifest_sha256": manifest_sha,
        "payload_sha256": payload_sha, "forecast_sha256": file_hash(args.output),
        "start_utc": start.isoformat(), "end_utc": end.isoformat(), "forecast_count": len(jobs),
        "seed": 0, "device": "cpu", "threads": 4, "lookback": LOOKBACK, "prediction_length": PRED_LEN,
        "sample_count": 3, "temperature": 1.0, "top_p": 0.9,
        "python": sys.version, "packages": {name: importlib.metadata.version(name)
            for name in ("torch", "numpy", "pandas", "huggingface_hub", "einops", "safetensors", "tqdm")},
        "batch_inference_timings": batch_timings
    }
    with provenance.open("x", encoding="utf-8") as handle:
        json.dump(evidence, handle, indent=2)
        handle.write("\n")
    print("done", time.monotonic() - began)


if __name__ == "__main__":
    main()
