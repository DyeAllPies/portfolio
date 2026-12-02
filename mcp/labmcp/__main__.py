"""Run the server: stdio by default, streamable HTTP at /mcp with --http."""

import argparse

from labmcp.server import build_server


def main() -> None:
    ap = argparse.ArgumentParser(prog="labmcp", description="MCP server over the gateway's FHIR API.")
    ap.add_argument("--http", action="store_true", help="serve streamable HTTP at /mcp instead of stdio")
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--port", type=int, default=8090)
    args = ap.parse_args()
    build_server(host=args.host, port=args.port).run(transport="streamable-http" if args.http else "stdio")


if __name__ == "__main__":
    main()
