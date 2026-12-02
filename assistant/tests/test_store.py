"""Reference store tests: the in-memory default and the backend switch run model-free;
the pgvector cases run only when LABASSIST_PG_DSN points at a database with pgvector."""

import os
from pathlib import Path

import pytest
from langchain_core.documents import Document
from langchain_core.embeddings import DeterministicFakeEmbedding
from langchain_core.language_models import FakeListChatModel

from labassist.rag import LabAssistant
from labassist.sources import load_observations, reference_sections
from labassist.store import reference_store

ROOT = Path(__file__).resolve().parent.parent
DSN = os.environ.get("LABASSIST_PG_DSN")
needs_db = pytest.mark.skipif(not DSN, reason="LABASSIST_PG_DSN not set")


@pytest.fixture(scope="module")
def notes():
    return reference_sections(ROOT / "docs" / "lab-reference.md")


@pytest.fixture
def emb():
    return DeterministicFakeEmbedding(size=64)


def _section(notes, source):
    return next(d for d in notes if d.metadata["source"] == source)


def test_memory_store_returns_the_closest_section(notes, emb):
    store = reference_store(notes, emb)
    platelets = _section(notes, "lab-reference.md#platelets")
    hit = store.similarity_search(platelets.page_content, k=1)
    assert [d.metadata["source"] for d in hit] == ["lab-reference.md#platelets"]


def test_unknown_backend_is_refused(notes, emb):
    with pytest.raises(ValueError):
        reference_store(notes, emb, backend="nope")


def test_injected_store_replaces_the_default(notes, emb):
    only = Document(page_content="only note", metadata={"source": "x.md#only", "kind": "reference"})
    store = reference_store([only], emb)
    results = load_observations(ROOT / "data" / "observations.json")
    llm = FakeListChatModel(responses=["ok [S1]"])
    a = LabAssistant(results, notes, emb, llm, k=1, reference_store=store).ask("hemoglobin?")
    assert a.sources[-1] == "x.md#only"


@needs_db
def test_pgvector_returns_the_closest_section(notes, emb):
    store = reference_store(notes, emb, "pgvector", DSN, collection="t_closest")
    platelets = _section(notes, "lab-reference.md#platelets")
    hit = store.similarity_search(platelets.page_content, k=1)
    assert [d.metadata["source"] for d in hit] == ["lab-reference.md#platelets"]


@needs_db
def test_pgvector_rebuild_drops_stale_rows(notes, emb):
    reference_store(notes[:2], emb, "pgvector", DSN, collection="t_rebuild")
    store = reference_store(notes[2:3], emb, "pgvector", DSN, collection="t_rebuild")
    got = [d.metadata["source"] for d in store.similarity_search("anything", k=10)]
    assert got == [notes[2].metadata["source"]]


@needs_db
def test_pgvector_and_memory_rank_alike(notes, emb):
    mem = reference_store(notes, emb)
    pg = reference_store(notes, emb, "pgvector", DSN, collection="t_rank")
    for q in ("hemoglobin low?", "platelet count", "what do the flags mean"):
        want = [d.metadata["source"] for d in mem.similarity_search(q, k=3)]
        got = [d.metadata["source"] for d in pg.similarity_search(q, k=3)]
        assert got == want


def test_pgvector_row_ids_are_scoped_to_the_collection(notes, emb, monkeypatch):
    """pgvector keys rows table-wide: the same source id in two collections must not collide."""
    import langchain_postgres

    seen = {}

    def fake(docs, embeddings, collection_name, connection, ids, pre_delete_collection):
        seen[collection_name] = ids

    monkeypatch.setattr(langchain_postgres.PGVector, "from_documents", fake)
    reference_store(notes, emb, "pgvector", "postgresql+psycopg://x/y", collection="one")
    reference_store(notes, emb, "pgvector", "postgresql+psycopg://x/y", collection="two")
    assert len(set(seen["one"]) | set(seen["two"])) == 2 * len(notes)
