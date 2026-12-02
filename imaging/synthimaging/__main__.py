import argparse
import sys

from .seed import seed


def main(argv=None) -> int:
    p = argparse.ArgumentParser(prog="synthimaging", description="Synthetic DICOM seeder (all data is synthetic)")
    sub = p.add_subparsers(dest="cmd", required=True)
    s = sub.add_parser("seed", help="store the synthetic studies in Orthanc and post their orders")
    s.add_argument("--orthanc", required=True, help="Orthanc base URL, e.g. http://localhost:8042")
    s.add_argument("--gateway", help="gateway base URL; when given, each order is posted to /hl7/orm")
    s.add_argument("--wait", type=float, default=60.0, help="seconds to wait for each service (default 60)")
    args = p.parse_args(argv)
    try:
        for accession, study_uid, count in seed(args.orthanc, args.gateway, wait=args.wait):
            print(accession, study_uid, count)
    except Exception as e:  # any failure is reported once, exit code 1
        print(f"error: {e}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
