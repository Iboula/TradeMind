"""Collect a new VT Markets demo research export, audit data, and leave an unpriced plan.

No order execution or backtests. The existing MT5 CLI enforces demo-only access.
"""
from __future__ import annotations

import argparse
import subprocess
import sys
from pathlib import Path
from decimal import Decimal
from datetime import datetime, timezone, timedelta

import run

QUALITY_PROJECT = run.ROOT / "src/TradeMind.MarketHistory.Cli"
COST_PLACEHOLDER = "EXAMPLE ONLY: enter documented VT Markets round-trip commission and defensible spread"


def invoke(command, log, execute):
    with log.open("x", encoding="utf-8") as stream:
        result = execute(command, stdout=stream, stderr=subprocess.STDOUT, check=False, timeout=7200)
    return result.returncode


def inspect_export(output: Path, instrument: str) -> dict:
    """Validate identity and exact research envelope before opening payload or invoking quality."""
    manifest = output / f"{instrument}_M1_20250101_20260901.manifest.json"
    contract_path = output / f"{instrument}_spec.json"
    m, spec = run.document(manifest), run.document(contract_path)
    contract = spec["specification"]
    symbol = run.BROKER_SYMBOLS[instrument]
    expected_payload = f"{instrument}_M1_20250101_20260901.csv.gz"
    if (m["schema_version"] != 1 or m["dataset"] != "bars" or m["timeframe"] != "M1"
            or m["price_unit"] != "points" or m["time_basis"] != "broker_server_time"
            or m["instrument"] != instrument or m["broker_symbol"] != symbol
            or run.timestamp(m["requested_from"]) != run.START or run.timestamp(m["requested_to"]) != run.END
            or m["source"]["account"] != "demo" or m["file"] != expected_payload
            or spec["schema_version"] != 1 or spec["source"]["account"] != "demo"
            or spec["source"]["server"] != m["source"]["server"] or not m["source"]["server"].strip()
            or contract["instrument"] != instrument or contract["broker_symbol"] != symbol
            or Decimal(run.number(contract["point"], positive=True)) != Decimal(run.number(m["point"], positive=True))
            or type(m["rows"]) is not int or m["rows"] < 2):
        raise ValueError(f"{instrument}: unexpected research export identity")
    first, last = (datetime.fromisoformat(m[key]) for key in ("first_time", "last_time"))
    if first.utcoffset() is not None or last.utcoffset() is not None:
        raise ValueError(f"{instrument}: expected broker wall-clock timestamps")
    first, last = first.replace(tzinfo=timezone.utc), last.replace(tzinfo=timezone.utc)
    if not (run.START <= first < last < run.END) or first - run.START > timedelta(days=4) or run.END - last > timedelta(days=4):
        raise ValueError(f"{instrument}: actual export coverage is out of range or incomplete")
    payload = output / expected_payload
    if run.sha256(payload) != m["sha256"].lower():
        raise ValueError(f"{instrument}: payload hash mismatch")
    return {"broker_symbol": symbol, "server": m["source"]["server"],
            "account_currency": contract["account_currency"], "rows": m["rows"],
            "first_time": m["first_time"], "last_time": m["last_time"],
            "manifest": manifest.name, "contract": contract_path.name, "payload": payload.name,
            "manifest_sha256": run.sha256(manifest), "contract_sha256": run.sha256(contract_path),
            "payload_sha256": m["sha256"].lower()}


def collect(output: Path, capital, execute=subprocess.run) -> int:
    capital = run.number(capital, positive=True)
    output = output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    status = {"protocol": "vtmarkets-demo-collection-v1", "research_only": True,
              "status": "collecting", "markets": {}, "jobs": []}
    inventory = output / "collection.json"
    run.write_json(inventory, status)
    try:
        for instrument in run.INSTRUMENTS:
            symbol = run.BROKER_SYMBOLS[instrument]
            common = ["--symbol", symbol, "--instrument", instrument, "--out", str(output)]
            commands = [("specs", ["trademind-mt5", "specs", *common]),
                        ("bars", ["trademind-mt5", "bars", *common, "--timeframe", "M1",
                                  "--from", run.START.date().isoformat(), "--to", run.END.date().isoformat()])]
            for name, command in commands:
                job = {"instrument": instrument, "step": name, "status": "running"}
                status["jobs"].append(job)
                run.write_json(inventory, status)
                code = invoke(command, output / f"{instrument}-{name}.log", execute)
                job.update(exit_code=code, status="completed" if code == 0 else "failed")
                run.write_json(inventory, status)
                if code != 0:
                    raise ValueError(f"{instrument} {name} refused or failed: {code}")
            status["markets"][instrument] = inspect_export(output, instrument)
            run.write_json(inventory, status)

        markets = status["markets"]
        if len({m["server"] for m in markets.values()}) != 1 or len({m["account_currency"] for m in markets.values()}) != 1:
            raise ValueError("Both instruments must use the same demo server and account currency")
        # No quality command until both new exports have passed identity/hash checks.
        for instrument, item in markets.items():
            command = ["dotnet", "run", "--project", str(QUALITY_PROJECT), "--configuration", "Release",
                       "--", "quality", str(output / item["manifest"])]
            job = {"instrument": instrument, "step": "quality", "status": "running"}
            status["jobs"].append(job)
            run.write_json(inventory, status)
            code = invoke(command, output / f"{instrument}-quality.log", execute)
            job.update(exit_code=code, status="completed" if code in (0, 4, 5) else "failed")
            run.write_json(inventory, status)
            if code not in (0, 4, 5):
                raise ValueError(f"{instrument}: data quality command failed: {code}")
            if inspect_export(output, instrument) != item:
                raise ValueError("Export changed during quality audit")
            report_path = output / item["manifest"].replace(".manifest.json", ".quality.json")
            report = run.document(report_path)
            expected = {0: "pass", 4: "review", 5: "fail"}[code]
            if (report["instrument"] != instrument or report["timeframe"] != "M1"
                    or report["bars"] != item["rows"] or report["verdict"] != expected):
                raise ValueError(f"{instrument}: inconsistent quality report")
            item.update(quality=expected, quality_report=report_path.name, quality_sha256=run.sha256(report_path),
                        missing_bars_in_session=report["missing_bars_in_session"],
                        bar_spread_p99=report["spread"]["percentile99"])
            run.write_json(inventory, status)

        if any(m["quality"] == "fail" for m in markets.values()):
            raise ValueError("A quality report failed; no plan emitted")
        plan = {"account_currency": next(iter(markets.values()))["account_currency"], "capital": capital,
                "markets": {instrument: {"manifest": m["manifest"], "contract": m["contract"],
                                          "spread_points": None, "commission_per_lot": None,
                                          "cost_source": COST_PLACEHOLDER} for instrument, m in markets.items()}}
        run.write_json(output / "plan.local.json", plan)
        status["status"] = "review_required" if any(m["quality"] == "review" for m in markets.values()) else "costs_required"
        run.write_json(inventory, status)
        print(f"{status['status']}: {inventory}. No backtests executed.")
        return 4 if status["status"] == "review_required" else 0
    except (OSError, KeyError, TypeError, ValueError, subprocess.SubprocessError) as exc:
        status.update(status="failed", error=str(exc))
        run.write_json(inventory, status)
        print(f"REFUSED: {exc}", file=sys.stderr)
        return 1


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True, help="new directory under repository data/")
    parser.add_argument("--capital", required=True, help="simulated starting capital in demo account currency")
    args = parser.parse_args()
    try:
        output = args.output.resolve()
        if not output.is_relative_to(run.ROOT / "data") or output == run.ROOT / "data":
            raise ValueError("Keep exports in a new directory under ignored repository data/")
        return collect(output, args.capital)
    except (OSError, ValueError) as error:
        print(f"REFUSED: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
