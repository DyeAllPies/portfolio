"""Two-arm A/B analysis for the upload form's layout (stdlib only)."""
import argparse
import math
from statistics import NormalDist

N = NormalDist()


def needed_per_arm(p, lift, alpha=0.05, power=0.8):
    """Sessions per arm to detect a relative lift over base rate p."""
    q = p * (1 + lift)
    z = N.inv_cdf(1 - alpha / 2) + N.inv_cdf(power)
    return math.ceil(z * z * (p * (1 - p) + q * (1 - q)) / (q - p) ** 2)


def analyze(na, xa, nb, xb, alpha=0.05, power=0.8, lift=0.2):
    if na <= 0 or nb <= 0 or not 0 <= xa <= na or not 0 <= xb <= nb:
        raise ValueError("need sessions > 0 and 0 <= uploads <= sessions in both arms")
    if lift <= 0:
        raise ValueError("lift must be > 0")
    pa, pb = xa / na, xb / nb
    pool = (xa + xb) / (na + nb)
    se0 = math.sqrt(pool * (1 - pool) * (1 / na + 1 / nb))
    z = (pb - pa) / se0 if se0 else 0.0
    p = math.erfc(abs(z) / math.sqrt(2))
    se = math.sqrt(pa * (1 - pa) / na + pb * (1 - pb) / nb)
    h = N.inv_cdf(1 - alpha / 2) * se
    need = needed_per_arm(pa, lift, alpha, power) if 0 < pa and pa * (1 + lift) < 1 else None
    if need is None:
        verdict = "inconclusive: no baseline rate"
    elif min(na, nb) < need:
        verdict = "inconclusive: too few sessions"
    elif p < alpha:
        verdict = "B differs from A"
    else:
        verdict = "no difference found"
    return dict(rate_a=pa, rate_b=pb, diff=pb - pa, ci=(pb - pa - h, pb - pa + h),
                z=z, p=p, needed=need, verdict=verdict)


def report(r):
    lo, hi = r["ci"]
    return "\n".join([
        f"A {r['rate_a']:.2%}  B {r['rate_b']:.2%}  diff {r['diff']:+.2%} (95% CI {lo:+.2%} to {hi:+.2%})",
        f"z {r['z']:.2f}  p {r['p']:.4f}  sessions needed per arm {r['needed'] if r['needed'] is not None else 'n/a'}",
        f"verdict: {r['verdict']}",
    ])


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--a", nargs=2, type=int, required=True, metavar=("SESSIONS", "UPLOADS"))
    ap.add_argument("--b", nargs=2, type=int, required=True, metavar=("SESSIONS", "UPLOADS"))
    ap.add_argument("--lift", type=float, default=0.2, help="relative lift the plan must detect")
    a = ap.parse_args(argv)
    try:
        print(report(analyze(*a.a, *a.b, lift=a.lift)))
    except ValueError as e:
        ap.error(str(e))


if __name__ == "__main__":
    main()
