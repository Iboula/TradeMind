# Local registration workflow (no market data accessed)

Use a fresh window that has not started at initialization. Example only; change the dates for a real campaign and designate one canonical journal path.

campaign.json:
```json
{
  "name": "fresh-gold-btc-study",
  "start_utc": "2027-02-01T00:00:00Z",
  "end_utc": "2027-05-01T00:00:00Z"
}
```

```sh
dotnet run --project src/TradeMind.Backtesting.Cli -- experiment-init --journal ./campaign.jsonl --campaign ./campaign.json
dotnet run --project src/TradeMind.Backtesting.Cli -- experiment-register --journal ./campaign.jsonl --definition ./candidate.json
dotnet run --project src/TradeMind.Backtesting.Cli -- experiment-status --journal ./campaign.jsonl
```

The candidate JSON requires instrument, strategy, variant, git_commit, capital, spread_points, commission_per_lot, decision_timeframe_seconds, seed, minimum_trades and artifacts (each with role and sha256). Use full Git commit and actual SHA-256 digests. Required roles are build, research-manifest, research-payload, contract, robustness-report and execution-settings. Include external data/model artifacts as additional roles. Do not register placeholder hashes for real work. The current CLI validates formatting but cannot prove those bytes or robustness eligibility. It does not read any market data. Future evaluation must validate the full digest set against actual consumed bytes before reserving and reading the protected period. Neither holdout nor forward runs are available.
