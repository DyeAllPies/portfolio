"""The chat model behind the assistant: a local one (Ollama) or the Claude API.

Both are built here, each with a UsageLog that keeps the token counts of every
model call, and usage_line() turns those into the line a run reports. Cost is
worked out per call from the price table below. Embeddings run locally with
Ollama on both backends and are not counted.
"""

from __future__ import annotations

from dataclasses import dataclass

import anthropic
from langchain_anthropic import ChatAnthropic
from langchain_core.callbacks import BaseCallbackHandler
from langchain_core.language_models import BaseChatModel
from langchain_ollama import ChatOllama

DEFAULT_MODELS = {"ollama": "llama3.2:3b", "claude": "claude-opus-5-6"}
MAX_TOKENS = 16000
EFFORT = "medium"

# USD per million tokens: (input, 5-minute cache write, cache read, output).
PRICES = {
    "claude-opus-5-6": (4.0, 5.0, 0.20, 20.0),
    "claude-sonnet-5-6": (2.0, 2.50, 0.10, 10.0),
    "claude-haiku-5-5": (0.10, 0.125, 0.01, 0.50),
}
# A price that holds only for a call whose prompt is at most this many tokens.
PROMPT_LIMITS = {"claude-haiku-5-5": 100_000}
PRICE_SOURCE = "https://platform.claude.com/docs/en/about-claude/pricing"
PRICE_DATE = "2026-12-29"

NO_CREDENTIALS = ("No usable Claude API credentials: set ANTHROPIC_API_KEY, "
                  "or sign in with `ant auth login`.")


class UsageLog(BaseCallbackHandler):
    """The usage_metadata of every model call, including one whose answer is then rejected."""

    def __init__(self):
        self.calls: list[dict] = []

    def on_llm_end(self, response, **kwargs) -> None:
        for generations in response.generations:
            for generation in generations:
                usage = getattr(getattr(generation, "message", None), "usage_metadata", None)
                if usage:
                    self.calls.append(usage)


@dataclass
class Chat:
    llm: BaseChatModel
    log: UsageLog
    repair_binding: dict | None = None   # how the agent's repair turn binds the tools, if at all


def make_chat(backend: str, model: str, timeout: float = 120, max_retries: int = 2) -> Chat:
    log = UsageLog()
    if backend == "ollama":
        return Chat(ChatOllama(model=model, temperature=0, seed=7, callbacks=[log]), log)

    # The SDK clients are built here because ChatAnthropic on its own passes an empty
    # api_key, which stops the SDK looking up an `ant auth login` profile. It also
    # means the timeout and the retries belong on these clients.
    try:
        client = anthropic.Anthropic(timeout=timeout, max_retries=max_retries)
        async_client = anthropic.AsyncAnthropic(timeout=timeout, max_retries=max_retries)
    except anthropic.AnthropicError:
        raise SystemExit(NO_CREDENTIALS) from None
    if client.api_key is None and client.auth_token is None and client.credentials is None:
        raise SystemExit(NO_CREDENTIALS)
    llm = ChatAnthropic(model=model, max_tokens=MAX_TOKENS, effort=EFFORT, client=client,
                        async_client=async_client, callbacks=[log])
    # A dict: the string "none" would be read as the name of a tool.
    return Chat(llm, log, {"tool_choice": {"type": "none"}})


def token_counts(usage: dict) -> tuple[int, int, int, int]:
    """(input, cache read, cache write, output); input includes the cached tokens."""
    details = usage.get("input_token_details") or {}
    read = details.get("cache_read") or 0
    write = sum(details.get(k) or 0 for k in
                ("cache_creation", "ephemeral_5m_input_tokens", "ephemeral_1h_input_tokens"))
    return usage.get("input_tokens", 0), read, write, usage.get("output_tokens", 0)


def call_cost(model: str, usage: dict) -> float | None:
    """One call's cost in USD, or None where the table has no price for it."""
    input, read, write, output = token_counts(usage)
    if model not in PRICES or input > PROMPT_LIMITS.get(model, input):
        return None
    input_price, write_price, read_price, output_price = PRICES[model]
    uncached = input - read - write
    return (uncached * input_price + write * write_price + read * read_price + output * output_price) / 1e6


def usage_line(backend: str, model: str, calls: list[dict]) -> str:
    input, read, write, output = (sum(c) for c in zip((0, 0, 0, 0), *map(token_counts, calls)))
    line = (f"Usage: {input} input tokens (cache read {read}, cache write {write}), "
            f"{output} output tokens, {len(calls)} model calls")
    if backend == "ollama":
        return f"{line}; run locally, no API cost."
    costs = [call_cost(model, c) for c in calls]
    if model not in PRICES or None in costs:
        return f"{line}; cost not priced."
    input_price, write_price, read_price, output_price = PRICES[model]
    return (f"{line}; cost ${sum(costs):.4f} (per million tokens: input ${input_price:g}, "
            f"cache write ${write_price:g}, cache read ${read_price:g}, output ${output_price:g}; "
            f"{PRICE_SOURCE}, {PRICE_DATE}).")
