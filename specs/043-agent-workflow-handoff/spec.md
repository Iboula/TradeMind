# 043 — Microsoft Agent Framework research workflow and design handoff

## Story
As the Quant Lab owner, I want the chosen Microsoft Agent Framework orchestration to coordinate fixed research stages and retain cross-model criticisms as design tickets. Model-generated text must never become executable code or automatic trading permission.

## Acceptance criteria
- Optional Microsoft Agent Framework graph using documented Executor, WorkflowBuilder, WorkflowContext and handler interfaces. Three typed, acyclic stages: aggregate validation, bounded spec 042 provider debate, and design handoff. Only fixed markers cross graph edges. Reuse the existing two provider SDK adapters and four-call budget, no framework tools/harness/MCP or other network connectors. An incomplete debate cannot produce design tickets.
- Handoff validates completed review-only debate, exact evidence digest, provider roles and candidate/review identities, reconstructed original schema, call count and local stage archive consistency. Require exact local archive names and match validated stage outputs to final report. Reject unexpected authors, missing reviews, modified final candidates, changed evidence, incomplete runs and existing output path. Local archive consistency is not independent attestation; request prompt hashes are not replayed here.
- Group coarse instrument/feature/horizon identity while preserving each hypothesis, falsification, leakage concern and cross-review. Investigate from both candidates only if all relevant reviews agree; disagreement/revision remains blocked; unanimous rejection remains rejected. A ticket has required exact design formula, evaluation timing, cost/benchmark, sample budget and future validation fields. It is not an executable protocol, approval or permission to implement/trade. No model text runs as a command.
- Describe-only default, --smoke-test runs the real optional Framework graph over synthetic evidence and synthetic provider responses in a temporary directory; zero API charges. Explicit --call-models required for billable use with local API keys and model IDs (same spec 042 restrictions). Outputs under ignored data storage only. No market data, orders or protected evaluation.
- Offline tests cover graph wiring via a mock of the documented interface and handoff failure cases. Actual Agent Framework SDK is not available in this development executor. A separate CI job installs the pinned Microsoft Framework core 1.29.0 (Python 3.12) and runs the synthetic-provider smoke; CI must pass before merge. Transitive dependencies and actual provider SDKs still require local runtime pinning. No claims of deployment/actual network calls/profitability.

## Local setup after merge
```
python -m pip install agent-framework-core==1.29.0 openai anthropic
python research/baseline/maf_research_workflow.py --smoke-test
```
This is a real Framework runtime smoke test with fake model providers and no keys or billable requests. Record installed versions and pin before deployment. If successful, use the spec 042 local aggregate report and selected model IDs only when operator explicitly authorizes billable API calls:
```
python research/baseline/maf_research_workflow.py --call-models --evidence data/quant-lab/regime-study-001.json --output data/quant-lab/debate-002
```
The design ticket file is created next to the debate output, only if the complete graph succeeds. Human-reviewed exact experiment implementation and independent prospective registration remain mandatory; no automatic strategy execution.

Reference: Microsoft Learn, Prompt Flow migration examples and WorkflowBuilder/Executor documentation:
https://learn.microsoft.com/en-us/azure/machine-learning/prompt-flow/how-to-migrate-prompt-flow-to-agent-framework?view=azureml-api-2
https://learn.microsoft.com/en-us/agent-framework/concepts/workflows/executors
