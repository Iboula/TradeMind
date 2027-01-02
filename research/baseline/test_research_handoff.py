import asyncio
import contextlib
import io
import json
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

import research_agents as a
import research_handoff as h
import maf_research_workflow as m
from test_research_agents import fixture,candidate,review


class FixtureMixin:
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root=Path(tmp.name)
        self.debate=self.root/"debate"
        self.design=self.root/"design.json"
        self.raw=a._json(fixture()).encode()
        self.models={"openai":"synthetic-a","claude":"synthetic-b"}

    def adapters(self,verdict="investigate",fail=False,duplicate=False):
        def respond(p,msg):
            if fail and p=="claude":
                raise RuntimeError("credential leakage example")
            data=json.loads(msg)
            if "candidates" in data:
                return a._json({"reviews":[{**review(c["id"]),"verdict":verdict if p=="openai" else "investigate"} for c in data["candidates"]]})
            return a._json({"proposals":[candidate("volatility_regime" if p=="openai" or duplicate else "volume_relative")]})
        return {p:lambda msg,p=p:respond(p,msg) for p in a.PROVIDERS}

    def go(self,**kwargs):
        return a.debate(self.raw,self.debate,self.adapters(**kwargs),self.models)



class HandoffTests(FixtureMixin,unittest.TestCase):
    def test_completed_tickets_not_executable(self):
        self.go()
        doc=h.handoff(self.raw,self.debate,self.design)
        self.assertEqual(len(doc["tickets"]),2)
        self.assertTrue(all(t["status"]=="design_required" and not t["implementation_authorized"] for t in doc["tickets"]))
        self.assertFalse(doc["execution_authorized"])
        self.assertFalse(doc["registration_verified"])
        with self.assertRaises(FileExistsError):
            h.handoff(self.raw,self.debate,self.design)

    def test_dissent_on_duplicate_family_is_retained(self):
        self.go(verdict="reject",duplicate=True)
        doc=h.handoff(self.raw,self.debate,self.design)
        self.assertEqual(len(doc["tickets"]),1)
        self.assertEqual(doc["tickets"][0]["status"],"dissent_or_revision_required")
        self.assertEqual(len(doc["tickets"][0]["evidence"]),2)

    def test_incomplete_and_changed_result_rejected(self):
        self.go(fail=True)
        with self.assertRaises(ValueError):
            h.handoff(self.raw,self.debate,self.design)
        self.assertFalse(self.design.exists())

    def test_inconsistent_archive_and_evidence_refused(self):
        self.go()
        with self.assertRaises(ValueError):
            h.handoff(self.raw+b" ",self.debate,self.design)
        path=self.debate/"result.json"
        doc=json.loads(path.read_text())
        doc["candidates"][0]["hypothesis"]="Unrecorded changed hypothesis."
        path.write_text(a._json(doc))
        with self.assertRaisesRegex(ValueError,"stage mismatch"):
            h.handoff(self.raw,self.debate,self.design)


class FakeExecutor:
    def __init__(self,id):
        self.id=id


class FakeContext:
    def __class_getitem__(cls,item):
        return cls
    def __init__(self):
        self.message=None
        self.output=None
    async def send_message(self,message):
        self.message=message
    async def yield_output(self,message):
        self.output=message


class FakeBuilder:
    def __init__(self,name):
        self.factories={}
        self.edges={}
        self.start=None
    def register_executor(self,factory,name):
        self.factories[name]=factory
        return self
    def add_edge(self,a,b):
        self.edges[a]=b
        return self
    def set_start_executor(self,name):
        self.start=name
        return self
    def build(self):
        return self
    async def run(self,message):
        key=self.start
        while key:
            node=self.factories[key]()
            fn=next(getattr(node,n) for n in dir(node) if getattr(getattr(node,n),"_fake_handler",False))
            ctx=FakeContext()
            await fn(message,ctx)
            if ctx.output is not None:
                return SimpleNamespace(get_outputs=lambda:[ctx.output])
            message=ctx.message
            key=self.edges.get(key)
        raise ValueError("missing output")


def fake_handler(fn):
    fn._fake_handler=True
    return fn


class FrameworkTests(FixtureMixin,unittest.TestCase):
    # Only test graph wiring against documented framework surface, not the real SDK.
    def test_graph_edges_and_failure_path(self):
        fake=SimpleNamespace(Executor=FakeExecutor,WorkflowBuilder=FakeBuilder,WorkflowContext=FakeContext,handler=fake_handler)
        with patch.dict("sys.modules",{"agent_framework":fake}):
            status=asyncio.run(m.run_workflow(self.raw,self.debate,self.adapters(),self.models))
            self.assertEqual(status,"completed_design_review_only")
            self.assertTrue((self.root/"debate-design.json").exists())
            failure=self.root/"failure"
            status=asyncio.run(m.run_workflow(self.raw,failure,self.adapters(fail=True),self.models))
            self.assertEqual(status,"incomplete")
            self.assertFalse((self.root/"failure-design.json").exists())
            self.assertEqual(m.smoke_test()["status"],"synthetic_graph_passed")

    def test_default_offline_no_sdk_import_or_credentials(self):
        with patch("sys.argv",["maf_research_workflow.py"]),patch.object(a,"provider_config") as config,contextlib.redirect_stdout(io.StringIO()) as stream:
            self.assertEqual(m.main(),0)
        config.assert_not_called()
        self.assertFalse(json.loads(stream.getvalue())["external_calls_default"])


if __name__=="__main__":
    unittest.main()
