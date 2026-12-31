# 028 — Fixed-family research screen and Kronos provenance

The fixed 16-case batch from spec 026 previously used independent 5% comparisons. The validator's plus-one random benchmark has minimum p=1/(B+1): at B=200 it cannot pass 0.05/16. Use B=999, alpha=0.003125, and require the report to attest the actual threshold and run count. All cases must complete before emitting candidates. These are exploratory screens, not a calibrated null, adjusted historical discovery or simultaneous bootstrap confidence intervals.

Kronos's mutable model names and zero-delay forecast origin cannot provide confirmation evidence. Require a clean pinned source checkout, local model/tokenizer byte fingerprints, versioned provenance sidecar including measured offline batch compute duration. Refuse confirmation/robustness using Kronos until origin/availability/expiry and training cutoff are independently established. No protected-period access, inference in CI, broker connection or real trades.
