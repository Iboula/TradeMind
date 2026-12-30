# Sprint 1D.2a — Research evidence binding

## Goal
Make CLI experiment registration require a content-addressed evidence bundle produced by a research-only robustness run. Do not unlock holdout or forward, even if evidence passes.

## Acceptance
- Optional `robustness --evidence-dir <new directory>` copies exact bytes actually read (MT5 manifest and payload, contract, reference dataset, external CSV/ZIP sources), effective execution window and parameters, Git-backed CLI project assembly artifacts and robustness report; candidate JSON written last.
- Each artifact is stored by SHA-256; no existing directory is overwritten. Manifest validation and the reserved boundary still precede primary and reference payload reads. No capture-only re-read of input paths.
- `experiment-register` now requires `--evidence`; compare normalized candidate identity, recompute every artifact hash, verify research range and contract identity, execution settings, report interval, build descriptor, and external timestamp boundaries before journal registration.
- Require exactly five passing stress cases and at least the candidate's minimum trades in each case, all with positive net profit and average R. This extra engineering screen is not a calibrated proof of edge.
- Fail closed on damaged or missing artifacts, candidate mismatch, mixed/reserved data, failed or underpowered report.
- Synthetic regression tests only. No evaluation of protected data and no order execution.

## Limits
The bundle is a local integrity and reproducibility aid, not an authenticated execution attestation. A user able to rewrite all bytes and candidate digests can forge a fully consistent dossier. The build descriptor captures Git revision metadata and on-disk TradeMind CLI/project assemblies, not all transitive runtime dependencies or a cryptographically verified source-to-binary chain; assumes a trusted checkout, build and filesystem. External timestamps do not prove causal model provenance. A mislabeled artifact can still contain unexpected bytes. Verification of data coverage and report arithmetic is limited; no independent rerun yet. The journal is not externally anchored and direct local API calls are not an authorization boundary. D.2b must establish canonical storage, an external anchor/trusted provenance and a registered-only runner; D.3 continuous-capital replay remains outstanding. No historical holdout is declared clean.
