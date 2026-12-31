# Plan

1. Add a pure typed expected-session calendar plus strict weekly export parser compatible with the current MT5 export format.
2. Require all market/week identities and compare measured coverage to independent calendar rows, with a day-by-day no-outcome ledger.
3. Exercise format, provenance limitations, missing data, duplicate bars, clock mapping, contract changes and zero spreads with synthetic exports in existing Python CI.
4. Next: confirm real calendar/cost/clock evidence, implement and review immutable weekly collection and prospective signal extractor. Do not activate the draft.
