"""python -m xray extract | train | report"""

from __future__ import annotations

import argparse
import json
import os
import sys
from pathlib import Path

MODULE_DIR = Path(__file__).resolve().parent.parent


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(prog="xray")
    sub = ap.add_subparsers(dest="cmd", required=True)
    e = sub.add_parser("extract")
    e.add_argument("--zip", required=True)
    e.add_argument("--dest", required=True)
    t = sub.add_parser("train")
    t.add_argument("--data", default=os.environ.get("KERMANY_DIR"))
    t.add_argument("--out", default=str(MODULE_DIR))
    r = sub.add_parser("report")
    r.add_argument("--model", required=True)
    g = r.add_mutually_exclusive_group(required=True)
    g.add_argument("--synthetic")
    g.add_argument("--dicom", nargs="+")
    args = ap.parse_args(argv)

    if args.cmd == "extract":
        from .extract import extract_chest

        counts = extract_chest(args.zip, args.dest)
        print(", ".join(f"{s} {c} {n}" for (s, c), n in sorted(counts.items())))
        return 0

    if args.cmd == "train":
        if not args.data:
            ap.error("--data or KERMANY_DIR is required")
        from .train import run

        m = run(args.data, args.out, weights=os.environ.get("XRAY_BASE_WEIGHTS"))
        t_ = m["test"]
        print(
            f"threshold {m['threshold']:.4f}; test AUC {t_['roc_auc']:.3f}, "
            f"sensitivity {t_['sensitivity']:.3f}, specificity {t_['specificity']:.3f}"
        )
        return 0

    import keras
    import pydicom

    from .report import study_report

    model_dir = Path(args.model)
    metrics = json.loads((model_dir / "metrics.json").read_text())
    size = metrics["config"]["img_size"]
    if args.synthetic:
        sys.path.insert(0, str(MODULE_DIR.parent.parent / "imaging"))
        from synthimaging.generate import ORDERS, build_study

        order = next((o for o in ORDERS if o.accession == args.synthetic), None)
        if order is None:
            ap.error(f"unknown accession {args.synthetic}")
        datasets = build_study(order)
    else:
        datasets = [pydicom.dcmread(f) for f in args.dicom]
    model = keras.models.load_model(model_dir / "model.keras")
    try:
        report = study_report(datasets, model, metrics["threshold"], size)
    except ValueError as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 2
    print(json.dumps(report, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
