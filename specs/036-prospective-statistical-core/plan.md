# Plan
1. Implement pure Python kernel with fixed calendar, cost and decision constants.
2. Validate both sets of inputs before scoring. Test independent synthetic resampling reference, weighted mean, thresholds, invalid data and reproducibility.
3. Use existing baseline unittest CI discovery; do not expose a CLI or add market-data permissions.
4. Next: independently review, implement quality/coverage contract and prospective extractor, then independent anchor and end-only runner. No registration here.
