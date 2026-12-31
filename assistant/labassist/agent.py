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

from .rag import REFUSAL, Answer, check_stop

AGENT_PROMPT = (
    "You answer questions about one patient's synthetic lab results for clinic staff. "
    "The patient's id is {patient_id}.\n"
    "Your sources are the reference sections below and what the tools return. Call get_results "
    "for the patient's results and explain_flag for the meaning of a flag code; do not guess a value.\n"
    "A result's status (final, preliminary, corrected) is not a flag code: its meaning is in the reference sections, so do not call explain_flag for it.\n"
    "After every sentence that states a fact, cite its source id exactly as given, in square "
    "brackets, e.g. [Observation/<id from a tool result>] or [lab-reference.md#<section>], the id of the very source the sentence rests on. "
    "Cite a result's id only for that patient's own values; cite a reference section [lab-reference.md#<section>] for what a test, flag or status means. "
    "Quote values and "
    "units exactly as the sources give them. If the sources do not contain the answer, reply exactly: "
    f"\"{REFUSAL}\" Do not give medical advice or a diagnosis.\n\nReference sections:\n{{sections}}"
)

CITE_AGAIN_IDS = ("Your answer cited no source. Answer again, with the source id in square brackets "
                  "after every sentence that states a fact, e.g. [Observation/<id from a tool result>].")

CITE_USED_IDS = ("Your answer states a value from {ids} without citing it. Answer again and add that "
                 "source id in square brackets after the sentence that states the value.")

CITE_USED_ROWS = ("\nThe results:\n{rows}\nCite the result's source id and quote its value and "
                  "reference range as the result gives them.")

FLAG_WORDS = {"L": ("low", "below"), "LL": ("low", "below"), "H": ("high", "above"),
              "HH": ("high", "above"), "N": ("normal", "within")}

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


def unused_results(text: str, rows: dict, cited: list[str]) -> list[str]:
    """The ids of tool rows whose value the text states (in a sentence naming the test) while the row is not cited."""
    text = LABEL.sub("", text)
    sentences = re.split(r"(?<=[.!?])\s+|\n", text)
    found = []
    for i, row in rows.items():
        value = row.get("value")
        if i in cited or value is None:
            continue
        # a row with a test name counts only in a sentence that names the test: "take 1 tablet" is not a result
        name = str(row.get("test") or "").split(" [")[0].lower()
        token = re.compile(rf"(?<![\w.]){re.escape(str(value))}(?!\w|\.\d)")
        unit = row.get("unit")
        with_unit = re.compile(rf"(?<![\w.]){re.escape(str(value))}(?!\w|\.\d)\s*{re.escape(unit)}") \
            if isinstance(unit, str) and unit else None
        if any((token.search(s) and name in s.lower()) or (with_unit and with_unit.search(s)) for s in sentences):
            found.append(i)
    return found


def unused_findings(text: str, rows: dict, cited: list[str]) -> list[str]:
    """The ids of tool rows not cited whose finding (low, high, normal) the text states about the patient."""
    text = LABEL.sub("", text)
    sentences = [s.lower() for s in re.split(r"(?<=[.!?])\s+|\n", text)]
    found = []
    for i, row in rows.items():
        words = str(row.get("test") or "").split()
        flag = FLAG_WORDS.get(row.get("flag"))
        if i in cited or not words or not flag:
            continue
        stem = words[0].lower()[:5]
        if any(stem in s and "patient" in s and any(re.search(rf"\b{w}\b", s) for w in flag)
               for s in sentences):
            found.append(i)
    return found


class ToolAssistant:
    def __init__(self, tools: list, reference_store: VectorStore, llm: BaseChatModel, patient_id: str,
                 k: int = 3, max_steps: int = 5, repair_binding: dict | None = None):
        # repair_binding: binds the tools on the repair turn so that none can be called; without it they are left out
        self.repair_binding = repair_binding
        self.tools = tools
        self.retriever = reference_store.as_retriever(search_kwargs={"k": k})
        self.llm = llm
        self.patient_id = patient_id
        self.max_steps = max_steps

    def ask(self, question: str) -> Answer:
        return asyncio.run(self.aask(question))

    async def _run(self, call: dict, by_name: dict, ids: list[str], rows_by_id: dict) -> str:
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
            if isinstance(row, dict) and "source" in row:
                rows_by_id[row["source"]] = row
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
        rows_by_id: dict = {}
        text = None
        for _ in range(self.max_steps):
            ai = check_stop(await bound.ainvoke(messages))
            messages.append(ai)
            if not ai.tool_calls:
                text = str(ai.text).strip()
                break
            for call in ai.tool_calls:
                messages.append(ToolMessage(await self._run(call, by_name, tool_ids, rows_by_id),
                                            tool_call_id=call["id"], name=call["name"]))
        if text is None:  # still calling tools: fail closed
            text = REFUSAL
        sources = tool_ids + [i for i in ref_ids if i not in tool_ids]
        cited, invalid = check_ids(text, sources)
        answer = Answer(question, text, sources, cited, invalid)
        missing = []
        if not answer.refused:
            missing = unused_results(text, rows_by_id, cited)
            missing += [i for i in unused_findings(text, rows_by_id, cited) if i not in missing]
        if not answer.refused and (not cited or missing):
            # no tool can be called on the repair turn: a tool call there would end the answer empty
            if not cited:
                again = CITE_AGAIN_IDS
            else:
                again = CITE_USED_IDS.format(ids=", ".join(f"[{i}]" for i in missing)) + CITE_USED_ROWS.format(
                    rows="\n".join(show_row(rows_by_id[i]) for i in missing))
            repair = (self.llm.bind_tools(self.tools, **self.repair_binding)
                      if self.repair_binding else self.llm)
            ai = check_stop(await repair.ainvoke(messages + [HumanMessage(again)]))
            text = str(ai.text).strip()
            cited, invalid = check_ids(text, sources)
            answer = Answer(question, text, sources, cited, invalid, retried=True)
        return answer
