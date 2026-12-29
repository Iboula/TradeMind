# Kronos forecasts (spec 014)

`forecast.py` makes hourly forecasts of BTC 15-minute bars with Kronos-mini (MIT, https://github.com/shiyu-coder/Kronos, weights `NeoQuasar/Kronos-mini` and `NeoQuasar/Kronos-Tokenizer-2k`). Each forecast at time t uses the 256 bars that closed by t, predicts 4 bars (one hour), averaging 3 samples with a fixed seed.

    git clone https://github.com/shiyu-coder/Kronos.git /tmp/kronos-src
    python -m venv /tmp/venv-kronos && /tmp/venv-kronos/bin/pip install torch numpy pandas einops huggingface_hub safetensors tqdm
    /tmp/venv-kronos/bin/python -I research/kronos/forecast.py <BTCUSD_M1 .csv.gz> kronos_btc_1h.csv 2025-10-01 2026-09-01

Then `trademind-backtest walk-forward --strategy kronos --kronos kronos_btc_1h.csv --from 2025-10-01 --train 4 --test 2`. Forecasts are not committed. Kronos is only judged from 2025-10-01: its training cutoff is not published and its weights were last updated on 2025-09-09. Downloads need huggingface.co, cas-server.xethub.hf.co and us.aws.cdn.hf.co.
