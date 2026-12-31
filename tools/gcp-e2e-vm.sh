#!/usr/bin/env bash
# Runs ON the e2e VM: unpacks the source tarball, starts the compose stack from the
# published images, runs the Playwright suites, and leaves /tmp/e2e-out.tgz.
# Usage: gcp-e2e-vm.sh /tmp/src.tgz   (reads /tmp/e2e.env and /tmp/ghcr-token)
set -uo pipefail

src_tgz="${1:?usage: $0 <source tarball>}"
export DEBIAN_FRONTEND=noninteractive
out=/tmp/e2e-out
mkdir -p "$out" /tmp/src

set -a
# shellcheck disable=SC1091
. /tmp/e2e.env
set +a

tar -xzf "$src_tgz" -C /tmp/src
cd /tmp/src || exit 1

dc() { docker compose -f compose.yaml -f compose.ghcr.yaml "$@"; }

wait_rc=0
web_rc=0
portal_rc=0
angular_rc=0
nextjs_rc=0
setup_rc=0

setup() {
  apt-get update && apt-get install -y docker.io docker-compose-v2 || return 1
  docker login ghcr.io -u "$GHCR_USER" --password-stdin < /tmp/ghcr-token || return 1
  dc pull || return 1
  dc up -d --no-build || return 1
}

setup || setup_rc=$?
rm -f /tmp/ghcr-token

if [ "$setup_rc" -eq 0 ]; then
  for url in http://localhost:8080/health http://localhost:8081/ http://localhost:8082/ http://localhost:8083/api/health http://localhost:8085/; do
    curl -fsS --retry 60 --retry-all-errors --retry-delay 3 "$url" || wait_rc=1
  done

  if [ "$wait_rc" -eq 0 ]; then
    for suite in web portal/e2e angular nextjs; do
      docker run --rm --network host -e CI=1 -v /tmp/src:/work -w "/work/$suite" \
        mcr.microsoft.com/playwright:v1.65.1-noble sh -c "npm ci && npx playwright test"
      rc=$?
      case "$suite" in
        web) web_rc=$rc ;;
        portal/e2e) portal_rc=$rc ;;
        angular) angular_rc=$rc ;;
        nextjs) nextjs_rc=$rc ;;
      esac
    done
  fi
fi

# Collect everything, also after a failed step.
dc logs --no-color > "$out/compose.log" 2>&1
for d in web/playwright-report web/test-results portal/e2e/playwright-report portal/e2e/test-results angular/playwright-report angular/test-results nextjs/playwright-report nextjs/test-results; do
  if [ -d "$d" ]; then
    mkdir -p "$out/$(dirname "$d")"
    cp -r "$d" "$out/$d"
  fi
done
tar -czf /tmp/e2e-out.tgz -C /tmp e2e-out
chmod a+r /tmp/e2e-out.tgz

dc down -v

echo "setup=$setup_rc wait=$wait_rc web=$web_rc portal=$portal_rc angular=$angular_rc nextjs=$nextjs_rc"
if [ "$setup_rc" -ne 0 ] || [ "$wait_rc" -ne 0 ] || [ "$web_rc" -ne 0 ] || [ "$portal_rc" -ne 0 ] || [ "$angular_rc" -ne 0 ] || [ "$nextjs_rc" -ne 0 ]; then
  exit 1
fi
exit 0
