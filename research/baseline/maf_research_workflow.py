"""Optional Microsoft Agent Framework graph for bounded research-only stages.

No market connector or framework tools. Run offline describe by default; live
provider calls require explicit opt-in and retain the spec 042 call budget.
"""
import argparse
import asyncio
import json
from pathlib import Path
import sys
import tempfile

import research_agents as a
import research_handoff as handoff

PROTOCOL="quant-lab-maf-workflow-v1"


def describe():
    return {"protocol":PROTOCOL,"research_only":True,"external_calls_default":False,
            "execution_authorized":False,"automatic_promotion":False,
            "graph":["aggregate-validation","bounded-cross-provider-debate","design-handoff"],
            "max_api_calls":a.MAX_CALLS,"framework":"Microsoft Agent Framework (optional)"}


def build_workflow(raw:bytes,output:Path,adapters:dict,models:dict):
    """Lazy framework import; fixed graph, no generated tools or commands."""
    from agent_framework import Executor,WorkflowBuilder,WorkflowContext,handler
    from typing import Never

    # The graph message is a small fixed marker, not a model-generated instruction.
    class Validate(Executor):
        @handler
        async def validate(self, message:str, ctx:WorkflowContext[str])->None:
            if message!="start":
                raise ValueError("Unexpected start marker")
            a.evidence(raw)
            await ctx.send_message("validated")

    class Debate(Executor):
        @handler
        async def run_debate(self,message:str,ctx:WorkflowContext[str])->None:
            if message!="validated":
                raise ValueError("Missing validation marker")
            result=await asyncio.to_thread(a.debate,raw,output,adapters,models)
            # Failed debates are retained but must never reach handoff.
            await ctx.send_message(result["status"])

    class Handoff(Executor):
        @handler
        async def create(self,message:str,ctx:WorkflowContext[Never,str])->None:
            if message!="completed_review_only":
                await ctx.yield_output("incomplete")
                return
            await asyncio.to_thread(handoff.handoff,raw,output,output.parent/(output.name+"-design.json"))
            await ctx.yield_output("completed_design_review_only")

    return (WorkflowBuilder(name="TradeMindResearchReview")
            .register_executor(lambda:Validate(id="aggregate-validation"),name="validate")
            .register_executor(lambda:Debate(id="bounded-debate"),name="debate")
            .register_executor(lambda:Handoff(id="design-handoff"),name="handoff")
            .add_edge("validate","debate").add_edge("debate","handoff")
            .set_start_executor("validate").build())


async def run_workflow(raw,output,adapters,models):
    if output.exists() or (output.parent/(output.name+"-design.json")).exists():
        raise FileExistsError("New debate and design output paths required")
    result=await build_workflow(raw,output,adapters,models).run("start")
    values=result.get_outputs()
    if values not in (["completed_design_review_only"],["incomplete"]):
        raise ValueError("Unexpected workflow result")
    return values[0]


def smoke_test():
    """Exercise the real optional graph with synthetic evidence and fake providers."""
    raw=a._json({"protocol":"regime-exploration-v1","research_only":True,"diagnostic_only":True,
        "execution_authorized":False,"protected_period_access":False,"family_size":48,
        "window":["2025-01-01","2026-09-01"],"split":"2025-11-01","payload_sha256":a.regime.PAYLOADS,
        "results":[{"instrument":s,"strategy":f,"minutes":h,"half":t,
                    "observations":100,"active_weeks":20,"status":"descriptive_only",
                    "mean_net_2x_points":1,"leave_best_week_out_mean_2x_points":0.5,"bootstrap_lower_2x_points":-10}
                   for s in a.regime.FLOORS for f in a.regime.FAMILIES for h in a.regime.HORIZONS for t in ("early","late")]}).encode()
    def fake(provider,message):
        data=json.loads(message)
        if "candidates" in data:
            return a._json({"reviews":[{"id":c["id"],"verdict":"investigate","reason":"Synthetic test review.",
                                      "required_test":"Use independent fixed evidence."} for c in data["candidates"]]})
        return a._json({"proposals":[{"instrument":"XAUUSD","feature_family":"volatility_regime" if provider=="openai" else "volume_relative",
                  "horizon_minutes":15,"hypothesis":"Synthetic hypothesis only.","falsification":"Reject the synthetic test case.",
                  "leakage_risk":"Completed historical bars only."}]})
    with tempfile.TemporaryDirectory() as tmp:
        out=Path(tmp)/"smoke"
        status=asyncio.run(run_workflow(raw,out,{p:lambda msg,p=p:fake(p,msg) for p in a.PROVIDERS},
                                       {p:"synthetic" for p in a.PROVIDERS}))
        if status!="completed_design_review_only":
            raise ValueError("Synthetic graph did not complete")
        design=json.loads((out.parent/"smoke-design.json").read_text())
        if len(design["tickets"])!=2:
            raise ValueError("Synthetic handoff incomplete")
    return {"status":"synthetic_graph_passed","external_api_calls":0,"execution_authorized":False}


def main():
    p=argparse.ArgumentParser(description=__doc__)
    mode=p.add_mutually_exclusive_group()
    mode.add_argument("--call-models",action="store_true")
    mode.add_argument("--smoke-test",action="store_true")
    p.add_argument("--evidence",type=Path)
    p.add_argument("--output",type=Path)
    args=p.parse_args()
    if args.smoke_test:
        try:
            print(json.dumps(smoke_test(),indent=2))
            return 0
        except Exception as exc:
            # Synthetic evidence and fake adapters only: safe to surface the actual SDK failure.
            import traceback
            traceback.print_exc()
            return 1
    if not args.call_models:
        print(json.dumps(describe(),indent=2))
        return 0
    if args.evidence is None or args.output is None:
        p.error("Explicit model calls require evidence and output")
    try:
        root=(a.regime.run.ROOT/"data").resolve()
        ep,out=args.evidence.resolve(),args.output.resolve()
        if any(x==root or not x.is_relative_to(root) for x in (ep,out)):
            raise ValueError("Use ignored data/ storage")
        with ep.open("rb") as h:
            raw=h.read(a.MAX_INPUT_BYTES*4+1)
        a.evidence(raw)
        config=a.provider_config()
        adapters={"openai":a.OpenAIAdapter(*config["openai"]),"claude":a.ClaudeAdapter(*config["claude"])}
        status=asyncio.run(run_workflow(raw,out,adapters,{p:config[p][1] for p in a.PROVIDERS}))
        print(json.dumps({"status":status,"execution_authorized":False},indent=2))
        return 0 if status=="completed_design_review_only" else 1
    except Exception as exc:
        print(f"REFUSED: {type(exc).__name__}; check local environment and journal",file=sys.stderr)
        return 1


if __name__=="__main__":
    sys.exit(main())
