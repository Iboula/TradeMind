"""Research-only batch: fixed price-strategy matrix, no MT5 connection or protected evaluation."""
from __future__ import annotations

import argparse
import hashlib
import json
import subprocess
import sys
from datetime import datetime, timezone
from decimal import Decimal, InvalidOperation
from pathlib import Path

FAMILIES = ("donchian", "opening-range", "ema-pullback", "squeeze-breakout",
            "rsi2-pullback", "time-of-day", "rsi2-calm", "ict-liquidity")
INSTRUMENTS = ("XAUUSD", "BTCUSD")
BROKER_SYMBOLS = {"XAUUSD": "XAUUSD-VIP", "BTCUSD": "BTCUSD"}
START = datetime(2025, 1, 1, tzinfo=timezone.utc)
END = datetime(2026, 9, 1, tzinfo=timezone.utc)
FAMILY_SIZE = len(FAMILIES) * len(INSTRUMENTS)
FAMILY_ALPHA = Decimal("0.05")
CASE_ALPHA = FAMILY_ALPHA / FAMILY_SIZE
RANDOM_RUNS = 999
VERDICTS = {0: "edge", 7: "no_edge", 8: "inconclusive"}
ROOT = Path(__file__).resolve().parents[2]
CLI = ROOT / "src/TradeMind.Backtesting.Cli/bin/Release/net9.0/trademind-backtest.dll"


def sha256(path: Path) -> str:
    with path.open("rb") as handle:
        return hashlib.file_digest(handle, "sha256").hexdigest()


def document(path: Path) -> dict:
    result = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(result, dict):
        raise ValueError(f"Expected a JSON object: {path}")
    return result


def timestamp(value: str) -> datetime:
    result = datetime.fromisoformat(value)
    if result.utcoffset() is None:
        raise ValueError("Manifest timestamp must include an explicit offset")
    return result.astimezone(timezone.utc)


def number(value, *, positive=False) -> str:
    if isinstance(value, bool):
        raise ValueError("Boolean is not a numeric setting")
    try:
        result = Decimal(str(value))
    except InvalidOperation as error:
        raise ValueError("Invalid numeric setting") from error
    if not result.is_finite() or result < 0 or (positive and result == 0):
        raise ValueError("Invalid numeric setting")
    return format(result, "f")


def preflight(plan_path: Path) -> dict:
    """Inspect every manifest before opening any payload; require the exact research interval."""
    plan_path = plan_path.resolve()
    raw = document(plan_path)
    if set(raw) != {"account_currency", "capital", "markets"}:
        raise ValueError("Plan requires only account_currency, capital, markets")
    currency = raw["account_currency"]
    if not isinstance(currency, str) or len(currency) != 3 or not currency.isupper():
        raise ValueError("Expected explicit three-letter account currency")
    capital = number(raw["capital"], positive=True)
    markets = raw["markets"]
    if not isinstance(markets, dict) or set(markets) != set(INSTRUMENTS):
        raise ValueError("Plan must contain exactly XAUUSD and BTCUSD")
    prepared = {}
    for instrument in INSTRUMENTS:
        item = markets[instrument]
        if set(item) != {"manifest", "contract", "spread_points", "commission_per_lot", "cost_source"}:
            raise ValueError(f"{instrument}: missing or unknown market settings")
        manifest_path = (plan_path.parent / item["manifest"]).resolve()
        contract_path = (plan_path.parent / item["contract"]).resolve()
        m = document(manifest_path)
        if (m["schema_version"] != 1 or m["dataset"] != "bars" or m["instrument"] != instrument
                or m["broker_symbol"] != BROKER_SYMBOLS[instrument]
                or m["source"]["account"] != "demo" or m["time_basis"] != "broker_server_time"
                or m["timeframe"] != "M1" or m["price_unit"] != "points"
                or timestamp(m["requested_from"]) != START or timestamp(m["requested_to"]) != END):
            raise ValueError(f"{instrument}: requires separate demo M1 research export 2025-01-01 to 2026-09-01 exclusive")
        name = m["file"]
        if not isinstance(name, str) or Path(name).name != name or any(x in name for x in ("/", "\\", "..")):
            raise ValueError("Invalid payload filename")
        payload = manifest_path.parent / name
        spec = document(contract_path)
        contract = spec["specification"]
        if (spec["schema_version"] != 1 or spec["source"]["account"] != "demo"
                or contract["broker_symbol"] != BROKER_SYMBOLS[instrument]
                or spec["source"]["server"] != m["source"]["server"]
                or not m["source"]["server"].strip()
                or contract["instrument"] != instrument or contract["account_currency"] != currency
                or Decimal(contract["point"]) != Decimal(m["point"])):
            raise ValueError(f"{instrument}: contract and dataset disagree")
        spread = item["spread_points"]
        if type(spread) is not int or spread <= 0:
            raise ValueError("Spread must be a positive integer in points")
        if not isinstance(item["cost_source"], str) or not item["cost_source"].strip() or item["cost_source"].startswith("EXAMPLE ONLY"):
            raise ValueError("Record the source of commission and spread")
        prepared[instrument] = {
            "broker_symbol": BROKER_SYMBOLS[instrument], "broker_server": m["source"]["server"],
            "manifest": str(manifest_path), "contract": str(contract_path), "payload": str(payload),
            "manifest_sha256": sha256(manifest_path), "contract_sha256": sha256(contract_path),
            "payload_sha256": m["sha256"].lower(), "spread_points": spread,
            "commission_per_lot": number(item["commission_per_lot"]), "cost_source": item["cost_source"],
        }
    if len({item["broker_server"] for item in prepared.values()}) != 1:
        raise ValueError("Both instruments must use the same demo server")
    for item in prepared.values():
        verify_inputs(item)
    return {"account_currency": currency, "capital": capital, "markets": prepared,
            "research_from": START.date().isoformat(), "research_to_exclusive": END.date().isoformat(),
            "families": list(FAMILIES), "split": "0.6", "timeframe": 15, "random_runs": RANDOM_RUNS, "minimum_trades": 30,
            "family_size": FAMILY_SIZE, "family_alpha": str(FAMILY_ALPHA), "case_alpha": str(CASE_ALPHA)}


def verify_inputs(item: dict) -> None:
    for role in ("manifest", "contract", "payload"):
        if sha256(Path(item[role])) != item[f"{role}_sha256"]:
            raise ValueError(f"Input hash mismatch: {role}")


def write_json(path: Path, value: dict) -> None:
    temporary = path.with_suffix(".tmp")
    temporary.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    temporary.replace(path)


def run_batch(plan: dict, output: Path, cli: Path = CLI, execute=subprocess.run) -> int:
    """Persist all job statuses, including refusal, timeout and missing result. No selective reruns."""
    if (plan["family_size"] != FAMILY_SIZE or plan["random_runs"] != RANDOM_RUNS
            or Decimal(plan["case_alpha"]) != CASE_ALPHA or Decimal(plan["family_alpha"]) != FAMILY_ALPHA):
        raise ValueError("Fixed family screening protocol required")
    cli = cli.resolve()
    build = sha256(cli)
    output.mkdir(parents=True, exist_ok=False)
    jobs = [{"instrument": symbol, "strategy": family, "status": "pending"}
            for symbol in INSTRUMENTS for family in FAMILIES]
    summary = {"protocol": "sprint3-baseline-v3", "research_only": True,
               "family_status": "incomplete", "family_screen_candidates": [],
               "cli_sha256": build, "plan": plan, "jobs": jobs}
    write_json(output / "summary.json", summary)
    for job in jobs:
        symbol, family = job["instrument"], job["strategy"]
        source = plan["markets"][symbol]
        path = output / f"{symbol}-{family}.json"
        command = ["dotnet", str(cli), "validate", "--bars", source["manifest"], "--spec", source["contract"],
                   "--strategy", family, "--capital", plan["capital"], "--spread", str(source["spread_points"]),
                   "--commission", source["commission_per_lot"], "--timeframe", str(plan["timeframe"]),
                   "--split", plan["split"], "--random-runs", str(plan["random_runs"]),
                   "--research-family-size", str(FAMILY_SIZE), "--min-trades", str(plan["minimum_trades"]), "--out", str(path.resolve())]
        job["command"] = command
        job["status"] = "running"
        write_json(output / "summary.json", summary)
        try:
            verify_inputs(source)
            if sha256(cli) != build:
                raise ValueError("CLI changed during the batch")
            with path.with_suffix(".log").open("w", encoding="utf-8") as log:
                result = execute(command, stdout=log, stderr=subprocess.STDOUT, check=False, timeout=7200)
            job["exit_code"] = result.returncode
            verify_inputs(source)
            if sha256(cli) != build:
                raise ValueError("CLI changed during the batch")
            if result.returncode not in VERDICTS:
                raise ValueError(f"CLI refused or failed: {result.returncode}")
            report = document(path)
            if (report["instrument"] != symbol or report["strategy"] != family
                    or report["capital_mode"] != "continuous"
                    or report["verdict"] != VERDICTS[result.returncode]):
                raise ValueError("Report identity, verdict or capital mode mismatch")
            benchmark = report["benchmark"]
            alpha = Decimal(str(report["significance"]))
            p_value = Decimal(str(benchmark["p_value_average_r"]))
            if (alpha != CASE_ALPHA or benchmark["runs"] != RANDOM_RUNS
                    or not p_value.is_finite() or not Decimal(1) / (RANDOM_RUNS + 1) <= p_value <= 1
                    or (report["verdict"] == "edge" and p_value >= CASE_ALPHA)):
                raise ValueError("Report does not satisfy the fixed family screening protocol")
            stats = report["out_of_sample"]
            incomplete = stats["incomplete_decision_bars"]
            if type(incomplete) is not int or incomplete < 0:
                raise ValueError("Invalid incomplete decision bucket count")
            job.update(status="completed", verdict=report["verdict"], benchmark_p=str(p_value),
                       family_adjusted_p=str(min(Decimal(1), p_value * FAMILY_SIZE)), variant=report["selected_variant"],
                       trades=stats["trades"], net_profit=stats["net_profit"], average_r=stats["average_r"],
                       mark_to_market_drawdown_percent=stats["mark_to_market_drawdown_percent"],
                       incomplete_decision_bars=incomplete,
                       report_sha256=sha256(path))
        except (OSError, ValueError, KeyError, TypeError, InvalidOperation, subprocess.SubprocessError) as error:
            job.update(status="failed", error=str(error))
        write_json(output / "summary.json", summary)
    complete = all(job["status"] == "completed" for job in jobs)
    if complete:
        summary["family_status"] = "complete"
        summary["family_screen_candidates"] = [f"{job['instrument']}:{job['strategy']}"
                                               for job in jobs if job["verdict"] == "edge"]
    write_json(output / "summary.json", summary)
    return 0 if complete else 1


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--plan", type=Path, required=True)
    parser.add_argument("--output", type=Path, help="new directory; omit for preflight only")
    args = parser.parse_args()
    try:
        plan = preflight(args.plan)
        if args.output is None:
            print(json.dumps(plan, indent=2))
            print("Preflight only: no backtests executed.")
            return 0
        return run_batch(plan, args.output.resolve())
    except (OSError, ValueError, KeyError, TypeError, InvalidOperation) as error:
        print(f"REFUSED: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
