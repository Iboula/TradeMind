# Sprint 2A — Fixed historical research baseline

The 2026-12-29 diagnostic used independently refilled monthly accounts. The new matrix is an exploratory rerun using continuous capital on each out-of-sample window. It does not reproduce the old walk-forward methodology or establish a clean holdout.

## Operator quick start (Windows, from repository root)

Activate the installed MT5 data-service virtual environment, open your VT Markets **demo** terminal, and choose a new directory. The following example uses 100 in the actual demo account currency for **simulation**, not a live account balance or recommendation:
```powershell
python research/baseline/collect_vtmarkets.py --output data/vtmarkets/research-001 --capital 100
```
Requires the `trademind-mt5` entry point on PATH and .NET 9 SDK. The collector runs only specifications, M1 export and data-quality audit, with no `--allow-partial` and no backtest. It writes `collection.json`, per-market logs, market manifest/payload/spec, quality reports and (unless a quality report fails) an incomplete `plan.local.json` in that directory. A review exit (4) requires manual examination; a failed quality report yields no plan. The p99 in the inventory is the observed **bar** spread, not a verified executable cost. A human must enter defensible spread and documented round-trip commission in the actual currency; the unpriced plan is deliberately refused by the backtest. See the detailed process below. After review, use the generated plan path instead of the example. Share the inventory and quality reports first; never share account credentials or commit broker data.

## Detailed manual process

1. On the Windows demo MT5 machine export **separate** GOLD and BTC M1 files for 2025-01-01 through 2026-09-01 exclusive, plus actual symbol specs. Use VT Markets demo, exact MT5 symbol `XAUUSD-VIP` for instrument `XAUUSD`, and `BTCUSD` for instrument `BTCUSD`. Use the same demo server for both exports and their specs. The server name is taken from the actual terminal; matching labels alone do not independently attest broker identity. Record commission per lot round trip in the actual account currency; no real account or order. Export using the existing read-only MT5 service. Never use a file extending into the reserved period.
Example export commands from an activated read-only MT5 service on Windows (choose the output directory as documented in its README):
```powershell
trademind-mt5 specs --symbol XAUUSD-VIP --instrument XAUUSD
trademind-mt5 bars --symbol XAUUSD-VIP --instrument XAUUSD --timeframe M1 --from 2025-01-01 --to 2026-09-01
trademind-mt5 specs --symbol BTCUSD --instrument BTCUSD
trademind-mt5 bars --symbol BTCUSD --instrument BTCUSD --timeframe M1 --from 2025-01-01 --to 2026-09-01
```

2. Copy plan.example.json to plan.local.json beside it and replace example costs and paths. Capital and currency must agree with actual contract account currencies; the example is the prior simulated 300 EUR research setting, not a recommendation. If both contracts use USD, set USD and explicitly choose a simulated capital. Never commit broker files.
3. Build from the reviewed repository:
```sh
dotnet build src/TradeMind.Backtesting.Cli --configuration Release
python research/baseline/run.py --plan research/baseline/plan.local.json
python research/baseline/run.py --plan research/baseline/plan.local.json --output data/baseline/run-001
```

The first Python command verifies all manifest boundaries, contract identity and hashes without launching the engine. The second requires a new directory and records all 16 fixed jobs, CLI hash, settings, input hashes, logs, report hashes and outcome metrics. Only the CLI's research validate command is invoked: 60% temporal training, 40% testing, no refill, M15 decisions, 999 random runs, minimum 30 trades. No custom strategy flags, no retries, no protected commands. A completed no-edge or inconclusive report is a valid result; failures are retained. A batch with failures returns 1. Stop and investigate errors before comparing runs.

Run pure Python tests with `python -m unittest discover -s research/baseline -p 'test_*.py'`. These use synthetic metadata and mocked CLI responses, not market results.

Version 2: the fixed 16-case family uses the CLI exploratory Bonferroni-style threshold 0.05/16 = 0.003125 for the random-entry comparison. With 999 simulations the +1 minimum attainable p-value is 0.001 (200 simulations cannot reach the threshold). Each report must attest the threshold and simulation count; a failed/missing case leaves the family incomplete and no batch candidates are emitted. The summary also records min(1, p × 16) for the random-entry statistic. The 95% bootstrap interval and matched-direction checks remain separate research screens, not simultaneous confidence intervals.

Limitations: the random-entry statistic is not a calibrated null, and the data and other hypotheses were examined previously. The correction is limited to this predeclared batch; it does not correct all historical trials, validate a discovery or justify promotion. CLI hash does not attest the full build/runtime. Preflight only checks metadata and content hashes; .NET verifies row syntax, timestamps and range before strategies. Files must be trusted research exports; a dishonest manifest can disguise data and hash checks alone do not prove provenance. No live orders. Kronos/SMT are excluded from this price-only matrix pending a separate external-input causality audit. Keep outputs under ignored data/ and do not commit sensitive exports.

Version 3: decision buckets require every aligned M1 (or M5 for generic engine use) observation before a decision is admitted. Incomplete observed nonterminal buckets are discarded and their count is reported. Open positions still use each observed base bar for exits and valuation. No synthetic candles, no arbitrary deletion of extreme prices, and no assumption that a missing BTC CFD interval is a market holiday. Rolling indicators may still span valid complete bars separated by a gap. Compare only results produced under the same protocol; existing version 2 data are not directly comparable.

Cost sensitivity: a demo statement with zero observed commission can support a clearly labeled zero-commission exploratory scenario, not a claim about historical/real fees. Use the observed p99 of M1 minimum spreads as a documented proxy, not actual executable spread. Positive cost stress and verified historical ticks/commission are separate requirements before confirmation. Do not change risk or capital to make a losing strategy appear profitable.


## Capital feasibility diagnostic (spec 032)

The completed 100 EUR v3 baseline is the immutable parent of this exploratory matrix. Replay each selected label on the identical historical 40% window, with the same costs and risk engine, at simulated 100/300/1000/3000 EUR. First reproduce all statistics at 100 EUR for each case; a mismatch blocks its higher-capital replays. Verify baseline report hashes, input/build hashes, dates, label and signal accounting. No tuning, refills, protected data, external data, random comparison, candidate promotion or edge verdict. The 64 replays are descriptive and dependent; they do not establish an optimal capital or isolate direction quality from selection/position occupancy. Rejection codes report the first reason recorded by the engine, not every contributing condition.

From the repository root after building Release:
```cmd
python research/baseline/diagnose.py --plan data/vtmarkets/research-001/plan.exploratory-v3.json --baseline data/baseline/run-001 --output data/baseline/diagnostic-001
```
Use the same machine/paths and culture as the baseline (variant labels are culture-dependent in the current CLI). Keep results local and upload only reviewed diagnostics; never commit datasets or account credentials. The summary records all completed/failed/blocked cases and report hashes. A successful exit only attests completion, not profitability.


## Signal direction audit (spec 033)

Audits the same 16 frozen v3 baseline labels at fixed 15/60/240 minute horizons without positions or risk sizing. Always-flat strategy state; completed aligned M15 buckets only. The label is the signed change between the next admissible M1 bid-open and the exact future M1 bid-open, with side-specific spread floored by the plan and round-trip commission converted to points using the contract snapshot. Stops, targets, leverage and account state are not simulated. Exclude stale entries, entries immediately after gaps, incomplete horizon paths, horizon ends beyond the window and crossings of the broker server day (swap not modeled). Report exclusions, raw and cost-adjusted means, same-time inverted direction, expected symmetric-direction cost-adjusted mean, days and a greedy nonoverlapping subset. A nonoverlapping subset is not proof of independence. These are descriptive measurements on previously examined data, not a calibrated hypothesis test or promotion gate.

```cmd
python research/baseline/signal_audit.py --plan data/vtmarkets/research-001/plan.exploratory-v3.json --baseline data/baseline/run-001 --output data/baseline/signal-audit-001
```

No external input, no protected period, no tuning and no live trading. Preserve the original plan and machine culture; results may differ from capital replay because always-flat state permits overlapping opportunities.


## Signal audit v2 / weekly stress (spec 034)

Preserve signal-audit-001 (v1). V2 adds only broker-day aggregate sums for the greedy disjoint set. The stress analyzer refuses any changed v1 metric, hashes and plan must match. Run:
```cmd
python research/baseline/signal_audit.py --plan data/vtmarkets/research-001/plan.exploratory-v3.json --baseline data/baseline/run-001 --output data/baseline/signal-audit-002
python research/baseline/signal_robustness.py --prior data/baseline/signal-audit-001 --current data/baseline/signal-audit-002 --output data/baseline/signal-stress-001.json
```
For all 48 fixed combinations (including empty cases), show 1x/1.5x/2x costs in points, positive active weeks and leave-best-week-out at 2x. Resample whole active calendar weeks with replacement (20,000 deterministic draws, minimum 12 active weeks) and report the one-sided empirical lower quantile 0.05/48 at 2x. This is an exploratory descriptor, not a calibrated simultaneous confidence bound: weekly exchangeability is unverified, inactive weeks are not sampled, the historical period is repeatedly inspected, and costs/ticks are proxies. No candidate promotion or trading.


## Prospective proposal (spec 035 — draft only)

No historical stress lower bound was positive. Review the frozen two-hypothesis proposal and check its original report identity without accessing data:
```cmd
python research/baseline/check_prospective_proposal.py --proposal research/baseline/prospective-signal-proposal.json --stress data/baseline/signal-stress-001.json
```
A successful check is not registration, authorization, or evaluation. The proposed future window is valid only after the complete reviewed evaluator and plan receive an independent timestamped anchor before the start; otherwise replace the draft with a new future-only window. Existing protected evaluation remains locked.
