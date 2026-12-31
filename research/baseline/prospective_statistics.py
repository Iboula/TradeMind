"""Pure draft statistical kernel for spec 035; no I/O, CLI, registration or trading.

Inputs must be independently verified complete disjoint daily sufficient statistics.
This kernel cannot verify provenance, collection coverage or the experiment end date.
Until those gates exist it is for synthetic tests and independent review only.
"""
from dataclasses import dataclass
from datetime import date, timedelta
from fractions import Fraction
import random

START = date(2027, 1, 11)
END = date(2027, 7, 12)
WEEKS = 26
DRAWS = 20_000
MIN_VALID_DRAWS = 19_000
SEED = 20261231
# Exact frozen identity: instrument, broker symbol, family, variant, horizon, spread floor.
GOLD = ("XAUUSD", "XAUUSD-VIP", "time-of-day",
        "entry=03h, lookback=4 bars, target=1R", 60, 33)
BTC = ("BTCUSD", "BTCUSD", "rsi2-pullback",
       "rsi=5, stop=1xATR, target=1R", 240, 1894)
HYPOTHESES = (GOLD, BTC)


@dataclass(frozen=True)
class Day:
    server_day: date
    observations: int
    signed_points_sum: int
    cost_points_sum: int  # 1x side-specific spread, including frozen zero commission proxy


def _weeks(rows: list[Day], hypothesis: tuple) -> list[tuple[int, int]]:
    """Calendar slots contain (count, doubled-cost net point sum), including zeros."""
    weeks = [(0, 0) for _ in range(WEEKS)]
    horizon, floor = hypothesis[-2:]
    last = None
    for row in rows:
        day, n, gross, cost = (row.server_day, row.observations,
                               row.signed_points_sum, row.cost_points_sum)
        if (type(day) is not date or not START <= day < END
                or (last is not None and day <= last)):
            raise ValueError("Days must be unique, ordered and strictly within fixed server window")
        if (any(type(v) is not int for v in (n, gross, cost))
                or not 1 <= n <= 1439 // horizon or cost < n * floor):
            raise ValueError("Invalid disjoint count, integer points or spread floor")
        last = day
        i = (day - START).days // 7
        old_n, old_net = weeks[i]
        weeks[i] = old_n + n, old_net + gross - 2 * cost
    return weeks


def _score(weeks: list[tuple[int, int]]) -> dict:
    count = sum(n for n, _ in weeks)
    net = sum(s for _, s in weeks)
    active = sum(n > 0 for n, _ in weeks)
    # Earliest calendar week wins an exact tie; remove only a positive-sum week.
    best = max(range(WEEKS), key=lambda i: weeks[i][1])
    best_n, best_net = weeks[best]
    positive_best = best_net > 0
    loo = (Fraction(net - best_net, count - best_n)
           if positive_best and count > best_n else None)
    mean = Fraction(net, count) if count else None
    result = {
        "observations": count, "active_weeks": active, "calendar_weeks": WEEKS,
        "positive_weeks_2x": sum(s > 0 for _, s in weeks),
        "mean_net_2x_points": float(mean) if mean is not None else None,
        "removed_week_start": (START + timedelta(weeks=best)).isoformat() if positive_best else None,
        "leave_best_week_out_mean_2x_points": float(loo) if loo is not None else None,
        "bootstrap_lower_2x_points": None, "bootstrap_draws_requested": DRAWS,
        "bootstrap_draws_attempted": 0, "bootstrap_draws_valid": 0,
        "bootstrap_draws_zero_denominator": 0, "status": "insufficient_sample",
    }
    if count < 100 or active < 20:
        return result
    blocks = [(weeks[i][0] + weeks[i+1][0], weeks[i][1] + weeks[i+1][1])
              for i in range(0, WEEKS, 2)]
    rng = random.Random(SEED)  # reset per hypothesis, independent of input order
    samples = []
    for _ in range(DRAWS):
        chosen = rng.choices(blocks, k=13)
        n = sum(b[0] for b in chosen)
        if n:
            samples.append(Fraction(sum(b[1] for b in chosen), n))
    result.update(bootstrap_draws_attempted=DRAWS, bootstrap_draws_valid=len(samples),
                  bootstrap_draws_zero_denominator=DRAWS - len(samples))
    if len(samples) < MIN_VALID_DRAWS:
        result["status"] = "insufficient_bootstrap"
        return result
    samples.sort()
    # Frozen empirical lower order statistic floor(.025*(valid-1)).
    lower = samples[(len(samples) - 1) // 40]
    result["bootstrap_lower_2x_points"] = float(lower)
    result["status"] = ("meets_draft_signal_thresholds" if mean > 0 and lower > 0
                        and loo is not None and loo > 0 else "does_not_meet_draft_signal_thresholds")
    return result


def evaluate_kernel(inputs: dict[tuple, list[Day]]) -> dict:
    """Score both hypotheses, never an experiment verdict or authorization."""
    if set(inputs) != set(HYPOTHESES):
        raise ValueError("Both and only the frozen hypotheses are required")
    # Validate both before computing anything.
    weeks = {h: _weeks(inputs[h], h) for h in HYPOTHESES}
    return {
        "protocol": "prospective-statistical-kernel-draft-v1",
        "research_only": True, "registration_verified": False,
        "data_quality_verified": False, "fixed_end_verified": False,
        "execution_authorized": False,
        "results": [
            {"instrument": h[0], "broker_symbol": h[1], "strategy": h[2],
             "variant": h[3], "horizon_minutes": h[4], "spread_floor_points": h[5],
             **_score(weeks[h])} for h in HYPOTHESES
        ],
    }
