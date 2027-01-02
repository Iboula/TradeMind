# 041 — Fixed causal regime signal exploration

## Story
As the Quant Lab researcher, I want to test qualitatively new causal hypotheses, rather than rerun the same screened strategies indefinitely. This is an exploratory study, never validation of a trading strategy.

## Fixed design

Use only the exact already inspected VT Markets demo v3 M1 export digests (2025-01-01 to 2026-09-01 exclusive), original EUR cost proxy and fixed split 2025-11-01. Both chronological halves cold-start independently, neither is untouched. Group exactly consecutive M1 into complete server-clock-aligned M15 candles; reset 16-bar warmup on missing data, and use only the previous 16 complete candles and current complete candle. No signal is allowed to observe its entry or future price. Enter at the next exact M1 open and evaluate 15/60/240-minute future open; skip gap/tail/cross-day/cross-half windows, greedily disallow overlapping observations per family and horizon.

Fixed families, no adaptive parameter search:
- Compression breakout: recent eight average high-low range <=70% of the preceding eight, then a close beyond recent eight extremes.
- Volatility shock fade: current high-low >=2x preceding 16 mean range, body >=half current range, close in outer quarter in body direction; fade.
- Trend pullback regime: prior absolute directional move >=half summed prior ranges, current opposite body >=half prior mean range, close within prior extremes; resume trend.
- Liquidity sweep reentry: breach exactly one prior 16-bar extreme, close back within prior extremes in opposite half of current candle; fade sweep. This is not a complete ICT strategy.

Each of 24 market/family/horizon combinations is reported in both halves. Evaluate signed integer points, side-specific spread proxy (floor 33 Gold/1894 BTC, zero commission proxy), doubled costs, leave-best-week-out mean and existing weekly descriptive bootstrap (48 cases, 20,000 draws). No position sizing, stop/target simulation, monetary profit claim or orders. All hypotheses and outcomes returned including insufficient samples.

## Independent review and next step
No protected data or prospective registration. These retrospective results must not alter draft spec 035 or enter its future window. A positive mean is insufficient; report both halves, sample counts, bootstrap limits and cost assumptions. Need separate new future-only preregistration for any candidate considered later. Models can critique the hypotheses but cannot authorize execution or access data.

## Local run on supplied original historical exports
48 half-cases, 36 with descriptive bootstrap and 12 insufficient weeks. Early half 1 positive doubled-cost mean, late half 5; only Gold compression-breakout 240m positive in both and after dropping best week in each. Both adjusted lower bounds negative. No positive bootstrap bound in either half. 240m is not a scalping holding horizon. This is additional exploration, not independently validated edge or permission to trade.
