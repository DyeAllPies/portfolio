"""The assistant as a small tool-calling agent over the MCP server's tools.

The model gets the k closest reference sections in its prompt and the server's
tools (get_results, explain_flag, ...) to call for the patient's data. The
citations are the ids the sources carry, e.g. [Observation/MSG00001-1-1] or
[lab-reference.md#platelets], checked after generation against the ids the tools
returned and the sections given: a made-up id is reported, and an answer
with no valid citation gets one repair turn, as in rag.py.
"""

from __future__ import annotations

import asyncio
import json
import re

from langchain_core.language_models import BaseChatModel
from langchain_core.messages import HumanMessage, SystemMessage, ToolMessage
from langchain_core.vectorstores import VectorStore

from .rag import REFUSAL, Answer

AGENT_PROMPT = (
    "You answer questions about one patient's synthetic lab results for clinic staff. "
    "The patient's id is {patient_id}.\n"
    "Your sources are the reference sections below and what the tools return. Call get_results "
    "for the patient's results and explain_flag for the meaning of a flag code; do not guess a value.\n"
    "After every sentence that states a fact, cite its source id exactly as given, in square "
    "brackets, e.g. [Observation/<id from a tool result>] or [lab-reference.md#<section>], the id of the very source the sentence rests on. Quote values and "
    "units exactly as the sources give them. If the sources do not contain the answer, reply exactly: "
    f"\"{REFUSAL}\" Do not give medical advice or a diagnosis.\n\nReference sections:\n{{sections}}"
)

CITE_AGAIN_IDS = ("Your answer cited no source. Answer again, with the source id in square brackets "
                  "after every sentence that states a fact, e.g. [Observation/<id from a tool result>].")

# A citation is a bracketed source id: Observation/<id> or <file>#<section>. [S1] or [note] is not one.
LABEL = re.compile(r"\[([A-Za-z][\w.\-]*[/#][\w.\-]+)\]")


def tool_rows(out) -> list:
    """What a tool returned through the adapters (a str, or a list of content blocks) as Python values."""
    rows = []
    for block in out if isinstance(out, list) else [out]:
        if isinstance(block, dict):
            if block.get("type") != "text":
                continue
            block = block.get("text", "")
        try:
            value = json.loads(block)
        except (TypeError, ValueError):
            value = block
        rows.extend(value if isinstance(value, list) else [value])
    return rows


def show_row(row) -> str:
    if isinstance(row, dict) and "source" in row and "summary" in row:
        return f"[{row['source']}] {row['summary']}"
    return row if isinstance(row, str) else json.dumps(row, separators=(",", ":"))


def check_ids(text: str, sources: list[str]) -> tuple[list[str], list[str]]:
    """The cited ids that are sources, and the id-shaped labels that are not."""
    cited, invalid = [], []
    for label in LABEL.findall(text):
        into = cited if label in sources else invalid
        if label not in into:
            into.append(label)
    return cited, invalid


class ToolAssistant:
    def __init__(self, tools: list, reference_store: VectorStore, llm: BaseChatModel, patient_id: str,
                 k: int = 3, max_steps: int = 5):
        self.tools = tools
        self.retriever = reference_store.as_retriever(search_kwargs={"k": k})
        self.llm = llm
        self.patient_id = patient_id
        self.max_steps = max_steps

    def ask(self, question: str) -> Answer:
        return asyncio.run(self.aask(question))

    async def _run(self, call: dict, by_name: dict, ids: list[str]) -> str:
        tool = by_name.get(call["name"])
        if tool is None:
            return f"Unknown tool {call['name']}"
        try:
            rows = tool_rows(await tool.ainvoke(call["args"]))
        except Exception as e:  # the model may recover: another id, another tool
            return f"Tool error: {e}"
        for row in rows:
            if isinstance(row, dict) and "source" in row and row["source"] not in ids:
                ids.append(row["source"])
        return "\n".join(show_row(r) for r in rows)

    async def aask(self, question: str) -> Answer:
        # PGVector built for sync use has no working async search, so the lookup runs in a thread
        docs = await asyncio.to_thread(self.retriever.invoke, question)
        ref_ids = [d.metadata["source"] for d in docs]
        sections = "\n".join(f"[{d.metadata['source']}] {d.page_content}" for d in docs)
        messages = [SystemMessage(AGENT_PROMPT.format(patient_id=self.patient_id, sections=sections)),
                    HumanMessage(question)]
        by_name = {t.name: t for t in self.tools}
        bound = self.llm.bind_tools(self.tools)
        tool_ids: list[str] = []
        text = None
        for _ in range(self.max_steps):
            ai = await bound.ainvoke(messages)
            messages.append(ai)
            if not ai.tool_calls:
                text = str(ai.text).strip()
                break
            for call in ai.tool_calls:
                messages.append(ToolMessage(await self._run(call, by_name, tool_ids),
                                            tool_call_id=call["id"], name=call["name"]))
        if text is None:  # still calling tools: fail closed
            text = REFUSAL
        sources = tool_ids + [i for i in ref_ids if i not in tool_ids]
        cited, invalid = check_ids(text, sources)
        answer = Answer(question, text, sources, cited, invalid)
        if not cited and not answer.refused:
            # no tools on the repair turn: a tool call there would end the answer empty
            ai = await self.llm.ainvoke(messages + [HumanMessage(CITE_AGAIN_IDS)])
            text = str(ai.text).strip()
            cited, invalid = check_ids(text, sources)
            answer = Answer(question, text, sources, cited, invalid, retried=True)
        return answer
