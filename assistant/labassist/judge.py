"""An LLM judge over a saved eval run, compared with the rule checks.

  python -m labassist.judge RUN.run.json --judge MODEL [--out REPORT.md]

The judge is a different model from the one that answered. It grades two
rubric items, one model call each: whether the answer is faithful to the
sources it cites, and whether it answers the question. It never sees the rule
results. A reply that is not exactly the asked-for JSON is an error, never a
pass.
"""

from __future__ import annotations

import argparse
import json
import sys
from dataclasses import dataclass
from pathlib import Path

from langchain_core.language_models import BaseChatModel
from langchain_core.messages import HumanMessage, SystemMessage

from .sources import load_observations, reference_sections

HERE = Path(__file__).resolve().parent.parent

FAITHFUL_RUBRIC = (
    "Is every factual statement in the answer supported by the CITED sources below? "
    "A statement that rests on a source that is not cited fails. An answer that states "
    "facts and cites nothing fails. A plain refusal states no fact and passes."
)

ANSWERS_RUBRIC = (
    "Does the answer answer the question that was asked? A refusal passes only when the "
    "sources really do not contain the answer."
)

VERDICT_SCHEMA = {
    "type": "object",
    "properties": {
        "reason": {"type": "string"},
        "verdict": {"type": "string", "enum": ["pass", "fail"]},
    },
    "required": ["reason", "verdict"],
    "additionalProperties": False,
}

INSTRUCTIONS = (
    "You grade one answer about a patient's synthetic lab results against one rubric.\n"
    "Rubric: {rubric}\n"
    'Reply with JSON only: "reason", one short sentence, then "verdict", "pass" or "fail".'
)

CHECKS = ("retrieval", "facts", "cited", "refusal")
RECORD_KEYS = {"id", "question", "answer", "sources", "cited", "checks", "passed"}
COMPARISONS = (
    ("faithful", "faithful verdict vs the rule citations check"),
    ("answers", "answers verdict vs the rules facts and refusal"),
    ("question", "question: judge (both verdicts pass) vs rule result"),
)


@dataclass
class Verdict:
    verdict: str        # "pass", "fail" or "error"
    reason: str


def run_record(q: dict, a, s) -> dict:
    """One run-file entry from the question, its rag.Answer and its evaluate.Score."""
    return {
        "id": s.id,
        "question": q["question"],
        "answer": a.text,
        "sources": list(a.sources),
        "cited": list(a.cited),
        "invalid_labels": list(a.invalid_labels),
        "retried": a.retried,
        "checks": {name: getattr(s, name) for name in CHECKS},
        "passed": s.passed,
    }


def save_run(path: Path, model: str, mode: str, records: list[dict]) -> None:
    run = {"model": model, "mode": mode, "questions": records}
    Path(path).write_text(json.dumps(run, indent=1, ensure_ascii=False) + "\n", encoding="utf-8")


def load_run(path: Path) -> dict:
    run = json.loads(Path(path).read_text(encoding="utf-8"))
    if not isinstance(run, dict):
        raise ValueError(f"{path}: the run file is not a JSON object")
    if not isinstance(run.get("model"), str) or not run["model"]:
        raise ValueError(f"{path}: no answering model in the run file")
    if not isinstance(run.get("questions"), list) or not run["questions"]:
        raise ValueError(f"{path}: no questions in the run file")
    for record in run["questions"]:
        if not (isinstance(record, dict) and RECORD_KEYS <= record.keys()
                and isinstance(record["checks"], dict) and set(CHECKS) <= record["checks"].keys()):
            raise ValueError(f"{path}: a question is missing a key of the run file")
        if not (isinstance(record["sources"], list) and isinstance(record["cited"], list)):
            raise ValueError(f"{path}: sources and cited must be lists")
    return run


def source_texts(root: Path) -> dict[str, str]:
    """{source id: text} of the bundled results and reference notes."""
    docs = (load_observations(Path(root) / "data" / "observations.json")
            + reference_sections(Path(root) / "docs" / "lab-reference.md"))
    return {d.metadata["source"]: d.page_content for d in docs}


def model_name(s: str) -> str:
    """An Ollama model name in one spelling: lower case, no default registry or namespace, with its tag."""
    name = s.lower().strip().removeprefix("registry.ollama.ai/").removeprefix("library/")
    return name if ":" in name.rsplit("/", 1)[-1] else f"{name}:latest"


def check_models(judge: str, answering: str, digests: dict[str, str] | None = None) -> None:
    """Raise if the judge is the answering model, by name or by weights (an Ollama alias, seen when both are installed)."""
    a, b = model_name(judge), model_name(answering)
    digests = digests or {}
    if a == b or (a in digests and digests.get(b) == digests[a]):
        raise ValueError(f"the judge ({judge}) is the answering model ({answering}); pick another one")


def installed_digests() -> dict[str, str]:
    """{model name: digest} of the models Ollama has, {} if it cannot be asked."""
    try:
        import ollama

        return {model_name(m.model): m.digest for m in ollama.Client().list().models if m.model and m.digest}
    except Exception:
        return {}


def parse_verdict(text: str) -> Verdict:
    def unique(pairs):
        if len({k for k, _ in pairs}) != len(pairs):
            raise ValueError("duplicate key")
        return dict(pairs)

    try:
        data = json.loads(text, object_pairs_hook=unique)
        if not isinstance(data, dict) or set(data) != {"reason", "verdict"}:
            raise ValueError("not an object with exactly the keys reason and verdict")
        if not isinstance(data["reason"], str) or not data["reason"].strip():
            raise ValueError("reason is not a non-empty string")
        data["reason"].encode("utf-8")  # a lone surrogate would fail the report write
        if data["verdict"] not in ("pass", "fail"):
            raise ValueError('verdict is not "pass" or "fail"')
        return Verdict(data["verdict"], data["reason"])
    except (TypeError, ValueError, RecursionError) as e:
        quoted = str(text)[:200].encode("utf-8", "backslashreplace").decode("utf-8")
        return Verdict("error", f"malformed verdict ({e}): {quoted}")


def _source_blocks(ids: list[str], record: dict, texts: dict[str, str]) -> str:
    """Each source headed by its [S#] label when the record gave it one, else by its id."""
    order = record["sources"]
    blocks = []
    for sid in ids:
        if sid not in texts:
            raise ValueError(f"{record['id']}: unknown source id {sid}")
        head = f"[S{order.index(sid) + 1}] {sid}" if sid in order else f"[{sid}]"
        blocks.append(f"{head}\n{texts[sid]}")
    return "\n\n".join(blocks) or "(none cited)"


def judge_item(record: dict, llm: BaseChatModel, texts: dict[str, str]) -> dict[str, Verdict]:
    def ask(rubric: str, title: str, ids: list[str]) -> Verdict:
        human = (f"Question: {record['question']}\n\nAnswer: {record['answer']}\n\n"
                 f"{title}:\n{_source_blocks(ids, record, texts)}")
        messages = [SystemMessage(INSTRUCTIONS.format(rubric=rubric)), HumanMessage(human)]
        return parse_verdict(llm.invoke(messages).content)

    return {
        "faithful": ask(FAITHFUL_RUBRIC, "Cited sources", record["cited"]),
        "answers": ask(ANSWERS_RUBRIC, "All sources", list(texts)),
    }


def judge_run(run: dict, llm: BaseChatModel, judge_model: str, texts: dict[str, str],
              digests: dict[str, str] | None = None) -> list[dict[str, Verdict]]:
    """The verdicts for each question of the run, in its order."""
    check_models(judge_model, run["model"], digests)
    return [judge_item(record, llm, texts) for record in run["questions"]]


def _compare(record: dict, verdicts: dict[str, Verdict]) -> dict[str, bool | None]:
    """Whether judge and rules agree, per comparison; None where there is nothing to compare."""
    checks = record["checks"]
    faithful, answers = verdicts["faithful"].verdict, verdicts["answers"].verdict
    faithful_ok, answers_ok = faithful != "error", answers != "error"
    rule_answers = checks["facts"] is not False and checks["refusal"] is not False
    return {
        "faithful": ((faithful == "pass") == checks["cited"]
                     if faithful_ok and checks["cited"] is not None else None),
        "answers": (answers == "pass") == rule_answers if answers_ok else None,
        "question": ((faithful == "pass" and answers == "pass") == record["passed"]
                     if faithful_ok and answers_ok else None),
    }


def agreement(run: dict, verdicts: list[dict[str, Verdict]]) -> dict:
    """{comparison: (agree, compared)} plus "errors", the number of error verdicts."""
    rows = [_compare(r, v) for r, v in zip(run["questions"], verdicts, strict=True)]
    counts: dict = {}
    for name, _ in COMPARISONS:
        compared = [row[name] for row in rows if row[name] is not None]
        counts[name] = (sum(compared), len(compared))
    counts["errors"] = sum(v.verdict == "error" for pair in verdicts for v in pair.values())
    return counts


def _count_lines(counts: dict) -> list[str]:
    lines = []
    for name, label in COMPARISONS:
        agree, compared = counts[name]
        lines.append(f"- {label}: {f'{agree}/{compared}' if compared else 'n/a'}")
    return lines


def _one_line(text: str) -> str:
    return text.replace("\r", " ").replace("\n", " ").replace("|", "/")


def render_report(run: dict, verdicts: list[dict[str, Verdict]], judge_model: str, run_name: str) -> str:
    mark = lambda v: "-" if v is None else ("pass" if v else "FAIL")
    shown = lambda v: {"pass": "pass", "fail": "FAIL", "error": "ERROR"}[v.verdict]
    counts = agreement(run, verdicts)
    rows, entries = [], []
    for record, pair in zip(run["questions"], verdicts, strict=True):
        checks = record["checks"]
        compared = _compare(record, pair)
        agree = compared["question"]
        differs = [name for name, same in compared.items() if same is False]
        rows.append(f"| {record['id']} | {' | '.join(mark(checks[c]) for c in CHECKS)} "
                    f"| {'PASS' if record['passed'] else 'FAIL'} | {shown(pair['faithful'])} "
                    f"| {shown(pair['answers'])} | {'-' if agree is None else ('yes' if agree else 'no')} |")
        if differs or "error" in (v.verdict for v in pair.values()):
            failed = [c for c in CHECKS if checks[c] is False]
            entries += [
                f"### {record['id']}: {_one_line(record['question'])}",
                "",
                f"- disagrees with the rules on: {', '.join(differs) or 'none'}",
                f"- failed rule checks: {', '.join(failed) or 'none'}",
                *[f"- judge {name}: {shown(v)}. {_one_line(v.reason)}" for name, v in pair.items()],
                "",
            ]
    return "\n".join([
        "# LLM judge against the rule checks",
        "",
        f"Judge model `{judge_model}`, answering model `{run['model']}`, run file `{run_name}`.",
        "",
        "## Agreement",
        "",
        *_count_lines(counts),
        f"- error verdicts: {counts['errors']}",
        "",
        "## Questions",
        "",
        "| id | retrieval | facts | citations | refusal | result | judge faithful | judge answers | agree |",
        "|---|---|---|---|---|---|---|---|---|",
        *rows,
        "",
        "## Disagreements and errors",
        "",
        *(entries or ["None.", ""]),
    ])


def main(argv=None) -> int:
    p = argparse.ArgumentParser(prog="labassist.judge")
    p.add_argument("run", metavar="RUN.run.json")
    p.add_argument("--judge", required=True, help="Ollama model that grades; not the answering model")
    p.add_argument("--out")
    args = p.parse_args(argv)
    path = Path(args.run)
    out = Path(args.out) if args.out else path.with_name(path.name.removesuffix(".run.json") + ".judge.md")

    from langchain_ollama import ChatOllama

    llm = ChatOllama(model=args.judge, temperature=0, seed=7, format=VERDICT_SCHEMA, num_ctx=4096, reasoning=False)
    try:
        run = load_run(path)
    except (OSError, ValueError) as e:
        p.error(str(e))
    if out.is_dir():
        p.error(f"the report path is a directory: {out}")
    if out.exists() and out.samefile(path):
        p.error(f"the report would overwrite the run file: {out}")
    if not out.parent.is_dir():  # found out now, not after every model call
        p.error(f"no directory for the report: {out.parent}")
    try:
        verdicts = judge_run(run, llm, args.judge, source_texts(HERE), installed_digests())
    except ValueError as e:
        p.error(str(e))
    out.write_text(render_report(run, verdicts, args.judge, path.name), encoding="utf-8")
    counts = agreement(run, verdicts)
    print(*_count_lines(counts), sep="\n")
    if counts["errors"]:
        print(f"error verdicts: {counts['errors']}", file=sys.stderr)
    return 1 if counts["errors"] else 0


if __name__ == "__main__":
    sys.exit(main())
