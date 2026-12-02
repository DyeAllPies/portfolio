"""Connect to a running server over streamable HTTP, list the tools and call one.

    python -m labmcp.smoke [URL]        # default http://localhost:8090/mcp

Exits 0 only when the three tools are present and search_patients succeeds.
"""

import asyncio
import json
import sys

from mcp import ClientSession
from mcp.client.streamable_http import streamable_http_client

EXPECTED = {"search_patients", "get_results", "explain_flag"}


async def run(url: str) -> int:
    async with streamable_http_client(url) as (read, write, _):
        async with ClientSession(read, write) as session:
            await session.initialize()
            names = [t.name for t in (await session.list_tools()).tools]
            print("tools:", ", ".join(names))
            missing = EXPECTED - set(names)
            if missing:
                print("missing tools:", ", ".join(sorted(missing)))
                return 1
            res = await session.call_tool("search_patients", {})
            if res.isError:
                print("search_patients failed:", " ".join(getattr(c, "text", "") for c in res.content))
                return 1
            rows = [json.loads(c.text) for c in res.content if getattr(c, "text", None)]
            if len(rows) == 1 and isinstance(rows[0], list):
                rows = rows[0]
            print(f"patients: {len(rows)}")
            return 0


def main() -> None:
    url = sys.argv[1] if len(sys.argv) > 1 else "http://localhost:8090/mcp"
    try:
        code = asyncio.run(run(url))
    except Exception as e:  # connection refused, bad URL, protocol error
        while isinstance(e, BaseExceptionGroup) and e.exceptions:
            e = e.exceptions[0]
        print(f"could not complete the smoke check against {url}: {type(e).__name__}: {e}")
        code = 1
    sys.exit(code)


if __name__ == "__main__":
    main()
