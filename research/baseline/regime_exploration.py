"""Fixed causal regime hypotheses on the already inspected v3 historical exports.

Exploratory only: no protected data, order simulation, model calls or trading.
"""
from __future__ import annotations

import argparse
from array import array
from collections import deque
import csv
from dataclasses import dataclass
from datetime import datetime, timezone
import gzip
import json
from pathlib import Path
import sys

import run
import signal_robustness

CUT = datetime(2025, 11, 1, tzinfo=timezone.utc)
HALVES = (("early", int(run.START.timestamp()), int(CUT.timestamp())),
          ("late", int(CUT.timestamp()), int(run.END.timestamp())))
FAMILIES = ("compression-breakout", "volatility-shock-fade", "trend-pullback-regime", "liquidity-sweep-reentry")
HORIZONS = (15, 60, 240)
FLOORS = {"XAUUSD": 33, "BTCUSD": 1894}
PAYLOADS = {
    "XAUUSD": "e4dc91c7523557df250b68e02c71651bdeeb3f1b2c6e9fd13ae13f85f6f09885",
    "BTCUSD": "4a1bc42cdcefa17af9f8ba4199c884352f557358772873ddf658107bf2e74f40",
}
HEADER = ("time", "open", "high", "low", "close", "tick_volume", "spread", "real_volume")


@dataclass(frozen=True)
class Bar:
    open: int
    high: int
    low: int
    close: int

    @property
    def span(self):
        return self.high - self.low


def signals(history: tuple[Bar, ...], current: Bar) -> dict[str, int]:
    """Fixed hypotheses; all prior bars and the current candle are fully closed."""
    if len(history) != 16:
        return {}
    old, recent = history[:8], history[8:]
    old_span, recent_span = sum(b.span for b in old), sum(b.span for b in recent)
    total = old_span + recent_span
    if not total or not current.span:
        return {}
    high, low = max(b.high for b in history), min(b.low for b in history)
    recent_high, recent_low = max(b.high for b in recent), min(b.low for b in recent)
    body = current.close - current.open
    trend = history[-1].close - history[0].open
    found = {}
    # 0.7 compression in average high-low range, then close beyond last eight bars.
    if 10 * recent_span <= 7 * old_span:
        if current.close > recent_high:
            found[FAMILIES[0]] = 1
        elif current.close < recent_low:
            found[FAMILIES[0]] = -1
    # Wide displacement and a close in the outer 25% of the current range.
    if 8 * current.span >= total and 2 * abs(body) >= current.span:
        if body > 0 and 4 * (current.high-current.close) <= current.span:
            found[FAMILIES[1]] = -1
        elif body < 0 and 4 * (current.close-current.low) <= current.span:
            found[FAMILIES[1]] = 1
    # Directional efficiency over the prior four hours, opposite body now.
    if 2 * abs(trend) >= total and 32 * abs(body) >= total and low <= current.close <= high:
        if trend > 0 and body < 0:
            found[FAMILIES[2]] = 1
        elif trend < 0 and body > 0:
            found[FAMILIES[2]] = -1
    # Sweep one prior extreme, close back within the prior range and opposite half.
    if current.high > high and current.low >= low and low <= current.close < high and 2*current.close <= current.high+current.low:
        found[FAMILIES[3]] = -1
    elif current.low < low and current.high <= high and low < current.close <= high and 2*current.close >= current.high+current.low:
        found[FAMILIES[3]] = 1
    return found


def load(item: dict, symbol: str) -> tuple[array, ...]:
    """Validate the complete exact original compressed export and every bar."""
    run.verify_inputs(item)
    m = run.document(Path(item["manifest"]))
    if (m["sha256"] != PAYLOADS[symbol] or m["columns"] != list(HEADER)
            or type(m["rows"]) is not int or m["rows"] <= 0):
        raise ValueError("Requires original reviewed v3 payload")
    columns = tuple(array("q") for _ in range(6))
    previous = None
    with gzip.open(item["payload"], "rt", encoding="utf-8", newline="") as handle:
        reader = csv.reader(handle, strict=True)
        if next(reader, None) != list(HEADER):
            raise ValueError("Invalid M1 header")
        for row in reader:
            if len(row) != 8 or any(not x.isascii() or not x.isdecimal() or len(x)>18 for x in row):
                raise ValueError("Invalid M1 integer fields")
            t, o, h, l, c, tv, spread, rv = map(int, row)
            if (t % 60 or not HALVES[0][1] <= t < HALVES[-1][2]
                    or previous is not None and t <= previous or not 0 < l <= min(o,c) <= max(o,c) <= h):
                raise ValueError("Invalid M1 ordering, period or OHLC")
            for col, val in zip(columns, (t,o,h,l,c,spread)):
                col.append(val)
            previous = t
    fmt = lambda t: datetime.fromtimestamp(t, timezone.utc).strftime("%Y-%m-%dT%H:%M:%S")
    if (len(columns[0]) != m["rows"] or fmt(columns[0][0]) != m["first_time"]
            or fmt(columns[0][-1]) != m["last_time"]):
        raise ValueError("Manifest row count/range mismatch")
    run.verify_inputs(item)
    return columns


def opportunities(data: tuple, start: int, end: int):
    """Yield only complete contiguous M15 candles with 16 consecutive prior candles."""
    from bisect import bisect_left
    times, opens, highs, lows, closes, spreads = data
    lo, hi = bisect_left(times,start), bisect_left(times,end)
    hist = deque(maxlen=16)
    prev_bucket = None
    i = lo
    while i < hi:
        t = times[i]
        if t % 900 or i+14 >= hi or times[i+14] != t+840:
            hist.clear()
            prev_bucket = None
            i += 1
            continue
        if prev_bucket is None or t != prev_bucket+900:
            hist.clear()
        bar = Bar(opens[i], max(highs[i:i+15]), min(lows[i:i+15]), closes[i+14])
        if len(hist)==16:
            # Entry must be next minute immediately after completed candle.
            yield i+15, t+900, signals(tuple(hist), bar)
        hist.append(bar)
        prev_bucket=t
        i+=15


def evaluate(data, start, end, floor):
    times, opens, _, _, _, spreads = data
    rows = {(family,h): {} for family in FAMILIES for h in HORIZONS}
    last_exit = {k: -1 for k in rows}
    counts = {k:[0,0,0] for k in rows}  # signals, gap/tail/day exclusions, overlap exclusions
    for i,t,found in opportunities(data,start,end):
        for f,side in found.items():
            for h in HORIZONS:
                key=f,h
                counts[key][0]+=1
                if (i+h>=len(times) or times[i]!=t or times[i+h]!=t+h*60
                        or times[i+h]>=end or t//86400!=times[i+h]//86400):
                    counts[key][1]+=1
                    continue
                if t<last_exit[key]:
                    counts[key][2]+=1
                    continue
                last_exit[key]=times[i+h]
                day=t//86400
                n,g,c=rows[key].get(day,(0,0,0))
                gross=side*(opens[i+h]-opens[i])
                cost=max(floor,spreads[i if side==1 else i+h])
                rows[key][day]=(n+1,g+gross,c+cost)
    output=[]
    for (f,h),days in rows.items():
        n=sum(v[0] for v in days.values())
        mean=sum(v[1]-v[2] for v in days.values())/n if n else None
        res=signal_robustness.stress({"non_overlapping_days":[{"server_day":d,"observations":v[0],
                "signed_points_sum":v[1],"cost_points_sum":v[2]} for d,v in sorted(days.items())],
              "non_overlapping_evaluated":n,"active_server_days":len(days),"non_overlapping_mean_net_points":mean})
        total,gap,overlap=counts[f,h]
        if total!=gap+overlap+n:
            raise ValueError("Signal accounting mismatch")
        output.append({"strategy":f,"minutes":h,"signals":total,"excluded_gap_tail_day":gap,
                       "excluded_overlap":overlap,**res})
    return output


def explore(plan_path: Path, output: Path):
    plan_sha=run.sha256(plan_path)
    plan=run.preflight(plan_path)
    if (plan["account_currency"]!="EUR" or plan["capital"]!="100"
            or any(item["spread_points"]!=FLOORS[s] or item["commission_per_lot"]!="0"
                   or item["payload_sha256"]!=PAYLOADS[s] for s,item in plan["markets"].items())):
        raise ValueError("Original EUR v3 cost proxy and payload required")
    if output.exists():
        raise FileExistsError("New report path required")
    results=[]
    for symbol in run.INSTRUMENTS:
        data=load(plan["markets"][symbol],symbol)
        for name,start,end in HALVES:
            results.extend({"instrument":symbol,"half":name,**r} for r in evaluate(data,start,end,FLOORS[symbol]))
        del data
    if run.sha256(plan_path)!=plan_sha:
        raise ValueError("Plan changed during study")
    for item in plan["markets"].values():
        run.verify_inputs(item)
    report={"protocol":"regime-exploration-v1","research_only":True,"diagnostic_only":True,
            "execution_authorized":False,"protected_period_access":False,"family_size":48,
            "window":[run.START.date().isoformat(),run.END.date().isoformat()],"split":CUT.date().isoformat(),
            "plan_sha256":plan_sha,"payload_sha256":PAYLOADS,
            "cost_proxy":"Side-specific spread floor, zero commission proxy; no capital or order simulation.",
            "limitations":"Both halves are previously inspected research data; no independent confirmation or promotion. Server wall time encoded as epoch.",
            "results":results}
    with output.open("x",encoding="utf-8") as handle:
        json.dump(report,handle,indent=2,allow_nan=False)
        handle.write("\n")
    return report


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--plan",type=Path,required=True)
    p.add_argument("--output",type=Path,required=True)
    args=p.parse_args()
    try:
        explore(args.plan,args.output)
        return 0
    except (ValueError, OSError, TypeError, KeyError) as exc:
        print(f"REFUSED: {exc}",file=sys.stderr)
        return 1


if __name__=="__main__":
    sys.exit(main())
