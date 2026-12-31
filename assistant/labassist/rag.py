"""Retrieval-augmented answers with checked citations.

The context is the patient's results plus the k reference sections closest
to the question. Each source is shown to the model as [S1], [S2], ... and
the model must cite those labels. After generation, every label is checked
against the sources actually given: a made-up label is dropped and reported,
so a citation in the output always points at a real source. An answer with
no citation gets one repair turn.
"""

from __future__ import annotations

import re
from dataclasses import dataclass, field

from langchain_core.documents import Document
from langchain_core.embeddings import Embeddings
from langchain_core.language_models import BaseChatModel
from langchain_core.messages import AIMessage, HumanMessage
from langchain_core.prompts import ChatPromptTemplate
from langchain_core.vectorstores import InMemoryVectorStore, VectorStore

REFUSAL = "I don't know based on the available results and notes."

PROMPT = ChatPromptTemplate.from_messages([
    ("system",
     "You answer questions about one patient's synthetic lab results for clinic staff.\n"
     "Use ONLY the numbered sources below. After every sentence that states a fact, "
     "cite its source label in square brackets, e.g. [S2]. Quote values and units exactly "
     "as the sources give them. If the sources do not contain the answer, reply exactly: "
     f"\"{REFUSAL}\" Do not give medical advice or a diagnosis.\n\nSources:\n{{sources}}"),
    ("human", "{question}"),
])

LABEL = re.compile(r"\[S(\d+)\]")

# The ways a turn may end and still be an answer. Ollama reports no stop_reason.
ANSWERED = (None, "end_turn", "tool_use", "stop_sequence")


class ModelStop(RuntimeError):
    """The model stopped for a reason that leaves no answer to use (a refusal, the token limit)."""

    def __init__(self, reason: str):
        super().__init__(f"the model stopped with stop_reason {reason}")
        self.reason = reason


def check_stop(message: AIMessage) -> AIMessage:
    reason = message.response_metadata.get("stop_reason")
    if reason not in ANSWERED:
        raise ModelStop(reason)
    return message


@dataclass
class Answer:
    question: str
    text: str
    sources: list[str]                 # retrieved source ids, in label order
    cited: list[str] = field(default_factory=list)      # valid cited source ids
    invalid_labels: list[str] = field(default_factory=list)
    retried: bool = False              # the citation repair turn ran

    @property
    def refused(self) -> bool:
        return REFUSAL.lower().rstrip(".") in self.text.lower()


def format_sources(docs: list[Document]) -> str:
    return "\n".join(f"[S{i}] ({d.metadata['source']}) {d.page_content}" for i, d in enumerate(docs, 1))


def check_citations(text: str, docs: list[Document]) -> tuple[list[str], list[str]]:
    """The cited source ids that exist, and the labels that do not."""
    cited, invalid = [], []
    for n in LABEL.findall(text):
        i = int(n)
        if 1 <= i <= len(docs):
            sid = docs[i - 1].metadata["source"]
            if sid not in cited:
                cited.append(sid)
        elif f"S{n}" not in invalid:
            invalid.append(f"S{n}")
    return cited, invalid


CITE_AGAIN = ("Your answer cited no source. Answer again, with the source label in square "
               "brackets after every sentence that states a fact.")

# One patient has few results, so they all fit in context. Retrieval is
# used where it pays: picking the reference sections for a question.
MAX_RESULTS_IN_CONTEXT = 30


class LabAssistant:
    """results: the patient's result documents (all of them go into context, up
    to MAX_RESULTS_IN_CONTEXT, retrieved past that); reference: the notes,
    of which the k closest to the question are added (from reference_store if
    given, else an in-memory store)."""

    def __init__(self, results: list[Document], reference: list[Document], embeddings: Embeddings,
                 llm: BaseChatModel, k: int = 3, reference_store: VectorStore | None = None):
        self.results = results
        store = reference_store if reference_store is not None else InMemoryVectorStore.from_documents(reference, embeddings)
        self.ref_retriever = store.as_retriever(search_kwargs={"k": k})
        self.res_retriever = (InMemoryVectorStore.from_documents(results, embeddings)
                              .as_retriever(search_kwargs={"k": MAX_RESULTS_IN_CONTEXT})
                              if len(results) > MAX_RESULTS_IN_CONTEXT else None)
        self.llm = llm
        self.chain = PROMPT | llm

    def retrieve(self, question: str) -> list[Document]:
        results = self.res_retriever.invoke(question) if self.res_retriever else self.results
        return list(results) + self.ref_retriever.invoke(question)

    def ask(self, question: str) -> Answer:
        docs = self.retrieve(question)
        inputs = {"sources": format_sources(docs), "question": question}
        ai = check_stop(self.chain.invoke(inputs))
        text = str(ai.text).strip()     # .text joins the text blocks and skips thinking
        cited, invalid = check_citations(text, docs)
        retried = False
        if not cited and REFUSAL.lower().rstrip(".") not in text.lower():
            # One repair turn: same sources, the model's own answer, and the rule restated.
            # The model's own message goes back as it came, thinking blocks included.
            messages = PROMPT.format_messages(**inputs) + [ai, HumanMessage(CITE_AGAIN)]
            text = str(check_stop(self.llm.invoke(messages)).text).strip()
            cited, invalid = check_citations(text, docs)
            retried = True
        return Answer(question, text, [d.metadata["source"] for d in docs], cited, invalid, retried)
