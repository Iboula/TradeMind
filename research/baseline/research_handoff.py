"""Validate a completed bounded debate and emit research design tickets only."""
from __future__ import annotations

import hashlib
import json
from pathlib import Path

import research_agents as a

PROTOCOL = "quant-lab-design-handoff-v1"
CANDIDATE_FIELDS = ("id", "author", "instrument", "feature_family", "horizon_minutes",
                    "hypothesis", "falsification", "leakage_risk")


def _read(path: Path):
    if path.is_symlink() or not path.is_file():
        raise ValueError("Expected regular debate archive member")
    with path.open("rb") as handle:
        raw=handle.read(a.MAX_INPUT_BYTES*4+1)
    if len(raw)>a.MAX_INPUT_BYTES*4:
        raise ValueError("Debate archive member too large")
    return a._load(raw),hashlib.sha256(raw).hexdigest()


def handoff(evidence_raw:bytes, debate_dir:Path, output:Path):
    """Recheck the local debate archive, never interpret model text as commands."""
    a.evidence(evidence_raw)
    result,result_sha=_read(debate_dir/"result.json")
    start,_=_read(debate_dir/"start.json")
    digest=hashlib.sha256(evidence_raw).hexdigest()
    for doc in (start,result):
        if (doc["protocol"]!=a.PROTOCOL or doc["research_only"] is not True
                or doc["execution_authorized"] is not False or doc["automatic_promotion"] is not False
                or doc["protected_period_access"] is not False or doc["evidence_sha256"]!=digest
                or set(doc["models"])!=set(a.PROVIDERS)):
            raise ValueError("Unrecognized debate identity")
    if (start["status"]!="incomplete" or start["calls_attempted"]!=0 or start["candidates"]!=[]
            or start["reviews"]!=[] or start["models"]!=result["models"]
            or result["status"]!="completed_review_only"):
        raise ValueError("Completed review-only debate required")
    candidates=result["candidates"]
    critiques=result["reviews"]
    if not isinstance(candidates,list) or not isinstance(critiques,list) or len(candidates)>4:
        raise ValueError("Invalid bounded review family")
    expected_records=[]
    by_provider={}
    for provider in a.PROVIDERS:
        own=[c for c in candidates if c["author"]==provider]
        reconstructed=a.proposals(a._json({"proposals":[{k:c[k] for k in CANDIDATE_FIELDS[2:]} for c in own]}),provider)
        if reconstructed!=[{k:c[k] for k in CANDIDATE_FIELDS} for c in own]:
            raise ValueError("Candidate identities or schema mismatch")
        for c in own:
            if set(c)!=set(CANDIDATE_FIELDS)|{"disposition"}:
                raise ValueError("Unexpected candidate fields")
        by_provider[provider]=reconstructed
        expected_records.append((provider,"propose",reconstructed))
    if len(candidates)!=sum(len(v) for v in by_provider.values()):
        raise ValueError("Unexpected candidate author")
    by_id={}
    for reviewer,other in (("openai","claude"),("claude","openai")):
        own=[c for c in critiques if c["reviewer"]==reviewer]
        for c in own:
            a._schema(c,("reviewer","id","verdict","reason","required_test"))
        validated=a.reviews(a._json({"reviews":[{k:v for k,v in c.items() if k!="reviewer"} for c in own]}),
                            {c["id"] for c in by_provider[other]})
        for c in validated:
            by_id[c["id"]]=c
        if by_provider[other]:
            expected_records.append((reviewer,"review",validated))
    if len(critiques)!=len(by_id) or result["calls_attempted"]!=len(expected_records):
        raise ValueError("Review or API call accounting mismatch")
    names={"start.json","result.json"}
    for index,(provider,stage,validated) in enumerate(expected_records,1):
        name=f"{index:02d}-{provider}-{stage}"
        names.update((name+".json",name+".validated.json"))
        attempt,_=_read(debate_dir/(name+".json"))
        actual,_=_read(debate_dir/(name+".validated.json"))
        if (attempt["provider"]!=provider or attempt["stage"]!=stage or attempt["status"]!="attempted"
                or not isinstance(attempt["input_sha256"],str) or len(attempt["input_sha256"])!=64
                or actual!={"provider":provider,"stage":stage,"validated":validated}):
            raise ValueError("Debate archive stage mismatch")
    if {p.name for p in debate_dir.iterdir()}!=names:
        raise ValueError("Missing or unexpected debate archive member")

    # Group by coarse research identity, retaining all proponents/dissent. Never
    # assume a shared family/horizon means identical algorithms.
    grouped={}
    for c in candidates:
        review=by_id[c["id"]]
        expected="manual_design_review_only" if review["verdict"]=="investigate" else review["verdict"]
        if c["disposition"]!=expected:
            raise ValueError("Candidate disposition mismatch")
        key=(c["instrument"],c["feature_family"],c["horizon_minutes"])
        grouped.setdefault(key,[]).append({"candidate":c["id"],"author":c["author"],
            "hypothesis":c["hypothesis"],"falsification":c["falsification"],"leakage_risk":c["leakage_risk"],
            "review":review})
    tickets=[]
    for i,(key,items) in enumerate(sorted(grouped.items()),1):
        verdicts={x["review"]["verdict"] for x in items}
        status="design_required" if verdicts=={"investigate"} else "dissent_or_revision_required"
        if verdicts=={"reject"}:
            status="rejected"
        tickets.append({"ticket":f"R{i:02d}","instrument":key[0],"feature_family":key[1],
                        "horizon_minutes":key[2],"status":status,"evidence":items,
                        "required_design_fields":["exact causal feature formula","signal and entry/exit rules",
                            "data timing and missing-data policy","fixed parameter budget and family size",
                            "cost model and risk feasibility","benchmark and falsification criterion",
                            "independent future-only validation protocol"],
                        "implementation_authorized":False,"execution_authorized":False,
                        "protected_period_access":False})
    report={"protocol":PROTOCOL,"research_only":True,"execution_authorized":False,
            "automatic_promotion":False,"registration_verified":False,
            "debate_result_sha256":result_sha,"evidence_sha256":digest,"tickets":tickets}
    a._once(output,report)
    return report
