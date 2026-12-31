"""Model-free tests of the two chat backends. The Claude API is faked at the transport,
under the real SDK clients, so what is asserted is what would have been sent."""

import contextlib
import json
import os
from types import SimpleNamespace

import anthropic
import httpx
import httpx2
import pytest
from anthropic.lib.credentials import AccessToken
from langchain_core.embeddings import DeterministicFakeEmbedding
from langchain_mcp_adapters.tools import load_mcp_tools
from langchain_ollama import ChatOllama
from mcp.shared.memory import create_connected_server_and_client_session

import labassist.__main__ as cli
from labassist import backend
from labassist.rag import REFUSAL, LabAssistant, ModelStop
from labassist.sources import load_observations, reference_sections
from labmcp.server import build_server
from test_agent import HGB, ROOT, agent, gateway

OPUS = "claude-opus-5-6"
CALL_COST = 0.0004606   # reply()'s usage on opus: 10 uncached, 4 written, 3 read, 20 out

RealClient, RealAsyncClient = anthropic.Anthropic, anthropic.AsyncAnthropic


@pytest.fixture(autouse=True)
def no_real_credentials(monkeypatch, tmp_path_factory):
    """No key, base URL or login profile of this machine reaches a test."""
    for name in [n for n in os.environ if n.startswith("ANTHROPIC")]:
        monkeypatch.delenv(name)
    cfg = tmp_path_factory.mktemp("anthropic-config")
    monkeypatch.setenv("ANTHROPIC_CONFIG_DIR", str(cfg))
    return cfg


def text(t):
    return {"type": "text", "text": t}


def reply(*content, stop_reason="end_turn"):
    return 200, {"id": "msg_1", "type": "message", "role": "assistant", "model": OPUS, "content": list(content),
                 "stop_reason": stop_reason, "stop_sequence": None,
                 "usage": {"input_tokens": 10, "output_tokens": 20,
                           "cache_read_input_tokens": 3, "cache_creation_input_tokens": 4}}


BUSY = 429, {"type": "error", "error": {"type": "rate_limit_error", "message": "busy"}}


@pytest.fixture
def api(monkeypatch):
    """Queue replies in api.replies; api.sent holds the request bodies, api.kwargs what the clients got."""
    fake = SimpleNamespace(replies=[], sent=[], kwargs=[], clients=[], extra={})

    def handler(request):
        fake.sent.append(json.loads(request.content))
        status, body = fake.replies.pop(0)
        return httpx2.Response(status, json=body, headers={"retry-after-ms": "1"})

    def factory(real, http):
        def make(**kwargs):
            fake.kwargs.append(kwargs)
            fake.clients.append(real(**kwargs, **fake.extra, http_client=http(transport=httpx2.MockTransport(handler))))
            return fake.clients[-1]
        return make

    monkeypatch.setattr(backend.anthropic, "Anthropic", factory(RealClient, httpx2.Client))
    monkeypatch.setattr(backend.anthropic, "AsyncAnthropic", factory(RealAsyncClient, httpx2.AsyncClient))
    monkeypatch.setenv("ANTHROPIC_API_KEY", "test-key")
    return fake


def rag(chat):
    results = load_observations(ROOT / "data" / "observations.json")
    notes = reference_sections(ROOT / "docs" / "lab-reference.md")
    return LabAssistant(results, notes, DeterministicFakeEmbedding(size=64), chat.llm, k=1)


def test_default_backend_is_local_ollama(monkeypatch):
    asked = []

    def stop_at_the_model(*args):
        asked.append(args)
        raise SystemExit(0)

    monkeypatch.setattr(cli, "make_chat", stop_at_the_model)
    with pytest.raises(SystemExit):
        cli.main(["ask", "x"])
    assert asked[0][:2] == ("ollama", "llama3.2:3b")
    chat = backend.make_chat(*asked[0])
    assert isinstance(chat.llm, ChatOllama)
    assert (chat.llm.model, chat.llm.temperature, chat.llm.seed) == ("llama3.2:3b", 0, 7)
    assert chat.repair_binding is None


def test_claude_request_sets_tokens_and_effort_and_no_sampling(api):
    api.replies = [reply(text("Hemoglobin was 10.9 g/dL [S1]."))]
    assert backend.DEFAULT_MODELS["claude"] == OPUS
    rag(backend.make_chat("claude", OPUS)).ask("hemoglobin?")
    sent = api.sent[0]
    assert sent["model"] == OPUS and sent["max_tokens"] == 16000
    assert sent["output_config"]["effort"] == "medium"
    assert not {"temperature", "top_p", "top_k", "seed", "tool_choice", "thinking"} & set(sent)


def test_timeout_and_retries_reach_the_sdk(api):
    api.replies = [BUSY, reply(text("Hemoglobin was 10.9 g/dL [S1]."))]
    chat = backend.make_chat("claude", OPUS, timeout=7, max_retries=1)
    assert [(c.timeout, c.max_retries) for c in api.clients] == [(7, 1), (7, 1)]
    assert rag(chat).ask("hemoglobin?").cited
    assert len(api.sent) == 2


@pytest.mark.parametrize("raises", [True, False], ids=["empty-config-dir-raises", "nothing-found"])
def test_missing_credentials_stop_with_both_routes(api, monkeypatch, raises):
    monkeypatch.delenv("ANTHROPIC_API_KEY")
    if not raises:
        monkeypatch.setattr(anthropic._client, "default_credentials", lambda **kw: None)
    with pytest.raises(SystemExit) as stop:
        backend.make_chat("claude", OPUS)
    assert "ANTHROPIC_API_KEY" in str(stop.value) and "ant auth login" in str(stop.value)
    assert api.sent == []


def test_a_login_profile_is_accepted(api, monkeypatch, no_real_credentials):
    monkeypatch.delenv("ANTHROPIC_API_KEY")
    cfg = no_real_credentials
    (cfg / "configs").mkdir()
    (cfg / "credentials").mkdir()
    (cfg / "active_config").write_text("default", encoding="utf-8")
    (cfg / "configs" / "default.json").write_text(json.dumps(
        {"version": "1.0", "authentication": {"type": "user_oauth", "client_id": "x"}}), encoding="utf-8")
    (cfg / "credentials" / "default.json").write_text(json.dumps(
        {"version": "1.0", "type": "oauth_token", "access_token": "fake", "expires_at": 4102444800}), encoding="utf-8")
    assert backend.make_chat("claude", OPUS).llm.model == OPUS


def test_cost_counts_cache_tokens_once(api):
    api.replies = [reply(text("one")), reply(text("two"))]
    chat = backend.make_chat("claude", OPUS)
    chat.llm.invoke("a")
    chat.llm.invoke("b")
    assert [backend.token_counts(c) for c in chat.log.calls] == [(17, 3, 4, 20)] * 2
    assert sum(backend.call_cost(OPUS, c) for c in chat.log.calls) == pytest.approx(2 * CALL_COST)
    assert f"cost ${2 * CALL_COST:.4f}" in backend.usage_line("claude", OPUS, chat.log.calls)
    assert backend.call_cost("claude-unknown", chat.log.calls[0]) is None
    long = {"input_tokens": 100_001, "output_tokens": 1}
    assert backend.call_cost("claude-haiku-5-5", long) is None
    assert backend.call_cost("claude-haiku-5-5", {**long, "input_tokens": 100_000}) is not None
    assert "not priced" in backend.usage_line("claude", "claude-haiku-5-5", [long])


@pytest.mark.parametrize("stopped", [reply(stop_reason="refusal"), reply(text("Hemoglobin was"), stop_reason="max_tokens")],
                         ids=["refusal", "max_tokens"])
def test_refusal_and_max_tokens_are_errors_without_repair(api, stopped):
    api.replies = [stopped, reply(text("should not be asked for [S1]."))]
    with pytest.raises(ModelStop) as stop:
        rag(backend.make_chat("claude", OPUS)).ask("hemoglobin?")
    assert stop.value.reason == stopped[1]["stop_reason"]
    assert len(api.sent) == 1


def tool_use():
    return {"type": "tool_use", "id": "toolu_1", "name": "get_results", "input": {"patient_id": "pat-SYNTHMRN-SYN000123"}}


async def test_agent_stops_on_max_tokens_before_running_tools(api):
    api.replies = [reply(tool_use(), stop_reason="max_tokens"), reply(text(f"Hemoglobin 10.9 g/dL [{HGB}]."))]
    chat = backend.make_chat("claude", OPUS)
    async with agent() as (a, _):
        a.llm = chat.llm
        with pytest.raises(ModelStop):
            await a.aask("hgb?")
    assert len(api.sent) == 1


async def test_repair_turns_return_thinking_blocks_and_forbid_tools(api):
    thinking = {"type": "thinking", "thinking": "looking", "signature": "sig-1"}
    api.replies = [reply(thinking, text("Hemoglobin was 10.9 g/dL.")), reply(text("Hemoglobin was 10.9 g/dL [S1]."))]
    chat = backend.make_chat("claude", OPUS)
    answer = rag(chat).ask("hemoglobin?")
    assert answer.retried and answer.cited
    assert api.sent[1]["messages"][1] == {"role": "assistant", "content": [thinking, text("Hemoglobin was 10.9 g/dL.")]}

    api.sent.clear()
    api.replies = [reply(tool_use(), stop_reason="tool_use"), reply(thinking, text("Hemoglobin 10.9 g/dL.")),
                   reply(text(f"Hemoglobin 10.9 g/dL [{HGB}]."))]
    async with agent(repair_binding=chat.repair_binding) as (a, _):
        a.llm = chat.llm
        answer = await a.aask("hgb?")
    assert answer.retried and answer.cited == [HGB]
    repair = api.sent[2]
    assert repair["tools"] and repair["tool_choice"] == {"type": "none"}
    assert thinking in repair["messages"][-2]["content"]


def test_eval_run_records_errors_usage_and_no_key(api, monkeypatch, tmp_path, capsys):
    monkeypatch.setattr(cli, "OllamaEmbeddings", lambda model: DeterministicFakeEmbedding(size=64))
    cited = reply(text("Fact [S1]."))
    api.replies = [reply(stop_reason="refusal")] + [cited] * 11
    out = tmp_path / "out.md"
    assert cli.main(["eval", "--backend", "claude", "--out", str(out)]) == 1
    written = out.read_text(encoding="utf-8")
    printed = capsys.readouterr()
    assert "| - | - | - | - | ERROR (refusal) | |" in written
    assert f"Model `{OPUS}` via the Claude API (effort medium, max_tokens 16000)" in written
    assert "| errors | 1 |" in written
    assert "/12 |" in next(line for line in written.splitlines() if line.startswith("| passed |"))
    assert len(api.sent) == 12
    usage = "Usage: 204 input tokens (cache read 36, cache write 48), 240 output tokens, 12 model calls; cost $0.0055"
    assert usage in written and usage in printed.out
    run = json.loads((tmp_path / "out.run.json").read_text(encoding="utf-8"))
    assert run["model"] == OPUS and len(run["questions"]) == 11
    for leaked in ("test-key", "temperature"):
        assert leaked not in written + printed.out + printed.err


def api_error(status):
    return status, {"type": "error", "error": {"type": "some_error", "message": "BODY-NOT-TO-BE-SHOWN"}}


@contextlib.asynccontextmanager
async def in_memory_tools(args):
    client = httpx.AsyncClient(transport=httpx.MockTransport(gateway), base_url="http://gw")
    async with create_connected_server_and_client_session(build_server(client)._mcp_server) as session:
        yield await load_mcp_tools(session)


@pytest.fixture(params=[[], ["--agent"]], ids=["rag", "agent"])
def mode(request, monkeypatch):
    """The flags of each mode, with fake embeddings and the MCP server in memory."""
    monkeypatch.setattr(cli, "OllamaEmbeddings", lambda model: DeterministicFakeEmbedding(size=64))
    monkeypatch.setattr(cli, "mcp_tools", in_memory_tools)
    return request.param


def assert_nothing_leaked(*texts):
    for leaked in ("BODY-NOT-TO-BE-SHOWN", "test-key", "Traceback"):
        assert leaked not in "".join(texts)


def test_eval_keeps_the_answers_when_the_api_fails(api, mode, tmp_path, capsys):
    api.replies = [reply(text(REFUSAL))] * 8 + [api_error(529)] * 9
    out = tmp_path / "out.md"
    assert cli.main(["eval", "--backend", "claude", "--out", str(out), *mode]) == 1
    written = out.read_text(encoding="utf-8")
    printed = capsys.readouterr()
    assert len(api.sent) == 11              # the ninth question's three attempts, and no more
    rows = [line for line in written.splitlines() if line.startswith("| q")]
    assert len(rows) == 12
    assert "ERROR (" in rows[8] and "Error 529)" in rows[8]
    assert all("ERROR (not asked)" in row for row in rows[9:])
    assert not any("ERROR" in row for row in rows[:8])
    assert "| errors | 4 |" in written
    assert "/12 |" in next(line for line in written.splitlines() if line.startswith("| passed |"))
    assert "8 model calls" in written
    assert "q09: ERROR (" in printed.err and "3 questions not asked" in printed.err
    run = json.loads((tmp_path / "out.run.json").read_text(encoding="utf-8"))
    assert [q["id"] for q in run["questions"]] == [f"q{n:02}" for n in range(1, 9)]
    assert_nothing_leaked(written, printed.out, printed.err)


def test_eval_without_an_answer_leaves_the_results_file(api, mode, tmp_path, capsys):
    api.replies = [api_error(401)]
    out = tmp_path / "out.md"
    out.write_text("an earlier run", encoding="utf-8")
    assert cli.main(["eval", "--backend", "claude", "--out", str(out), *mode]) == 1
    printed = capsys.readouterr()
    assert out.read_text(encoding="utf-8") == "an earlier run"
    assert not (tmp_path / "out.run.json").exists()
    assert "the Claude API call for q01 failed: " in printed.err and "Error 401" in printed.err
    assert "Usage: 0 input tokens" in printed.err
    assert_nothing_leaked(printed.out, printed.err)


def test_ask_reports_an_api_error_in_one_line(api, mode, capsys):
    api.replies = [api_error(401)]
    assert cli.main(["ask", "hgb?", "--backend", "claude", *mode]) == 1
    printed = capsys.readouterr()
    reason, usage = printed.err.strip().splitlines()[-2:]
    assert reason.startswith("No answer: the Claude API call failed: ") and reason.endswith("Error 401")
    assert usage.startswith("Usage: ")
    assert_nothing_leaked(printed.out, printed.err)


def test_the_timeout_and_retry_flags_reach_the_model(monkeypatch):
    asked = []

    def stop_at_the_model(*args):
        asked.append(args)
        raise SystemExit(0)

    monkeypatch.setattr(cli, "make_chat", stop_at_the_model)
    with pytest.raises(SystemExit):
        cli.main(["ask", "x", "--backend", "claude", "--model", "claude-haiku-5-5", "--timeout", "7", "--max-retries", "5"])
    assert asked == [("claude", "claude-haiku-5-5", 7.0, 5)]


@pytest.mark.parametrize("flags, name", [([], "results-claude.md"), (["--agent"], "results-claude-agent.md")],
                         ids=["rag", "agent"])
def test_a_claude_run_has_its_own_results_file(monkeypatch, flags, name):
    outs = []

    def stop_at_build(args):                 # before anything is written into eval/
        outs.append(args.out)
        raise SystemExit(0)

    async def stop_at_agent(args):
        stop_at_build(args)

    monkeypatch.setattr(cli, "build", stop_at_build)
    monkeypatch.setattr(cli, "run_agent", stop_at_agent)
    with pytest.raises(SystemExit):
        cli.main(["eval", "--backend", "claude", *flags])
    assert outs == [str(cli.HERE / "eval" / name)]


def sign_in(api, monkeypatch, refreshes):
    """A sign-in instead of the key: it hands out a token `refreshes` times, then the refresh is rejected.

    It stands where the SDK's credentials do, so no token endpoint is involved."""
    left = [refreshes]

    def provider(**kwargs):
        if not left[0]:
            raise anthropic.WorkloadIdentityError("refresh failed: BODY-NOT-TO-BE-SHOWN", status_code=400)
        left[0] -= 1
        return AccessToken(token="test-key", expires_at=None)

    monkeypatch.delenv("ANTHROPIC_API_KEY")
    api.extra["credentials"] = provider


def test_eval_keeps_the_answers_when_the_sign_in_fails(api, mode, monkeypatch, tmp_path, capsys):
    sign_in(api, monkeypatch, refreshes=1)
    api.replies = [reply(text(REFUSAL))] * 8 + [api_error(401)]     # the 401 makes the SDK refresh
    out = tmp_path / "out.md"
    assert cli.main(["eval", "--backend", "claude", "--out", str(out), *mode]) == 1
    written = out.read_text(encoding="utf-8")
    printed = capsys.readouterr()
    rows = [line for line in written.splitlines() if line.startswith("| q")]
    assert "ERROR (WorkloadIdentityError 400)" in rows[8]
    assert all("ERROR (not asked)" in row for row in rows[9:]) and len(rows) == 12
    assert "8 model calls" in written
    assert len(json.loads((tmp_path / "out.run.json").read_text(encoding="utf-8"))["questions"]) == 8
    assert_nothing_leaked(written, printed.out, printed.err)


def test_ask_reports_a_failed_sign_in_in_one_line(api, mode, monkeypatch, capsys):
    sign_in(api, monkeypatch, refreshes=0)
    assert cli.main(["ask", "hgb?", "--backend", "claude", *mode]) == 1
    printed = capsys.readouterr()
    assert "No answer: the Claude API call failed: WorkloadIdentityError 400" in printed.err
    assert "Usage: " in printed.err and api.sent == []
    assert_nothing_leaked(printed.out, printed.err)
