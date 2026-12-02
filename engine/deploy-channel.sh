#!/bin/sh
# Deploys engine/channels/lab-oru.xml to the engine's REST API (demo credentials).
# Runs in the engine-init compose service; exits non-zero with the HTTP status on failure.
BASE="${ENGINE_URL:-https://engine:8443}"
CHANNEL="${CHANNEL_XML:-/engine/channels/lab-oru.xml}"
AUTH="admin:admin"

api() { # api METHOD PATH [extra curl args]: prints the HTTP status
  method="$1"; path="$2"; shift 2
  curl -sk -o /tmp/engine-response -w '%{http_code}' -X "$method" -u "$AUTH" \
    -H "X-Requested-With: OpenAPI" "$@" "$BASE$path"
}

echo "waiting for $BASE ..."
i=0
until [ "$(api GET /api/server/version)" = "200" ]; do
  i=$((i + 1))
  if [ "$i" -ge 60 ]; then echo "engine did not answer within 120 s" >&2; exit 1; fi
  sleep 2
done
echo "engine is up: $(cat /tmp/engine-response)"

id=$(sed -n 's:.*<id>\(.*\)</id>.*:\1:p' "$CHANNEL" | head -n 1)
[ -n "$id" ] || { echo "no channel id in $CHANNEL" >&2; exit 1; }

status=$(api POST /api/channels -H "Content-Type: application/xml" --data-binary "@$CHANNEL")
case "$status" in
  2??) ;;
  *)
    # The channel may already exist (a restart of a kept container): update it.
    echo "create returned HTTP $status, trying update" >&2
    status=$(api PUT "/api/channels/$id?override=true" -H "Content-Type: application/xml" --data-binary "@$CHANNEL")
    case "$status" in
      2??) ;;
      *) echo "channel import failed: HTTP $status" >&2; cat /tmp/engine-response >&2; exit 1 ;;
    esac
    ;;
esac
echo "channel $id imported"

status=$(api POST "/api/channels/$id/_deploy")
case "$status" in
  2??) ;;
  *) echo "channel deploy failed: HTTP $status" >&2; cat /tmp/engine-response >&2; exit 1 ;;
esac

# The deploy call answers 204 before the channel starts, and also when the engine then
# rejects the channel: wait for the channel to report STARTED.
i=0
until [ "$(api GET "/api/channels/$id/status")" = "200" ] && grep -q '<state>STARTED</state>' /tmp/engine-response; do
  i=$((i + 1))
  if [ "$i" -ge 30 ]; then echo "channel $id is not STARTED after 60 s" >&2; exit 1; fi
  sleep 2
done
echo "channel $id deployed"
