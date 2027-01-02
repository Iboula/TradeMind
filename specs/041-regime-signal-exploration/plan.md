# Plan
1. Fix historical payload digests, cutoff, four formulas and three horizons.
2. Validate original M1 schema/rows/hash/time/OHLC, construct causal contiguous candles, disjoint observations and weekly cost stress.
3. Run synthetic non-regression tests and reproduce all 48 historical half-cases without changing the design.
4. Use results as descriptive inputs to independent hypothesis proposal and review, never confirmation.
