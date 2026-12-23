#!/usr/bin/env bash
# Starts the local Jenkins, runs the job for the project in $1 (default billing), prints one line per stage and the build result.
set -euo pipefail
cd "$(dirname "$0")/.."
PROJECT="${1:-billing}"

PW="$(openssl rand -hex 12 2>/dev/null || echo "$RANDOM$RANDOM$RANDOM")"
export JENKINS_ADMIN_PASSWORD="$PW"
URL=http://127.0.0.1:8088
WORK="$(mktemp -d)"
JAR="$WORK/cookies.txt"
COMPOSE="docker compose -f jenkins/compose.yaml"

cleanup() {
  if [ "${KEEP:-0}" != "1" ]; then
    MSYS_NO_PATHCONV=1 $COMPOSE down -v >/dev/null 2>&1 || true
  else
    echo "KEEP=1: controller left up at $URL (user admin, password $PW)"
  fi
  rm -rf "$WORK"
}
trap cleanup EXIT

MSYS_NO_PATHCONV=1 $COMPOSE up -d --build

echo "waiting for $URL/login"
for _ in $(seq 1 150); do
  curl -sf -o /dev/null "$URL/login" && break
  sleep 2
done
curl -sf -o /dev/null "$URL/login" || { echo "Jenkins did not come up in 300 s" >&2; exit 1; }

AUTH=(-u "admin:$PW" -b "$JAR" -c "$JAR")
CRUMB="$(curl -sf "${AUTH[@]}" "$URL/crumbIssuer/api/json" | node -e 'const d=JSON.parse(require("fs").readFileSync(0,"utf8"));console.log(d.crumbRequestField+":"+d.crumb)')"
curl -sf "${AUTH[@]}" -H "$CRUMB" -X POST -o /dev/null "$URL/job/$PROJECT/buildWithParameters"

echo "waiting for the build"
for _ in $(seq 1 360); do
  building="$(curl -sf "${AUTH[@]}" "$URL/job/$PROJECT/lastBuild/api/json?tree=building" 2>/dev/null | grep -o '"building":[a-z]*' || true)"
  [ "$building" = '"building":false' ] && break
  sleep 5
done

curl -s "${AUTH[@]}" "$URL/job/$PROJECT/lastBuild/wfapi/describe" \
  | node -e 'for(const s of JSON.parse(require("fs").readFileSync(0,"utf8")).stages)console.log("stage "+s.name+" "+s.status+" "+s.durationMillis+"ms")' || true
RESULT="$(curl -sf "${AUTH[@]}" "$URL/job/$PROJECT/lastBuild/api/json?tree=result" | node -e 'console.log(JSON.parse(require("fs").readFileSync(0,"utf8")).result)')"
echo "build $RESULT"
# Test and coverage counts, when the reports were published (read before the controller is removed).
curl -s "${AUTH[@]}" "$URL/job/$PROJECT/lastBuild/testReport/api/json?tree=passCount,failCount,skipCount" | node -e 'try{const d=JSON.parse(require("fs").readFileSync(0,"utf8"));console.log("tests passed "+d.passCount+" failed "+d.failCount+" skipped "+d.skipCount)}catch(e){}' || true
curl -s "${AUTH[@]}" "$URL/job/$PROJECT/lastBuild/coverage/api/json?depth=1" | node -e 'try{const d=JSON.parse(require("fs").readFileSync(0,"utf8"));console.log("line coverage "+d.projectStatistics.line)}catch(e){}' || true
[ "$RESULT" = SUCCESS ]
