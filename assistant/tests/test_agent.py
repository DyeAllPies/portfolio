"""Model-free tests of the tool-calling assistant: the MCP server (slice 1's, over a mocked gateway)
through the SDK's in-memory client, a scripted fake chat model, and fake embeddings."""

from contextlib import asynccontextmanager
from pathlib import Path

import httpx
import pytest
from langchain_core.embeddings import DeterministicFakeEmbedding
from langchain_core.language_models.fake_chat_models import GenericFakeChatModel
from langchain_core.messages import AIMessage, ToolMessage
from langchain_core.tools import StructuredTool
from langchain_core.vectorstores import InMemoryVectorStore
from langchain_mcp_adapters.tools import load_mcp_tools
from pydantic import Field

from labmcp.server import build_server
from mcp.shared.memory import create_connected_server_and_client_session

from labassist.agent import CITE_AGAIN_IDS, ToolAssistant, tool_rows
from labassist.rag import REFUSAL
from labassist.sources import reference_sections

ROOT = Path(__file__).resolve().parent.parent
PID = "pat-SYNTHMRN-SYN000123"
HGB = "Observation/MSG00001-1-1"


def gateway(request: httpx.Request) -> httpx.Response:
    path = request.url.path
    if path == f"/fhir/Patient/{PID}":
        return httpx.Response(200, content=(ROOT / "data" / "patient.json").read_bytes())
    if path == "/fhir/Observation" and request.url.params.get("patient") == PID:
        return httpx.Response(200, content=(ROOT / "data" / "observations.json").read_bytes())
    return httpx.Response(404, json={"resourceType": "OperationOutcome"})


class ScriptedModel(GenericFakeChatModel):
    """Plays the scripted turns in order and records the messages each turn saw."""
    seen: list = Field(default_factory=list)

    def bind_tools(self, tools, **kwargs):
        return self

    def _generate(self, messages, *args, **kwargs):
        self.seen.append(list(messages))
        return super()._generate(messages, *args, **kwargs)


def call(name, **args):
    return AIMessage("", tool_calls=[{"name": name, "args": args, "id": f"c-{name}"}])


@asynccontextmanager
async def agent(*turns, tools=None, **kw):
    client = httpx.AsyncClient(transport=httpx.MockTransport(gateway), base_url="http://gw")
    async with create_connected_server_and_client_session(build_server(client)._mcp_server) as session:
        tools = tools or await load_mcp_tools(session)
        store = InMemoryVectorStore.from_documents(
            reference_sections(ROOT / "docs" / "lab-reference.md"), DeterministicFakeEmbedding(size=64))
        llm = ScriptedModel(messages=iter(turns))
        yield ToolAssistant(tools, store, llm, PID, **kw), llm


async def test_tool_call_result_ids_become_sources_and_citations():
    async with agent(call("get_results", patient_id=PID),
                     AIMessage(f"Hemoglobin 10.9 g/dL [{HGB}].")) as (a, llm):
        ans = await a.aask("What was the hemoglobin?")
    assert ans.sources[:4] == [f"Observation/MSG00001-1-{n}" for n in (1, 2, 3)] + ["Observation/MSG00001-2-1"]
    assert len(ans.sources) == 4 + 3
    assert ans.cited == [HGB] and ans.invalid_labels == [] and not ans.retried


async def test_made_up_label_is_reported():
    async with agent(call("get_results", patient_id=PID),
                     AIMessage(f"Hemoglobin 10.9 g/dL [Observation/ZZZ] [{HGB}].")) as (a, _):
        ans = await a.aask("hgb?")
    assert ans.invalid_labels == ["Observation/ZZZ"] and ans.cited == [HGB]


async def test_an_id_the_tools_never_returned_is_not_a_source():
    async with agent(AIMessage(f"Hemoglobin 10.9 g/dL [{HGB}]."), AIMessage(f"It was 10.9 g/dL [{HGB}].")) as (a, _):
        ans = await a.aask("hgb?")  # no tool was called, so the result id is invented
    assert ans.invalid_labels == [HGB] and ans.cited == [] and ans.retried


async def test_bracket_s_labels_are_ignored():
    async with agent(call("get_results", patient_id=PID),
                     AIMessage(f"Low [S1] [note] [{HGB}].")) as (a, _):
        ans = await a.aask("hgb?")
    assert ans.invalid_labels == [] and ans.cited == [HGB]


async def test_uncited_answer_gets_one_repair_turn():
    async with agent(call("get_results", patient_id=PID), AIMessage("Hemoglobin 10.9 g/dL."),
                     AIMessage(f"Hemoglobin 10.9 g/dL [{HGB}].")) as (a, llm):
        ans = await a.aask("hgb?")
    assert ans.retried and ans.cited == [HGB]
    assert "cited no source" in llm.seen[-1][-1].content


async def test_refusal_is_not_repaired():
    async with agent(AIMessage(REFUSAL)) as (a, llm):
        ans = await a.aask("What is the patient's favourite colour?")
    assert ans.refused and not ans.retried and len(llm.seen) == 1


async def test_server_error_reaches_the_model_and_adds_no_source():
    async with agent(call("get_results", patient_id="pat-nope"), AIMessage(REFUSAL)) as (a, llm):
        ans = await a.aask("results?")
    told = [m.content for m in llm.seen[-1] if isinstance(m, ToolMessage)]
    assert len(told) == 1 and "No patient with id pat-nope" in told[0]
    assert ans.refused and not any(s.startswith("Observation/") for s in ans.sources)


async def test_a_raising_tool_is_given_back_to_the_model():
    async def boom(patient_id: str) -> str:
        raise RuntimeError("gateway down")

    broken = StructuredTool.from_function(coroutine=boom, name="get_results", description="results")
    async with agent(call("get_results", patient_id=PID), AIMessage(REFUSAL), tools=[broken]) as (a, llm):
        ans = await a.aask("results?")
    told = [m.content for m in llm.seen[-1] if isinstance(m, ToolMessage)]
    assert told == ["Tool error: gateway down"] and ans.refused


async def test_runaway_tool_calls_end_in_refusal():
    async with agent(*[call("explain_flag", code="L") for _ in range(5)], max_steps=2) as (a, llm):
        ans = await a.aask("what does L mean?")
    assert ans.refused and len(llm.seen) == 2


async def test_unknown_tool_is_named_back_to_the_model():
    async with agent(call("drop_tables"), AIMessage(REFUSAL)) as (a, llm):
        await a.aask("x")
    assert [m.content for m in llm.seen[-1] if isinstance(m, ToolMessage)] == ["Unknown tool drop_tables"]


def test_tool_rows_flattens_adapter_output():
    two = [{"type": "text", "text": '{"source": "Observation/a", "summary": "s"}'},
           {"type": "text", "text": '{"source": "Observation/b", "summary": "t"}'}]
    assert tool_rows(two) == [{"source": "Observation/a", "summary": "s"}, {"source": "Observation/b", "summary": "t"}]
    assert tool_rows('{"code": "L"}') == [{"code": "L"}]
    assert tool_rows([{"type": "text", "text": "No patient with id x."}]) == ["No patient with id x."]
    assert tool_rows('[{"a": 1}, {"a": 2}]') == [{"a": 1}, {"a": 2}]


class SyncOnlyStore(InMemoryVectorStore):
    """Like a PGVector opened for sync use: the async search raises."""

    async def asimilarity_search(self, *args, **kwargs):
        raise AssertionError("_async_engine not found")


async def test_a_store_with_no_async_search_still_serves_the_agent():
    store = SyncOnlyStore.from_documents(
        reference_sections(ROOT / "docs" / "lab-reference.md"), DeterministicFakeEmbedding(size=64))
    llm = ScriptedModel(messages=iter([AIMessage("Platelets are cells [lab-reference.md#platelets].")]))
    ans = await ToolAssistant([], store, llm, PID, k=5).aask("What are platelets?")
    assert ans.cited == ["lab-reference.md#platelets"]


class RepairToolCaller:
    """What the tool-bound model does: fetch results, answer uncited, then call a tool again when asked to cite."""

    async def ainvoke(self, messages):
        if not any(isinstance(m, ToolMessage) for m in messages):
            return call("get_results", patient_id=PID)
        if messages[-1].content == CITE_AGAIN_IDS:
            return call("explain_flag", code="L")
        return AIMessage("Hemoglobin was 10.9 g/dL.")


class UncitedThenPlain(ScriptedModel):
    def bind_tools(self, tools, **kwargs):
        return RepairToolCaller()


async def test_repair_turn_has_no_tools_so_it_cannot_end_empty():
    async with agent(AIMessage("unused")) as (a, _):
        a.llm = UncitedThenPlain(messages=iter([AIMessage(f"Hemoglobin was 10.9 g/dL [{HGB}].")]))
        ans = await a.aask("What was the hemoglobin?")
    assert ans.retried and ans.text and ans.cited == [HGB]
