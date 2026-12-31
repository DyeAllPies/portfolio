"""Model-free tests of the LLM judge, with LangChain's fake chat model."""

import argparse
import json
from pathlib import Path

import langchain_ollama
import pytest
from langchain_core.language_models import FakeListChatModel

from labassist import judge
from labassist.__main__ import write_eval_md
from labassist.evaluate import Score
from labassist.rag import Answer

ROOT = Path(__file__).resolve().parent.parent
SAVED = ROOT / "eval" / "results-v3-agent-before-repair.run.json"
PASS = '{"reason": "supported", "verdict": "pass"}'


class Recorder(FakeListChatModel):
    """The fake chat model, keeping every prompt it was sent."""

    prompts: list = []

    def invoke(self, messages, *args, **kwargs):
        self.prompts.append(messages[-1].content)
        return super().invoke(messages, *args, **kwargs)


class NeverCalled(FakeListChatModel):
    def invoke(self, *args, **kwargs):
        raise AssertionError("the judge model was called")


@pytest.fixture(scope="module")
def texts():
    return judge.source_texts(ROOT)


def fake_main(monkeypatch, llm, digests=None):
    """Point judge.main at a fake model and a fake model list, so no test needs Ollama."""
    monkeypatch.setattr(langchain_ollama, "ChatOllama", lambda **kwargs: llm)
    monkeypatch.setattr(judge, "installed_digests", lambda: digests or {})


def record(**changes):
    base = {"id": "q01", "question": "What was it?", "answer": "10.9 g/dL.", "sources": [], "cited": [],
            "invalid_labels": [], "retried": False,
            "checks": {"retrieval": True, "facts": True, "cited": True, "refusal": True}, "passed": True}
    return {**base, **changes}


def test_same_model_is_refused():
    for a, b in [("llama3.2:3b", "llama3.2:3b"), ("llama3.2", "llama3.2:latest"),
                 ("registry.ollama.ai/library/llama3.2:3b", "llama3.2:3b"), (" LLAMA3.2:3B", "llama3.2:3b"),
                 ("library/llama3.2:3b", "llama3.2:3b"), ("Library/llama3.2", "llama3.2:latest")]:
        with pytest.raises(ValueError):
            judge.check_models(a, b)
    judge.check_models("qwen2.5:7b", "llama3.2:3b")


def test_same_weights_is_refused():
    with pytest.raises(ValueError):
        judge.check_models("llama3.2", "llama3.2:3b", {"llama3.2:latest": "d1", "llama3.2:3b": "d1"})
    judge.check_models("llama3.2", "llama3.2:3b", {"llama3.2:latest": "d1", "llama3.2:3b": "d2"})


def test_main_refuses_same_weights(monkeypatch, tmp_path):
    fake_main(monkeypatch, NeverCalled(responses=[PASS]), {"llama3.2:latest": "d1", "llama3.2:3b": "d1"})
    out = tmp_path / "report.md"
    with pytest.raises(SystemExit) as stop:
        judge.main([str(SAVED), "--judge", "llama3.2", "--out", str(out)])
    assert stop.value.code == 2
    assert not out.exists()


def test_tagless_name_is_latest():
    with pytest.raises(ValueError):
        judge.check_models("llama3.2", "llama3.2:latest")


def test_main_refuses_same_model_before_any_call(monkeypatch, tmp_path):
    fake_main(monkeypatch, NeverCalled(responses=[PASS]))
    out = tmp_path / "report.md"
    with pytest.raises(SystemExit) as stop:
        judge.main([str(SAVED), "--judge", "llama3.2:3b", "--out", str(out)])
    assert stop.value.code == 2
    assert not out.exists()


@pytest.mark.parametrize("reply", [
    "The answer is fine.",
    "{}",
    '{"reason": "x", "verdict": "PASS"}',
    '{"reason": "x", "verdict": true}',
    '```json\n{"reason": "x", "verdict": "pass"}\n```',
    '{"reason": "x", "verdict": "pass", "score": 1}',
    '{"reason": "", "verdict": "pass"}',
    '["x", "pass"]',
    "[" * 100000,
], ids=["prose", "empty", "upper", "boolean", "fenced", "extra-key", "empty-reason", "list", "deep"])
def test_malformed_verdict_is_error_never_pass(reply):
    assert judge.parse_verdict(reply).verdict == "error"


def test_duplicate_key_is_error():
    assert judge.parse_verdict('{"reason":"x","verdict":"fail","verdict":"pass"}').verdict == "error"


def test_lone_surrogate_reason_is_error():
    assert judge.parse_verdict('{"reason": "\\ud800", "verdict": "pass"}').verdict == "error"


def test_raw_surrogate_reply_gives_a_writable_error():
    verdict = judge.parse_verdict("not JSON \ud800")
    assert verdict.verdict == "error"
    verdict.reason.encode("utf-8")


def test_out_directory_exits_before_any_call(monkeypatch, tmp_path):
    fake_main(monkeypatch, NeverCalled(responses=[PASS]))
    with pytest.raises(SystemExit) as stop:
        judge.main([str(SAVED), "--judge", "qwen2.5:7b", "--out", str(tmp_path)])
    assert stop.value.code == 2


def test_out_naming_the_run_file_is_refused(monkeypatch, tmp_path):
    fake_main(monkeypatch, NeverCalled(responses=[PASS]))
    path = tmp_path / "x.run.json"
    judge.save_run(path, "llama3.2:3b", "rag", [record()])
    before = path.read_bytes()
    (tmp_path / "sub").mkdir()
    with pytest.raises(SystemExit) as stop:
        judge.main([str(path), "--judge", "qwen2.5:7b", "--out", str(tmp_path / "sub" / ".." / path.name)])
    assert stop.value.code == 2
    assert path.read_bytes() == before


def test_errors_stay_out_of_agreement_and_exit_1(monkeypatch, tmp_path, capsys):
    path = tmp_path / "x.run.json"
    judge.save_run(path, "llama3.2:3b", "rag", [record(), record(id="q02")])
    # q01: faithful is an error, answers passes; q02: both pass
    fake_main(monkeypatch, FakeListChatModel(responses=["not json", PASS, PASS, PASS]))
    assert judge.main([str(path), "--judge", "qwen2.5:7b"]) == 1
    report = (tmp_path / "x.judge.md").read_text(encoding="utf-8")
    assert "citations check: 1/1" in report
    assert "facts and refusal: 2/2" in report
    assert "vs rule result: 1/1" in report
    assert "error verdicts: 1" in report
    assert "| ERROR | pass | - |" in report
    assert "vs rule result: 1/1" in capsys.readouterr().out


def saved_question(qid):
    return next(q for q in judge.load_run(SAVED)["questions"] if q["id"] == qid)


def test_faithful_prompt_holds_only_cited_sources(texts):
    llm = Recorder(responses=[PASS], prompts=[])
    judge.judge_item(saved_question("q03"), llm, texts)
    faithful, answers = llm.prompts
    result = f"[Observation/MSG00001-1-3]\n{texts['Observation/MSG00001-1-3']}"
    assert texts["lab-reference.md#platelets"] in faithful
    assert result not in faithful
    assert result in answers


def test_s_labels_match_source_order(texts):
    first, second = "Observation/MSG00001-1-1", "Observation/MSG00001-1-2"
    llm = Recorder(responses=[PASS], prompts=[])
    judge.judge_item(record(answer="7.2 [S2].", sources=[first, second], cited=[second]), llm, texts)
    assert f"[S2] {second}\n{texts[second]}" in llm.prompts[0]


def test_unknown_cited_source_is_named(texts):
    with pytest.raises(ValueError, match="lab-reference.md#no-such-section"):
        judge.judge_item(record(cited=["lab-reference.md#no-such-section"]), NeverCalled(responses=[PASS]), texts)


def test_saved_run_disagreements(texts):
    run = judge.load_run(SAVED)
    verdicts = judge.judge_run(run, FakeListChatModel(responses=[PASS]), "qwen2.5:7b", texts)
    assert judge.agreement(run, verdicts)["question"] == (9, 12)
    report = judge.render_report(run, verdicts, "qwen2.5:7b", SAVED.name)
    listed = [line.split(":")[0].removeprefix("### ") for line in report.splitlines() if line.startswith("### ")]
    assert listed == ["q02", "q03", "q09"]


@pytest.mark.parametrize("body", [
    [],
    {"model": "m", "questions": ["q01"]},
    {"model": "m", "questions": [{k: v for k, v in record().items() if k != "sources"}]},
    {"model": "m", "questions": [record(checks={"retrieval": True})]},
    {"model": 5, "questions": [record()]},
    {"model": "m", "questions": [record(cited=None)]},
    {"model": "m", "questions": [record(sources=None)]},
], ids=["list", "record-not-object", "no-sources", "no-check", "model-number", "cited-null", "sources-null"])
def test_wrong_shape_run_file_is_refused(tmp_path, body):
    path = tmp_path / "bad.run.json"
    path.write_text(json.dumps(body), encoding="utf-8")
    with pytest.raises(ValueError):
        judge.load_run(path)


def test_per_rubric_disagreement_is_listed():
    # the judge and the rules both fail the question, but not for the same reason
    run = {"model": "m", "questions": [record(passed=False)]}
    verdicts = [{"faithful": judge.Verdict("fail", "uncited claim"), "answers": judge.Verdict("pass", "ok")}]
    report = judge.render_report(run, verdicts, "j", "x.run.json")
    assert "- disagrees with the rules on: faithful\n" in report
    assert "uncited claim" in report


@pytest.mark.parametrize("run_file, out", [("nope.run.json", "report.md"), (SAVED, "no/report.md")],
                         ids=["missing-run", "missing-out-dir"])
def test_bad_path_exits_before_any_call(monkeypatch, tmp_path, run_file, out):
    fake_main(monkeypatch, NeverCalled(responses=[PASS]))
    with pytest.raises(SystemExit) as stop:
        judge.main([str(tmp_path / run_file), "--judge", "qwen2.5:7b", "--out", str(tmp_path / out)])
    assert stop.value.code == 2


def test_dotted_out_keeps_its_own_run_file(tmp_path):
    for name in ("ev.md", "ev.v2"):
        args = argparse.Namespace(out=str(tmp_path / name), model=name, agent=False)
        write_eval_md(args, "header", [], [], [record()])
    assert judge.load_run(tmp_path / "ev.run.json")["model"] == "ev.md"
    assert judge.load_run(tmp_path / "ev.v2.run.json")["model"] == "ev.v2"


def test_eval_writes_the_run_file(tmp_path):
    q = {"question": "What was it?"}
    a = Answer("What was it?", "10.9 g/dL [S1].", ["Observation/MSG00001-1-1"], ["Observation/MSG00001-1-1"])
    s = Score("q01", True, True, True, True)
    args = argparse.Namespace(out=str(tmp_path / "results.md"), model="llama3.2:3b", agent=False)
    write_eval_md(args, "header", [s], ["| row |"], [judge.run_record(q, a, s)])
    run = judge.load_run(tmp_path / "results.run.json")
    assert (run["model"], run["mode"]) == ("llama3.2:3b", "rag")
    assert run["questions"] == [json.loads(json.dumps(judge.run_record(q, a, s)))]
