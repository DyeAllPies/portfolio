"""Command line.

  python -m labassist ask "Which results are abnormal?"
  python -m labassist eval [--out eval/results.md]
  python -m labassist ask|eval --agent [--mcp-url http://localhost:8090/mcp]   (tools from the MCP server)
  options: --gateway http://localhost:8080 --patient pat-...   (live data instead of data/)
           --model llama3.2:3b --embed nomic-embed-text --k 3
           --store {memory,pgvector} [--dsn postgresql+psycopg://...]   (reference sections; default memory)
"""

from __future__ import annotations

import argparse
import asyncio
import contextlib
import datetime as dt
import json
import os
import sys
from pathlib import Path

from langchain_ollama import ChatOllama, OllamaEmbeddings

from .evaluate import load_questions, score, summarize
from .rag import LabAssistant
from .sources import load_observations, reference_sections
from .store import reference_store

HERE = Path(__file__).resolve().parent.parent


def build(args) -> LabAssistant:
    results = load_observations(HERE / "data" / "observations.json", args.gateway, args.patient)
    reference = reference_sections(HERE / "docs" / "lab-reference.md")
    llm = ChatOllama(model=args.model, temperature=0, seed=7)
    embeddings = OllamaEmbeddings(model=args.embed)
    store = reference_store(reference, embeddings, args.store, args.dsn)
    return LabAssistant(results, reference, embeddings, llm, k=args.k, reference_store=store)


@contextlib.asynccontextmanager
async def mcp_tools(args):
    """Open the MCP server (spawned over stdio, or at --mcp-url) and yield its tools."""
    from langchain_mcp_adapters.tools import load_mcp_tools
    from mcp import ClientSession, StdioServerParameters

    if args.mcp_url:
        from mcp.client.streamable_http import streamable_http_client

        transport = streamable_http_client(args.mcp_url)
    else:
        from mcp.client.stdio import stdio_client

        transport = stdio_client(StdioServerParameters(
            command=sys.executable, args=["-m", "labmcp"], cwd=str(HERE.parent / "mcp"),
            env={**os.environ, "GATEWAY_URL": args.gateway or "http://localhost:8080"}))
    async with transport as streams:
        async with ClientSession(streams[0], streams[1]) as session:
            await session.initialize()
            yield await load_mcp_tools(session)


def eval_row(q, a, s) -> str:
    mark = lambda v: "-" if v is None else ("pass" if v else "FAIL")
    return (f"| {s.id} | {q['question']} | {mark(s.retrieval)} | {mark(s.facts)} | {mark(s.cited)} "
            f"| {mark(s.refusal)} | {'PASS' if s.passed else 'FAIL'}{' (retried)' if a.retried else ''} | {a.text.replace(chr(10), ' ').replace('|', '/')} |")


def write_eval_md(args, header, scores, rows) -> None:
    summary = summarize(scores)
    out = [
        f"# Evaluation, {dt.date.today().isoformat()}",
        "",
        header,
        "",
        "| Check | Score |", "|---|---|",
        *[f"| {k} | {v} |" for k, v in summary.items()],
        "",
        "| id | question | retrieval | facts | citations | refusal | result | answer |",
        "|---|---|---|---|---|---|---|---|",
        *rows,
        "",
    ]
    Path(args.out).write_text("\n".join(out), encoding="utf-8")
    print(summary)


async def run_agent(args) -> int:
    from .agent import ToolAssistant

    patient = args.patient or json.loads((HERE / "data" / "patient.json").read_text(encoding="utf-8"))["id"]
    reference = reference_sections(HERE / "docs" / "lab-reference.md")
    llm = ChatOllama(model=args.model, temperature=0, seed=7)
    embeddings = OllamaEmbeddings(model=args.embed)
    store = reference_store(reference, embeddings, args.store, args.dsn)
    async with mcp_tools(args) as tools:
        assistant = ToolAssistant(tools, store, llm, patient, k=args.k)
        if args.command == "ask":
            a = await assistant.aask(args.question)
            print(a.text)
            print("\nSources:", *[f"  {s}" for s in a.sources], sep="\n")
            if a.invalid_labels:
                print("Dropped made-up citations:", ", ".join(a.invalid_labels))
            return 0
        rows, scores = [], []
        for q in load_questions(HERE / "eval" / "questions.jsonl"):
            a = await assistant.aask(q["question"])
            s = score(q, a)
            scores.append(s)
            rows.append(eval_row(q, a, s))
            print(f"{s.id}: {'PASS' if s.passed else 'FAIL'}", file=sys.stderr)
    transport = args.mcp_url or "stdio"
    header = (f"Agent mode: tools from the MCP server (`{transport}`). Model `{args.model}`, embeddings `{args.embed}`, "
              f"store `{args.store}`, top-{args.k} reference sections, temperature 0, run locally with Ollama.")
    write_eval_md(args, header, scores, rows)
    return 0


def main(argv=None) -> int:
    p = argparse.ArgumentParser(prog="labassist")
    p.add_argument("command", choices=["ask", "eval"])
    p.add_argument("question", nargs="?")
    p.add_argument("--gateway")
    p.add_argument("--patient")
    p.add_argument("--model", default="llama3.2:3b")
    p.add_argument("--embed", default="nomic-embed-text")
    p.add_argument("--k", type=int, default=3)
    p.add_argument("--store", choices=["memory", "pgvector"], default="memory")
    p.add_argument("--dsn")
    p.add_argument("--out")
    p.add_argument("--agent", action="store_true")
    p.add_argument("--mcp-url")
    args = p.parse_args(argv)
    args.out = args.out or str(HERE / "eval" / ("results-v3-agent.md" if args.agent else "results.md"))

    if args.command == "ask" and not args.question:
        p.error("ask needs a question")
    if args.agent:
        return asyncio.run(run_agent(args))

    assistant = build(args)
    if args.command == "ask":
        a = assistant.ask(args.question)
        print(a.text)
        print("\nSources:", *[f"  [S{i}] {s}" for i, s in enumerate(a.sources, 1)], sep="\n")
        if a.invalid_labels:
            print("Dropped made-up citations:", ", ".join(a.invalid_labels))
        return 0

    rows, scores = [], []
    for q in load_questions(HERE / "eval" / "questions.jsonl"):
        a = assistant.ask(q["question"])
        s = score(q, a)
        scores.append(s)
        rows.append(eval_row(q, a, s))
        print(f"{s.id}: {'PASS' if s.passed else 'FAIL'}", file=sys.stderr)

    header = (f"Model `{args.model}`, embeddings `{args.embed}`, store `{args.store}`, all results + top-{args.k} "
              "reference sections, temperature 0, run locally with Ollama.")
    write_eval_md(args, header, scores, rows)
    return 0


if __name__ == "__main__":
    sys.exit(main())
