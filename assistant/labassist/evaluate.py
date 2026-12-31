"""Score the assistant on eval/questions.jsonl.

Per question:
  retrieval  every expected source is in the retrieved top k (any one, with any_source)
  facts      each must_contain pattern (regex, case-insensitive) is in the answer
  cited      the answer cites an expected source, and no label it cites is made up
  refusal    an unanswerable question gets the refusal sentence; an answerable one does not
A question passes when every check that applies to it passes.
"""

from __future__ import annotations

import json
import re
from dataclasses import dataclass
from pathlib import Path

from .rag import Answer


@dataclass
class Score:
    id: str
    retrieval: bool | None
    facts: bool | None
    cited: bool | None
    refusal: bool

    @property
    def passed(self) -> bool:
        return all(v is not False for v in (self.retrieval, self.facts, self.cited, self.refusal))


def load_questions(path: Path) -> list[dict]:
    return [json.loads(line) for line in Path(path).read_text(encoding="utf-8").splitlines() if line.strip()]


def score(q: dict, a: Answer) -> Score:
    if q.get("expect_refusal"):
        return Score(q["id"], None, None, None if a.refused else False, a.refused)

    expected = q.get("expected_sources", [])
    hit = (any if q.get("any_source") else all)(s in a.sources for s in expected)
    facts = all(re.search(p, a.text, re.IGNORECASE) for p in q.get("must_contain", []))
    cited = any(s in a.cited for s in expected) and not a.invalid_labels
    return Score(q["id"], hit, facts, cited, not a.refused)


def summarize(scores: list[Score], errors: int = 0) -> dict[str, str]:
    """errors counts the questions that got no answer: none is checked, and none passed."""
    def rate(vals):
        vals = [v for v in vals if v is not None]
        return f"{sum(vals)}/{len(vals)}" if vals else "n/a"
    summary = {
        "retrieval": rate(s.retrieval for s in scores),
        "facts": rate(s.facts for s in scores),
        "citations": rate(s.cited for s in scores),
        "refusal": rate(s.refusal for s in scores),
        "passed": f"{sum(s.passed for s in scores)}/{len(scores)+errors}",
    }
    if errors:
        summary["errors"] = str(errors)
    return summary
