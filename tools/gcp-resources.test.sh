#!/usr/bin/env bash
# Tests tools/gcp-resources.sh against a stub gcloud; no real gcloud is ever reached.
set -uo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
script="$here/gcp-resources.sh"
work="$(mktemp -d "${TMPDIR:-/tmp}/gcp-resources-test.XXXXXX")"
work="$(cygpath -u "$work" 2>/dev/null || echo "$work")"
trap 'rm -rf "$work"' EXIT
calls="$work/calls"
printf '%s\n' 'lab-e2e-1 us-central1-a' > "$work/vm.txt"
printf '%s\n' 'lab-gateway us-central1' > "$work/run.txt"

cat > "$work/gcloud" <<'STUB'
#!/usr/bin/env bash
d="$(dirname "${BASH_SOURCE[0]}")"
if [ "${1:-}" = "--version" ]; then echo STUB-GCLOUD; exit 0; fi
echo "$*" >> "$d/calls"
if [ "$3" = list ]; then
  if [ -e "$d/fail" ]; then echo "ERROR: auth expired" >&2; exit 1; fi
  if [ -e "$d/fail-once" ]; then rm -f "$d/fail-once"; echo "ERROR: quota" >&2; exit 1; fi
  if [ "$1" = run ] && [ -e "$d/fail-run" ]; then echo "ERROR: run api" >&2; exit 1; fi
  if [ "$1" = run ] && [ -e "$d/fail-run-after-delete" ] && grep -q ' delete ' "$d/calls"; then echo "ERROR: run api" >&2; exit 1; fi
  if [ -e "$d/fail-after-delete" ] && grep -q ' delete ' "$d/calls"; then echo "ERROR: denied" >&2; exit 1; fi
fi
case "$1 $2 $3" in
  "compute instances list") cat "$d/vm.txt" ;;
  "run services list") cat "$d/run.txt" ;;
esac
exit 0
STUB
chmod +x "$work/gcloud"
export PATH="$work:$PATH"

[ "$(gcloud --version)" = "STUB-GCLOUD" ] || { echo "stub gcloud is not first on PATH; aborting" >&2; exit 1; }

failed=0
out=""; rc=0
reset() { : > "$calls"; }
run() { reset; out="$(bash "$script" "$@" 2>&1)"; rc=$?; }
check() { # check <name> <condition exit status>
  if [ "$2" -eq 0 ]; then echo "ok $1"; else echo "FAIL $1"; failed=1; fi
}
has() { grep -qF -- "$1" <<< "$2"; }

base=(--project lab-proj --owner lab-e2e)

run list "${base[@]}"
{ [ $rc -eq 0 ] && has "vm lab-e2e-1 us-central1-a" "$out" && has "run lab-gateway us-central1" "$out"; }
check list-both $?

run list "${base[@]}" --expect-none
[ $rc -eq 3 ]; check expect-none-found $?

: > "$work/vm.txt"; : > "$work/run.txt"
run list "${base[@]}" --expect-none
{ [ $rc -eq 0 ] && [ "$out" = none ]; }; check expect-none-empty $?
printf '%s\n' 'lab-e2e-1 us-central1-a' > "$work/vm.txt"
printf '%s\n' 'lab-gateway us-central1' > "$work/run.txt"

run delete "${base[@]}"
{ [ $rc -eq 0 ] && has "would run:" "$out" && ! grep -q ' delete ' "$calls"; }
check delete-dry $?

run delete "${base[@]}" --yes
vmdel="$(grep 'instances delete' "$calls")"
rundel="$(grep 'services delete' "$calls")"
{ has "--zone us-central1-a" "$vmdel" && has "--quiet" "$vmdel" \
  && has "--region us-central1" "$rundel" && has "--quiet" "$rundel"; }
check delete-yes $?

run list --owner lab-e2e
[ $rc -eq 2 ]; check missing-project $?

run list --project lab-proj --owner 'x" OR labels.owner:"y'
{ [ $rc -eq 2 ] && [ ! -s "$calls" ]; }; check bad-owner $?

touch "$work/fail"
run list "${base[@]}" --expect-none
{ [ $rc -eq 4 ] && ! grep -qx none <<< "$out"; }; check list-gcloud-error $?
rm -f "$work/fail"

touch "$work/fail-once"
run delete "${base[@]}" --yes
{ [ $rc -eq 4 ] && ! grep -qx none <<< "$out" && ! grep -q ' delete ' "$calls"; }
check delete-gcloud-error $?
rm -f "$work/fail-once"

touch "$work/fail-after-delete"
run delete "${base[@]}" --yes
{ [ $rc -eq 4 ] && ! grep -qx none <<< "$out" && grep -q ' delete ' "$calls"; }
check delete-relist-error $?
rm -f "$work/fail-after-delete"

touch "$work/fail-run"
run list "${base[@]}" --expect-none
{ [ $rc -eq 4 ] && ! grep -qx none <<< "$out"; }; check run-list-error $?
rm -f "$work/fail-run"

touch "$work/fail-run-after-delete"
run delete "${base[@]}" --yes
{ [ $rc -eq 4 ] && ! grep -qx none <<< "$out" && grep -q ' delete ' "$calls"; }
check run-relist-error $?
rm -f "$work/fail-run-after-delete"

run list "${base[@]}"
grep -qF 'metadata.labels."cloud.googleapis.com/location"' "$calls"; check run-region-label $?

exit $failed
