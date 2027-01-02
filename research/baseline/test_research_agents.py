import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

import research_agents as a
import regime_exploration as r


def fixture():
    return {"protocol":"regime-exploration-v1","research_only":True,"diagnostic_only":True,
        "execution_authorized":False,"protected_period_access":False,"family_size":48,
        "window":["2025-01-01","2026-09-01"],"split":"2025-11-01","payload_sha256":r.PAYLOADS,
        "private_path":"C:\\Dev\\secret","results":[{"instrument":s,"strategy":f,"minutes":h,"half":t,
         "observations":100,"active_weeks":20,"status":"descriptive_only","mean_net_2x_points":1.0,
         "leave_best_week_out_mean_2x_points":0.5,"bootstrap_lower_2x_points":-10,"raw_price":99999}
         for s in r.FLOORS for f in r.FAMILIES for h in r.HORIZONS for t in ("early","late")]}


def candidate(feature):
    return {"instrument":"XAUUSD","feature_family":feature,"horizon_minutes":15,
            "hypothesis":"Conditional price response changes by regime.",
            "falsification":"Reject if fixed cost adjusted mean is not positive.",
            "leakage_risk":"Only completed bars, no future data."}


def review(id):
    return {"id":id,"verdict":"investigate","reason":"Testable but historically selected.","required_test":"Require independently fixed future data."}


class AgentTests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.output=Path(tmp.name)/"debate"
        self.raw=a._json(fixture()).encode()
        self.calls=[]

    def adapters(self,fail=False):
        def respond(provider,message):
            doc=json.loads(message)
            self.calls.append((provider,doc))
            self.assertNotIn("private_path",message)
            self.assertNotIn("raw_price",message)
            self.assertNotIn("payload_sha256",message)
            if fail and provider=="claude":
                raise RuntimeError("private credential should not be logged")
            if "candidates" in doc:
                return a._json({"reviews":[review(c["id"]) for c in doc["candidates"]]})
            self.assertNotIn("candidates",doc)
            return a._json({"proposals":[candidate("volatility_regime" if provider=="openai" else "volume_relative")]})
        return {p:lambda message,p=p:respond(p,message) for p in a.PROVIDERS}

    def test_four_calls_and_cross_review_only(self):
        result=a.debate(self.raw,self.output,self.adapters(),{"openai":"test-a","claude":"test-b"})
        self.assertEqual(result["status"],"completed_review_only")
        self.assertEqual(result["calls_attempted"],4)
        self.assertEqual([p for p,_ in self.calls],["openai","claude","openai","claude"])
        self.assertEqual(self.calls[2][1]["candidates"][0]["author"],"claude")
        self.assertEqual(self.calls[3][1]["candidates"][0]["author"],"openai")
        self.assertTrue(all(c["disposition"]=="manual_design_review_only" for c in result["candidates"]))
        self.assertFalse(result["execution_authorized"])
        self.assertFalse(result["automatic_promotion"])
        with self.assertRaises(FileExistsError):
            a.debate(self.raw,self.output,self.adapters(),{"openai":"a","claude":"b"})

    def test_failed_provider_no_retry_no_secret_no_promotion(self):
        result=a.debate(self.raw,self.output,self.adapters(fail=True),{"openai":"test-a","claude":"test-b"})
        self.assertEqual(result["status"],"incomplete")
        self.assertEqual(result["calls_attempted"],2)
        self.assertEqual(result["candidates"],[])
        self.assertNotIn("credential",(self.output/"result.json").read_text())

    def test_evidence_redacts_and_rejects_wrong_family(self):
        projected=a.evidence(self.raw)
        self.assertEqual(len(projected["results"]),48)
        self.assertFalse(projected["independent_confirmation"])
        f=fixture()
        f["results"].pop()
        with self.assertRaises(ValueError): a.evidence(a._json(f).encode())
        f=fixture()
        f["results"][0]["active_weeks"]=0
        with self.assertRaises(ValueError): a.evidence(a._json(f).encode())
        f=fixture()
        f["protected_period_access"]=True
        with self.assertRaises(ValueError): a.evidence(a._json(f).encode())

    def test_reject_unknown_fields_duplicates_and_unapproved_feature(self):
        c=candidate("volatility_regime")
        for bad in ({**c,"command":"dotnet trade"}, {**c,"feature_family":"arbitrary"},
                    {**c,"horizon_minutes":True}):
            with self.assertRaises(ValueError):
                a.proposals(a._json({"proposals":[bad]}),"openai")
        with self.assertRaises(ValueError):
            a.proposals(a._json({"proposals":[c,c]}),"openai")
        with self.assertRaises(ValueError):
            a.reviews(a._json({"reviews":[review("wrong")]}),{"openai-1"})

    def test_default_does_not_create_provider(self):
        with patch("sys.argv",["research_agents.py"]), patch.object(a,"provider_config") as config, \
             contextlib.redirect_stdout(io.StringIO()) as stream:
            self.assertEqual(a.main(),0)
        config.assert_not_called()
        self.assertFalse(json.loads(stream.getvalue())["external_calls_default"])

    def test_sdk_adapters_fixed_endpoint_no_tools(self):
        calls={}
        def openai(**kw):
            calls["openai_init"]=kw
            def create(**kwargs):
                calls["openai_create"]=kwargs
                return SimpleNamespace(status="completed",output_text="{}")
            return SimpleNamespace(responses=SimpleNamespace(create=create))
        def claude(**kw):
            calls["claude_init"]=kw
            def create(**kwargs):
                calls["claude_create"]=kwargs
                return SimpleNamespace(stop_reason="end_turn",content=[SimpleNamespace(type="text",text="{}")])
            return SimpleNamespace(messages=SimpleNamespace(create=create))
        with patch.dict("sys.modules",{"openai":SimpleNamespace(OpenAI=openai),"anthropic":SimpleNamespace(Anthropic=claude)}):
            self.assertEqual(a.OpenAIAdapter("fake","test")("aggregate"),"{}")
            self.assertEqual(a.ClaudeAdapter("fake","test")("aggregate"),"{}")
        self.assertEqual(calls["openai_init"]["base_url"],"https://api.openai.com/v1")
        self.assertEqual(calls["claude_init"]["base_url"],"https://api.anthropic.com")
        for p in ("openai","claude"):
            self.assertEqual(calls[p+"_init"]["max_retries"],0)
            self.assertNotIn("tools",calls[p+"_create"])
        self.assertFalse(calls["openai_create"]["store"])


if __name__=="__main__":
    unittest.main()
