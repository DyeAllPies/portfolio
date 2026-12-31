"""Command line.

  python -m labassist ask "Which results are abnormal?"
  python -m labassist eval [--out eval/results.md]
  python -m labassist ask|eval --agent [--mcp-url http://localhost:8090/mcp]   (tools from the MCP server)
  options: --gateway http://localhost:8080 --patient pat-...   (live data instead of data/)
           --model llama3.2:3b --embed nomic-embed-text --k 3
           --store {memory,pgvector} [--dsn postgresql+psycopg://...]   (reference sections; default memory)
           --backend {ollama,claude}   (the chat model; default ollama. Embeddings run in Ollama on both)
           --timeout 120 --max-retries 2   (claude only: seconds per request, retries by the SDK)

The default model is llama3.2:3b for ollama and claude-opus-5-6 for claude, which
needs ANTHROPIC_API_KEY or an `ant auth login` profile. A Claude API error left after
the retries, or a failed refresh of the sign-in, stops the run; eval keeps the
answers it already has.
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

import anthropic
from langchain_ollama import OllamaEmbeddings

from .backend import DEFAULT_MODELS, EFFORT, MAX_TOKENS, Chat, make_chat, usage_line
from .evaluate import load_questions, score, summarize
from .judge import run_record, save_run
from .rag import LabAssistant, ModelStop
from .sources import load_observations, reference_sections
from .store import reference_store

HERE = Path(__file__).resolve().parent.parent


def build(args) -> tuple[LabAssistant, Chat]:
    # first, so missing credentials stop the run before anything else is touched
    chat = make_chat(args.backend, args.model, args.timeout, args.max_retries)
    results = load_observations(HERE / "data" / "observations.json", args.gateway, args.patient)
    reference = reference_sections(HERE / "docs" / "lab-reference.md")
    embeddings = OllamaEmbeddings(model=args.embed)
    store = reference_store(reference, embeddings, args.store, args.dsn)
    return LabAssistant(results, reference, embeddings, chat.llm, k=args.k, reference_store=store), chat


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


def error_row(q, reason: str) -> str:
    return f"| {q['id']} | {q['question']} | - | - | - | - | ERROR ({reason}) | |"


def usage_of(args, chat) -> str:
    return usage_line(args.backend, args.model, chat.log.calls)


def api_reason(e: anthropic.AnthropicError) -> str:
    """The error's class and HTTP status. Never its message, which can hold a response body."""
    status = getattr(e, "status_code", None)
    return f"{type(e).__name__} {status}" if status else type(e).__name__


def no_answer(why, args, chat) -> int:
    print(f"No answer: {why}", usage_of(args, chat), sep="\n", file=sys.stderr)
    return 1


def stopped_rows(left: list[dict], reason: str) -> list[str]:
    """The rows for the question whose API call failed and for those after it, which are not asked."""
    first, *rest = left
    print(f"{first['id']}: ERROR ({reason}); {len(rest)} questions not asked", file=sys.stderr)
    return [error_row(first, reason), *(error_row(q, "not asked") for q in rest)]


def model_header(args) -> str:
    return (f"Model `{args.model}` via the Claude API (effort {EFFORT}, max_tokens {MAX_TOKENS}), "
            f"embeddings `{args.embed}` run locally with Ollama, store `{args.store}`")


def write_eval_md(args, header, scores, rows, records, usage: str = "") -> int:
    """Write the results file and the run file; 1 if a question got no answer."""
    errors = len(rows) - len(scores)
    summary = summarize(scores, errors)
    out = [
        f"# Evaluation, {dt.date.today().isoformat()}",
        "",
        header,
        "",
        *([usage, ""] if usage else []),
        "| Check | Score |", "|---|---|",
        *[f"| {k} | {v} |" for k, v in summary.items()],
        "",
        "| id | question | retrieval | facts | citations | refusal | result | answer |",
        "|---|---|---|---|---|---|---|---|",
        *rows,
        "",
    ]
    Path(args.out).write_text("\n".join(out), encoding="utf-8")
    save_run(Path(args.out.removesuffix(".md") + ".run.json"), args.model, "agent" if args.agent else "rag", records)
    print(summary)
    if usage:
        print(usage)
    return 1 if errors else 0


async def run_agent(args) -> int:
    from .agent import ToolAssistant

    chat = make_chat(args.backend, args.model, args.timeout, args.max_retries)
    patient = args.patient or json.loads((HERE / "data" / "patient.json").read_text(encoding="utf-8"))["id"]
    reference = reference_sections(HERE / "docs" / "lab-reference.md")
    embeddings = OllamaEmbeddings(model=args.embed)
    store = reference_store(reference, embeddings, args.store, args.dsn)
    async with mcp_tools(args) as tools:
        assistant = ToolAssistant(tools, store, chat.llm, patient, k=args.k, repair_binding=chat.repair_binding)
        # ModelStop is caught inside this block: the MCP task groups wrap an
        # exception that leaves it in an ExceptionGroup.
        if args.command == "ask":
            try:
                a = await assistant.aask(args.question)
            except ModelStop as stop:
                return no_answer(stop, args, chat)
            except anthropic.AnthropicError as e:   # an API error or a failed sign-in
                return no_answer(f"the Claude API call failed: {api_reason(e)}", args, chat)
            print(a.text)
            print("\nSources:", *[f"  {s}" for s in a.sources], sep="\n")
            if a.invalid_labels:
                print("Dropped made-up citations:", ", ".join(a.invalid_labels))
            print(usage_of(args, chat), file=sys.stderr)
            return 0
        rows, scores, records = [], [], []
        questions = load_questions(HERE / "eval" / "questions.jsonl")
        for n, q in enumerate(questions):
            try:
                a = await assistant.aask(q["question"])
            except ModelStop as stop:
                rows.append(error_row(q, stop.reason))
                print(f"{q['id']}: ERROR ({stop.reason})", file=sys.stderr)
                continue
            except anthropic.AnthropicError as e:   # an API error or a failed sign-in
                if not scores:   # nothing to keep: an earlier results file stays as it is
                    return no_answer(f"the Claude API call for {q['id']} failed: {api_reason(e)}", args, chat)
                rows += stopped_rows(questions[n:], api_reason(e))
                break
            s = score(q, a)
            scores.append(s)
            rows.append(eval_row(q, a, s))
            records.append(run_record(q, a, s))
            print(f"{s.id}: {'PASS' if s.passed else 'FAIL'}", file=sys.stderr)
    transport = args.mcp_url or "stdio"
    if args.backend == "claude":
        header = (f"Agent mode: tools from the MCP server (`{transport}`). {model_header(args)}, "
                  f"top-{args.k} reference sections.")
    else:
        header = (f"Agent mode: tools from the MCP server (`{transport}`). Model `{args.model}`, embeddings `{args.embed}`, "
                  f"store `{args.store}`, top-{args.k} reference sections, temperature 0, run locally with Ollama.")
    return write_eval_md(args, header, scores, rows, records, usage_of(args, chat))


def main(argv=None) -> int:
    p = argparse.ArgumentParser(prog="labassist")
    p.add_argument("command", choices=["ask", "eval"])
    p.add_argument("question", nargs="?")
    p.add_argument("--gateway")
    p.add_argument("--patient")
    p.add_argument("--backend", choices=list(DEFAULT_MODELS), default="ollama")
    p.add_argument("--model")
    p.add_argument("--timeout", type=float, default=120)
    p.add_argument("--max-retries", type=int, default=2)
    p.add_argument("--embed", default="nomic-embed-text")
    p.add_argument("--k", type=int, default=3)
    p.add_argument("--store", choices=["memory", "pgvector"], default="memory")
    p.add_argument("--dsn")
    p.add_argument("--out")
    p.add_argument("--agent", action="store_true")
    p.add_argument("--mcp-url")
    args = p.parse_args(argv)
    args.model = args.model or DEFAULT_MODELS[args.backend]
    if args.backend == "claude":   # a hosted run never overwrites the local files
        default_out = "results-claude-agent.md" if args.agent else "results-claude.md"
    else:
        default_out = "results-v3-agent.md" if args.agent else "results.md"
    args.out = args.out or str(HERE / "eval" / default_out)

    if args.command == "ask" and not args.question:
        p.error("ask needs a question")
    if args.agent:
        return asyncio.run(run_agent(args))

    assistant, chat = build(args)
    if args.command == "ask":
        try:
            a = assistant.ask(args.question)
        except ModelStop as stop:
            return no_answer(stop, args, chat)
        except anthropic.AnthropicError as e:   # an API error or a failed sign-in
            return no_answer(f"the Claude API call failed: {api_reason(e)}", args, chat)
        print(a.text)
        print("\nSources:", *[f"  [S{i}] {s}" for i, s in enumerate(a.sources, 1)], sep="\n")
        if a.invalid_labels:
            print("Dropped made-up citations:", ", ".join(a.invalid_labels))
        print(usage_of(args, chat), file=sys.stderr)
        return 0

    rows, scores, records = [], [], []
    questions = load_questions(HERE / "eval" / "questions.jsonl")
    for n, q in enumerate(questions):
        try:
            a = assistant.ask(q["question"])
        except ModelStop as stop:
            rows.append(error_row(q, stop.reason))
            print(f"{q['id']}: ERROR ({stop.reason})", file=sys.stderr)
            continue
        except anthropic.AnthropicError as e:   # an API error or a failed sign-in
            if not scores:   # nothing to keep: an earlier results file stays as it is
                return no_answer(f"the Claude API call for {q['id']} failed: {api_reason(e)}", args, chat)
            rows += stopped_rows(questions[n:], api_reason(e))
            break
        s = score(q, a)
        scores.append(s)
        rows.append(eval_row(q, a, s))
        records.append(run_record(q, a, s))
        print(f"{s.id}: {'PASS' if s.passed else 'FAIL'}", file=sys.stderr)

    if args.backend == "claude":
        header = f"{model_header(args)}, all results + top-{args.k} reference sections."
    else:
        header = (f"Model `{args.model}`, embeddings `{args.embed}`, store `{args.store}`, all results + top-{args.k} "
                  "reference sections, temperature 0, run locally with Ollama.")
    return write_eval_md(args, header, scores, rows, records, usage_of(args, chat))


if __name__ == "__main__":
    sys.exit(main())
