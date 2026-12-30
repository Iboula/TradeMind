# Plan

1. Extend the verified MT5 reader with a pre-payload manifest callback.
2. Define the research-only policy in Backtesting.Application and apply it to primary and reference data.
3. Gate protected CLI commands before any dataset read; reject reserved timestamps in external inputs.
4. Add prefix/suffix diagnostics at multiple cuts and targeted synthetic regression tests.
5. Run build/tests in CI. Re-enable protected evaluation only in a separate reviewed change covering frozen experiment provenance, trial reservation and controlled release of results.
