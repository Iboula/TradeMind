# Plan
1. Implement pure bounded .NET adapter reusing frozen implementations and completed-bar aggregator.
2. Validate both inputs; reject stale next-open and output only direction markers.
3. Test parity, suffix invariance and failures on synthetic bars in CI.
4. Independently review and combine with the prospective observation kernel only in an approved fixed-end runner.
