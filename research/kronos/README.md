# Kronos research diagnostics (spec 014 / 027 / 028)

Kronos remains **diagnostic only**: training cutoff and real-time availability are unverified. The CLI refuses Kronos confirmation and robustness (including registration evidence) until those gaps are resolved. Legacy forecasts are rejected. V2 CSV explicitly records origin, modeled availability and fixed expiry (origin + 1 hour), with one preregistered delay (15, 30 or 45 minutes) per file. This is a deliberate scenario assumption, not measured live latency. Batch timing is recorded separately. The research engine permits M15 entries only at modeled availability and rejects a fill whose chart price invalidates the predicted direction and ATR threshold. The holding duration is the remaining horizon; if no quote exists at expiry the time exit uses the next observed bar.

Use a clean reviewed local source checkout and separately reviewed local model and tokenizer directories (no downloads by the generator). Record the exact Git commit and independently approved artifact fingerprints. To compute the deterministic file-path/content fingerprint for inspection:
```sh
python -c "import sys; sys.path.insert(0,'research/kronos'); import forecast; print(forecast.snapshot_hash(sys.argv[1]))" /path/to/artifact
```

Then run using actual approved values (replace placeholders):
```sh
python research/kronos/forecast.py data/mt5/BTCUSD_M1_20250101_20260901.manifest.json data/kronos_v3.csv 2025-10-01T00:00:00Z 2026-08-31T21:00:00Z --replay-delay-minutes 15 --model-source /path/to/Kronos --source-commit <40hex> --model-dir /path/to/model --model-sha256 <64hex> --tokenizer-dir /path/to/tokenizer --tokenizer-sha256 <64hex>
```

The output sidecar (.provenance.json) contains source/artifact hashes, input/output hashes, settings, dependency versions, and batch compute durations. Discard a CSV without a complete matching sidecar. A hash is a content identity, not proof of model origin, training cutoff, or reproducibility across hardware. Verify the model release and broker New York+7 convention separately. No model inference in CI. Python 3.11+, torch, numpy, pandas, einops, huggingface_hub, safetensors, tqdm required for generation. Offline regression tests: `python -m unittest discover -s research/kronos -p 'test_*.py'`.

The CLI requires the matching v2 provenance sidecar, identical BTCUSD research payload hash and fixed delay. Its checks are consistency checks, not independent attestation. Do not optimize the delay after observing results; comparing multiple delay choices constitutes additional testing. Next: measure actual live end-to-end publication/compute latency from demo observation only, verify training cutoff, and review the forecast/data provenance independently. No real trading or protected evaluation.
