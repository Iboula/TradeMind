# Checkpoint custody (protocol only)

The research operator exports a new file:

```sh
dotnet run --project src/TradeMind.Backtesting.Cli -- experiment-checkpoint --journal ./campaign.jsonl --out ./checkpoint.json
```

Transfer the exact bytes to an independent custodian before campaign start. The custodian independently reviews the frozen list, pins the canonical journal ID and records the checkpoint digest using trusted time and storage. On the custodian's separate machine only, generate and keep a P-256 private key securely, and sign the exact bytes. Example OpenSSL commands (do not run key generation on the research host):

```sh
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out custodian-private.pem
openssl pkey -in custodian-private.pem -pubout -out custodian-public.pem
openssl dgst -sha256 -sign custodian-private.pem -out checkpoint.sig checkpoint.json
openssl pkey -pubin -in custodian-public.pem -outform DER | openssl dgst -sha256
openssl dgst -sha256 checkpoint.json
```

The private key never leaves custody; distribute only the public key, signature and pins from independent trusted storage. On research host:

```sh
dotnet run --project src/TradeMind.Backtesting.Cli -- experiment-verify-anchor --journal ./campaign.jsonl --checkpoint ./checkpoint.json --signature ./checkpoint.sig --public-key ./custodian-public.pem --trusted-key-sha256 <SPKI-digest> --trusted-journal-id <canonical-id> --trusted-checkpoint-sha256 <latest-file-digest>
```

A valid verification is not evaluation authorization. A future runner must obtain the current pins from a separately controlled service, reserve under the verified exact checkpoint, persist/publish the new checkpoint to that service before accessing data, and anchor the completion before releasing results. A crash or refusal never refunds alpha. Never re-sign a divergent/older branch; a failed anchor update must stop the experiment. Do not store private keys, broker exports or credentials in Git. No protected evaluator exists yet.
