# From research to registration

From a clean Git checkout, build the CLI normally so .NET includes the full SourceRevisionId in AssemblyInformationalVersion. Use actual research-only files (ending no later than 2026-09-01 server time, exclusive). Replace instrument, strategy and variant with the existing registered labels; this is a command example, not a strategy recommendation.

```sh
dotnet run --project src/TradeMind.Backtesting.Cli --configuration Release -- robustness --bars path/to/bars.manifest.json --spec path/to/contract.json --strategy squeeze-breakout --variant "<exact label>" --capital 300 --min-trades 30 --evidence-dir ./evidence
dotnet run --project src/TradeMind.Backtesting.Cli --configuration Release -- experiment-register --journal ./campaign.jsonl --definition ./evidence/candidate.json --evidence ./evidence
```

Use a new evidence directory for every research run. Negative robustness evidence can be captured but cannot be registered. Registration verifies the actual blobs, including research data and required report cases. Do not commit sensitive broker exports to Git. Keep evidence and journal under controlled storage. Existing hand-written definitions no longer suffice. No protected evaluation is available.
