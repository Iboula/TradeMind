# Plan
1. Export checkpoint identity, file digest and counts from verified journal replay.
2. Verify detached signatures with independent key, journal and latest-checkpoint pins.
3. Enforce checkpoint equality under the existing exclusive write handle for reservation/completion.
4. Add read-only verification/export CLI and synthetic tests.
5. CI restore/build/test; document operational custody. Keep evaluation locked until trusted runner and statistical protocol are ready.
