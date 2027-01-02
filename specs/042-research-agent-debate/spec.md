# 042 — Bounded OpenAI / Claude research debate

## Story
As the TradeMind Quant Lab owner, I want independent model proposals and cross-review based on verified historical aggregates. No model output may change executable code, grant permissions, access MT5 or promote a strategy.

## Acceptance criteria
- Offline describe-only default. Explicit --call-models opt-in for billable API requests and transfer of numerical aggregates and model-generated candidate text. Both provider model IDs and API keys supplied by the operator through environment variables; no default model, credentials in repo, automatic retries or fallback provider. Official Python SDK adapters (OpenAI Responses and Anthropic Messages), fixed API endpoints, 60-second timeout per request, 2,200 output tokens per request and at most four requests. Token bound is not a hard dollar budget; account limits must be configured independently.
- A complete exact spec 041 exploratory report is required, including all 48 case identities and fixed payload digests. Validate numeric/status fields and project only market, known family, half, horizon, sample counts and three aggregate metrics. No broker paths, raw bars, account data, attachments, file hashes or credentials transmitted. Actual report origin is not independently authenticated by this projection.
- Each model independently proposes zero to two falsifiable hypotheses before seeing the other's output. Validate exact JSON field sets, enumerated feature categories, known instruments/horizons, bounded text and no duplicate candidate within a provider. Cross-review only the opposing proposals; every opposing ID reviewed exactly once, with reject/revise/investigate. Investigate means manual design review only, not execution. No arbitrary commands, generated executable statements, tools, automatic promotion, real or demo orders. Free text is data, not instructions.
- New local archive directory, append attempted-call record before each request, validated model response record, final result. Refuse invalid/partial/oversized provider response. Stop on any error, record error class only (never provider exception text), no retry or partial approval. A provider error may still incur charges. No independent attestation or scheduler. Test offline with injected mocks, including SDK request shapes; no actual API calls.
- Direct provider adapters are chosen here for deterministic bounded review and a small dependency surface. Microsoft Agent Framework remains the intended future orchestration integration, not implemented or claimed by this change.

## Local setup (after merge; operator approval required)

Optional SDKs: `python -m pip install openai anthropic`. Record actual versions and pin them in the local worker before operational deployment. Use the existing authenticated local environment variables OPENAI_API_KEY and ANTHROPIC_API_KEY; never print or share them. Set TRADEMIND_OPENAI_MODEL and TRADEMIND_CLAUDE_MODEL to explicitly selected available model IDs. The OpenAI API and Claude API may charge the operator separately.

Default no-network command:
```
python research/baseline/research_agents.py
```
Generate the spec 041 aggregate report in ignored data storage:
```
python research/baseline/regime_exploration.py --plan data/vtmarkets/research-001/plan.exploratory-v3.json --output data/quant-lab/regime-study-001.json
```
Only when ready to incur charges and send sanitized aggregate evidence:
```
python research/baseline/research_agents.py --call-models --evidence data/quant-lab/regime-study-001.json --output data/quant-lab/debate-001
```
No automatic strategy implementation. Independent data/protocol registration and end-only prospective runner remain separate blockers.

References: official OpenAI developer quickstart (https://developers.openai.com/api/docs/quickstart), Claude Messages API Python (https://platform.claude.com/docs/en/api/python/messages/create).
