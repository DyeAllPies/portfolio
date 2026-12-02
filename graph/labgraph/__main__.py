"""python -m labgraph project [--watch SECONDS] | query shared-abnormal | query trend <patient_id> <loinc>."""

from __future__ import annotations

import argparse
import json
import os
import sys

import httpx
from neo4j import GraphDatabase
from neo4j.exceptions import AuthError, ServiceUnavailable

from labgraph import project, queries


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(prog="labgraph")
    sub = ap.add_subparsers(dest="cmd", required=True)
    pr = sub.add_parser("project", help="project the gateway's patients and results into Neo4j")
    pr.add_argument("--watch", type=float, metavar="SECONDS", help="repeat every SECONDS")
    q = sub.add_parser("query", help="run a read-only query").add_subparsers(dest="name", required=True)
    q.add_parser("shared-abnormal")
    t = q.add_parser("trend")
    t.add_argument("patient_id")
    t.add_argument("loinc")
    args = ap.parse_args(argv)

    driver = GraphDatabase.driver(
        os.environ.get("NEO4J_URI", "bolt://localhost:7687"),
        auth=(os.environ.get("NEO4J_USER", "neo4j"), os.environ.get("NEO4J_PASSWORD", "labgraph-demo")),
    )
    try:
        if args.cmd == "project":
            http = httpx.Client(base_url=os.environ.get("GATEWAY_URL", "http://localhost:8080"), timeout=10)
            project.ensure_schema(driver)
            if args.watch:
                project.watch(http, driver, args.watch)
            else:
                rows = project.project_once(http, driver)
                print(json.dumps(rows, indent=2))
        else:
            if args.name == "shared-abnormal":
                rows = queries.shared_abnormal(driver)
            else:
                rows = queries.trend(driver, args.patient_id, args.loinc)
            print(json.dumps(rows, indent=2))
    except KeyboardInterrupt:
        return 130
    except RuntimeError as e:
        print(e, file=sys.stderr)
        return 1
    except (ServiceUnavailable, AuthError) as e:
        print(f"Neo4j is not reachable ({type(e).__name__}).", file=sys.stderr)
        return 1
    except httpx.HTTPStatusError as e:
        print(f"The gateway answered {e.response.status_code}.", file=sys.stderr)
        return 1
    finally:
        driver.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
