"""Hourly Kronos forecasts of BTC 15-minute bars, using only bars closed before each forecast time."""
import sys, time, gzip, csv
import numpy as np, pandas as pd, torch
sys.path.insert(0, "/tmp/kronos-src")
from model import Kronos, KronosTokenizer, KronosPredictor

bars_path, out_path, start, end = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4]
limit = int(sys.argv[5]) if len(sys.argv) > 5 else None
lookback, pred_len, batch = 256, 4, 32
torch.manual_seed(0); np.random.seed(0)
torch.set_num_threads(4)

# Server time (NY+7) M1 bid bars in points -> UTC 15-minute bars in dollars.
df = pd.read_csv(bars_path, compression="gzip")
server = pd.to_datetime(df["time"], unit="s")
ny = (server - pd.Timedelta(hours=7)).dt.tz_localize("America/New_York", ambiguous="NaT", nonexistent="NaT")
df["utc"] = ny.dt.tz_convert("UTC")
df = df.dropna(subset=["utc"]).set_index("utc")
for c in ("open", "high", "low", "close"): df[c] = df[c] / 100.0
m15 = df.resample("15min", label="left", closed="left").agg({"open": "first", "high": "max", "low": "min", "close": "last", "tick_volume": "sum"}).dropna()
m15 = m15.rename(columns={"tick_volume": "volume"})

tokenizer = KronosTokenizer.from_pretrained("NeoQuasar/Kronos-Tokenizer-2k")
model = Kronos.from_pretrained("NeoQuasar/Kronos-mini")
predictor = KronosPredictor(model, tokenizer, device="cpu", max_context=512)

# A forecast at time t uses the 256 bars that closed at or before t (bar open <= t - 15 min).
times = pd.date_range(pd.Timestamp(start, tz="UTC"), pd.Timestamp(end, tz="UTC"), freq="1h", inclusive="left")
index = m15.index
rows, jobs = [], []
for t in times:
    last = index.searchsorted(t - pd.Timedelta(minutes=15), side="right") - 1
    if last < lookback or index[last] != t - pd.Timedelta(minutes=15): continue
    jobs.append((t, last))
if limit: jobs = jobs[:limit]
print(f"{len(jobs)} forecasts", flush=True)
began = time.time()
with open(out_path, "w", newline="") as f:
    w = csv.writer(f); w.writerow(["forecast_utc", "last_close", "predicted_close_1h", "predicted_high_1h", "predicted_low_1h"])
    for i in range(0, len(jobs), batch):
        chunk = jobs[i:i + batch]
        dfs, xs, ys = [], [], []
        for t, last in chunk:
            window = m15.iloc[last - lookback + 1:last + 1]
            dfs.append(window[["open", "high", "low", "close", "volume"]].reset_index(drop=True))
            xs.append(pd.Series(window.index.tz_localize(None)))
            ys.append(pd.Series(pd.date_range(t.tz_localize(None), periods=pred_len, freq="15min")))
        preds = predictor.predict_batch(dfs, xs, ys, pred_len=pred_len, T=1.0, top_p=0.9, sample_count=3, verbose=False)
        for (t, last), p in zip(chunk, preds):
            w.writerow([t.strftime("%Y-%m-%dT%H:%M:%SZ"), m15["close"].iloc[last], p["close"].iloc[-1], p["high"].max(), p["low"].min()])
        f.flush()
        if i // batch % 20 == 0: print(f"{i + len(chunk)}/{len(jobs)} {time.time() - began:.0f}s", flush=True)
print("done", time.time() - began)
