# Kronos research diagnostics (spec 014 / 027 / 028)

Kronos remains **diagnostic only**: training cutoff and real-time availability are unverified. The CLI refuses Kronos confirmation and robustness (including registration evidence) until those gaps are resolved. Legacy forecasts have an origin timestamp, not verified availability. The producer now makes provenance explicit; measured offline batch inference duration is not a live latency measurement or a causal entry timestamp.

Use a clean reviewed local source checkout and separately reviewed local model and tokenizer directories (no downloads by the generator). Record the exact Git commit and independently approved artifact fingerprints. To compute the deterministic file-path/content fingerprint for inspection:
```sh
python -c "import sys; sys.path.insert(0,'research/kronos'); import forecast; print(forecast.snapshot_hash(sys.argv[1]))" /path/to/artifact
```

Then run using actual approved values (replace placeholders):
```sh
python research/kronos/forecast.py data/mt5/BTCUSD_M1_20250101_20260901.manifest.json data/kronos_v3.csv 2025-10-01T00:00:00Z 2026-08-31T21:00:00Z --model-source /path/to/Kronos --source-commit <40hex> --model-dir /path/to/model --model-sha256 <64hex> --tokenizer-dir /path/to/tokenizer --tokenizer-sha256 <64hex>
```

The output sidecar (.provenance.json) contains source/artifact hashes, input/output hashes, settings, dependency versions, and batch compute durations. Discard a CSV without a complete matching sidecar. A hash is a content identity, not proof of model origin, training cutoff, or reproducibility across hardware. Verify the model release and broker New York+7 convention separately. No model inference in CI. Python 3.11+, torch, numpy, pandas, einops, huggingface_hub, safetensors, tqdm required for generation. Offline regression tests: `python -m unittest discover -s research/kronos -p 'test_*.py'`.

Next: version the forecast contract with origin, availability and expiry; measure end-to-end latency or preregister a defensible replay delay, then compare predicted price to price at execution. Until then never treat the origin as availability for a confirmatory test.
