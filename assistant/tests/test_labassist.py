"""Model-free tests: the sources, the citation check, the scorer and the chain
wiring, with LangChain's fake chat model and fake embeddings."""

from pathlib import Path

import pytest
from langchain_core.documents import Document
from langchain_core.embeddings import DeterministicFakeEmbedding
from langchain_core.language_models import FakeListChatModel

from labassist.evaluate import score, summarize
from labassist.rag import REFUSAL, Answer, LabAssistant, check_citations, format_sources
from labassist.sources import load_observations, observation_text, reference_sections

ROOT = Path(__file__).resolve().parent.parent


@pytest.fixture(scope="module")
def results():
    return load_observations(ROOT / "data" / "observations.json")


@pytest.fixture(scope="module")
def notes():
    return reference_sections(ROOT / "docs" / "lab-reference.md")


def test_each_observation_becomes_one_cited_document(results):
    assert [d.metadata["source"] for d in results] == [
        "Observation/MSG00001-1-1", "Observation/MSG00001-1-2",
        "Observation/MSG00001-1-3", "Observation/MSG00001-2-1"]
    hgb = results[0].page_content
    for part in ("Hemoglobin", "718-7", "10.9 g/dL", "12.0-15.5", "Flag: L", "Status: final"):
        assert part in hgb


def test_observation_text_handles_string_and_coded_values():
    assert "Value: Yellow." in observation_text({"code": {"text": "Color"}, "valueString": "Yellow"})
    coded = {"code": {"coding": [{"code": "5767-9"}]},
             "valueCodeableConcept": {"coding": [{"code": "LA25264-5", "display": "Clear"}]}}
    assert "Value: Clear." in observation_text(coded)


def test_reference_notes_split_into_slugged_sections(notes):
    ids = [d.metadata["source"] for d in notes]
    assert ids[0] == "lab-reference.md#hemoglobin"
    assert "lab-reference.md#result-flags-and-status" in ids
    assert all(d.metadata["kind"] == "reference" for d in notes)


def test_citations_are_checked_against_what_was_retrieved():
    docs = [Document(page_content="a", metadata={"source": "X"}),
            Document(page_content="b", metadata={"source": "Y"})]
    cited, invalid = check_citations("Fact one [S1]. Fact two [S2][S1]. Made up [S7].", docs)
    assert cited == ["X", "Y"]
    assert invalid == ["S7"]
    assert format_sources(docs).splitlines()[1] == "[S2] (Y) b"


def test_context_holds_every_result_plus_top_k_notes(results, notes):
    llm = FakeListChatModel(responses=["Hemoglobin was 10.9 g/dL, below range [S1]. Also [S9]."])
    assistant = LabAssistant(results, notes, DeterministicFakeEmbedding(size=64), llm, k=2)
    a = assistant.ask("hemoglobin?")
    assert a.sources[:4] == [d.metadata["source"] for d in results]
    assert len(a.sources) == 6 and all(s.startswith("lab-reference.md#") for s in a.sources[4:])
    assert a.cited == ["Observation/MSG00001-1-1"]
    assert a.invalid_labels == ["S9"]
    assert not a.refused and not a.retried


def test_uncited_answer_gets_one_repair_turn(results, notes):
    llm = FakeListChatModel(responses=["Platelets were 452.", "Platelets were 452 10*3/uL [S3]."])
    a = LabAssistant(results, notes, DeterministicFakeEmbedding(size=64), llm, k=1).ask("platelets?")
    assert a.retried
    assert a.cited == ["Observation/MSG00001-1-3"]


def test_refusal_is_not_repaired(results, notes):
    llm = FakeListChatModel(responses=[REFUSAL, "should not be used"])
    a = LabAssistant(results, notes, DeterministicFakeEmbedding(size=64), llm, k=1).ask("cholesterol?")
    assert a.refused and not a.retried


def _answer(text, sources, cited=(), invalid=()):
    return Answer("q", text, list(sources), list(cited), list(invalid))


def test_scoring_an_answerable_question():
    q = {"id": "q", "must_contain": ["10.9", "low|below"], "expected_sources": ["O/1"]}
    good = score(q, _answer("It is 10.9, below range [S1].", ["O/1", "N/1"], ["O/1"]))
    assert good.passed
    assert not score(q, _answer("It is 10.9 [S1].", ["O/1"], ["O/1"])).facts
    assert not score(q, _answer("It is 10.9, low.", ["O/1"])).cited
    assert not score(q, _answer("10.9 low [S1] [S5]", ["O/1"], ["O/1"], ["S5"])).cited
    assert not score(q, _answer("10.9 low [S1]", ["N/1"], ["N/1"])).retrieval


def test_scoring_refusals_and_summary():
    q = {"id": "r", "expect_refusal": True}
    assert score(q, _answer(REFUSAL, [])).passed
    wrong = score(q, _answer("Cholesterol was 180.", []))
    assert not wrong.passed
    s = summarize([score(q, _answer(REFUSAL, [])), wrong])
    assert s["refusal"] == "1/2" and s["passed"] == "1/2" and s["retrieval"] == "n/a"
