# Vision

TradeMind is an AI-assisted trading research and decision-support platform for disciplined traders.

The product helps traders capture knowledge, analyze markets, validate strategies, understand risk, review decisions, and improve execution habits. It should not replace trader responsibility. It should make evidence, context, and tradeoffs easier to see.

## Product principles

- Preserve the trader's reasoning trail.
- Favor explainable analysis over opaque recommendations.
- Separate research, planning, execution review, and coaching.
- Treat risk management as a first-class product area.
- Keep AI providers abstract so the platform can evolve with model quality, cost, and compliance needs.

## TradeMind AI Lab (December 2026)

The platform now serves one goal: find out, with statistics and real costs, whether a systematic strategy on XAUUSD or BTCUSD has an edge, and only then let it trade, first on paper, then on a demo account. A deterministic risk engine decides every trade; AI agents analyse, explain and propose, and never send orders. A 300 EUR account (originally 100 USD) is the design reference, so the system must refuse what such a capital cannot afford rather than take more risk. See the [roadmap](ROADMAP.md) and the [order safety chain](../safety/README.md).

## Current foundation

The platform already provides KnowledgeHub, AI orchestration, a deterministic risk engine, trading plans, paper trading, a provider-neutral broker layer with a demo-only MT5 bridge, the live safety gate and kill switch, identity and observability. Market data, backtesting, the Python quant engine, concrete agents and the Blazor UI are the next steps.

## Long-term direction

TradeMind should become a modular trading intelligence workspace:

- KnowledgeHub for trusted source material.
- Memory Engine for durable AI context.
- Trading Journal for decisions and outcomes.
- AI Coach for reflective feedback.
- Market Analysis for structured context.
- Strategy Builder and Backtesting for validation.
- Risk Engine and Portfolio views for capital discipline.
- SaaS and Enterprise capabilities for teams, permissions, billing, audit, and compliance (kept available, but TradeMind AI Lab runs in single-user mode first).
