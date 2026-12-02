"""Where the reference sections live: in memory (default, and the test path) or in PostgreSQL + pgvector."""

from __future__ import annotations

import os

from langchain_core.vectorstores import InMemoryVectorStore, VectorStore

DEFAULT_DSN = "postgresql+psycopg://labassist:labassist@localhost:5433/labassist"


def reference_store(docs, embeddings, backend="memory", dsn=None, collection="lab_reference") -> VectorStore:
    """The notes as a vector store. The pgvector collection is rebuilt on every call,
    so a changed notes file never leaves stale rows. Row ids are the source ids prefixed with
    the collection name: pgvector keys rows table-wide, so a bare source id reused by a second
    collection would leave its rows in the first one and the search would return nothing."""
    if backend == "memory":
        return InMemoryVectorStore.from_documents(docs, embeddings)
    if backend == "pgvector":
        from langchain_postgres import PGVector

        connection = dsn or os.environ.get("LABASSIST_PG_DSN", DEFAULT_DSN)
        return PGVector.from_documents(docs, embeddings, collection_name=collection, connection=connection,
                                       ids=[f"{collection}:{d.metadata['source']}" for d in docs],
                                       pre_delete_collection=True)
    raise ValueError(f"unknown store backend {backend!r}")
