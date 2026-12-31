# Kronos forecasts (spec 014 / 027)

Research diagnostics only. The historical output format represents the forecast origin, not independently measured publication/compute availability. The C# reader still treats that origin as immediately available. Do not treat these forecasts or any resulting P&L as promotion evidence. The training cutoff, model/tokenizer revisions, source commit and full environment need to be independently established before confirmation.

The generator now requires a BTCUSD demo M1 manifest, a verified payload, actual point size and contiguous complete M15 input windows. It refuses manifests spanning the reserved period before opening their payload, rejects disordered, duplicate or out-of-range M1 timestamps, excludes DST-ambiguous server times and does not overwrite outputs. New York+7 is an assumption inherited from the research engine; verify it for the actual broker. No real MT5 connection is needed.

Example (use only separately exported research data):
```sh
python research/kronos/forecast.py data/mt5/BTCUSD_M1_20250101_20260901.manifest.json data/kronos_v2.csv 2025-10-01T00:00:00Z 2026-08-31T21:00:00Z --model-source /path/to/reviewed/Kronos
```

Requires Python 3.11+, torch, numpy, pandas, einops, huggingface_hub, safetensors, tqdm and the reviewed local Kronos source. The current generator still resolves NeoQuasar/Kronos-mini and NeoQuasar/Kronos-Tokenizer-2k by model name (not pinned), and should not be used as confirmatory evidence. No model download or inference is performed by CI.

Run offline unit tests: `python -m unittest discover -s research/kronos -p 'test_*.py'`.

The old unverified forecasts and old SMT/ICT results are not directly comparable with the stricter implementation; rerun all candidates and retain failures. No real trades or reserved-period experiments.
