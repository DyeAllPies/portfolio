#!/usr/bin/env bash
# Lists, and optionally deletes, the Google Cloud resources carrying one owner label:
# Compute Engine instances and Cloud Run services. Only a label filter selects what
# it touches; it never matches on a name.
# Usage: tools/gcp-resources.sh <list|delete> --project <id> --owner <label value>
#        [--region <r>] [--yes] [--expect-none]
# Exit: 0 ok, 2 usage, 3 resources found (--expect-none) or left after a delete,
#       4 a gcloud listing failed.
set -euo pipefail

usage() {
  echo "usage: $0 <list|delete> --project <id> --owner <label value> [--region <r>] [--yes] [--expect-none]" >&2
  exit 2
}

[ $# -ge 1 ] || usage
cmd="$1"; shift
case "$cmd" in list|delete) ;; *) usage ;; esac

project=""; owner=""; region=""; yes=0; expect_none=0
while [ $# -gt 0 ]; do
  case "$1" in
    --project) [ $# -ge 2 ] || usage; project="$2"; shift 2 ;;
    --owner) [ $# -ge 2 ] || usage; owner="$2"; shift 2 ;;
    --region) [ $# -ge 2 ] || usage; region="$2"; shift 2 ;;
    --yes) yes=1; shift ;;
    --expect-none) expect_none=1; shift ;;
    *) usage ;;
  esac
done

[ -n "$project" ] || usage
[ -n "$owner" ] || usage
[[ "$project" =~ ^[a-z0-9-]*$ ]] || usage
[[ "$owner" =~ ^[a-z0-9-]*$ ]] || usage

# Prints "vm <name> <zone>" and "run <name> <region>" lines, one per labelled resource.
# A failing gcloud call exits 4, so an error is never read as "nothing left".
list_resources() {
  local name where vms runs
  vms="$(gcloud compute instances list --project "$project"     --filter="labels.owner=$owner" --format="value(name,zone.basename())")" || exit 4
  local region_args=()
  [ -z "$region" ] || region_args=(--region "$region")
  runs="$(gcloud run services list --project "$project" "${region_args[@]}"     --filter="metadata.labels.owner=$owner"     --format='value(metadata.name,metadata.labels."cloud.googleapis.com/location")')" || exit 4
  while read -r name where; do
    [ -n "$name" ] && echo "vm $name $where"
  done <<< "$vms"
  while read -r name where; do
    [ -n "$name" ] && echo "run $name $where"
  done <<< "$runs"
  return 0
}

# print_list <found>: prints the lines or "none"; returns 1 when anything was listed.
print_list() {
  if [ -z "$1" ]; then
    echo none
    return 0
  fi
  echo "$1"
  return 1
}

if [ "$cmd" = list ]; then
  found="$(list_resources)" || exit 4
  if print_list "$found"; then exit 0; fi
  [ "$expect_none" = 1 ] && exit 3
  exit 0
fi

# delete
found="$(list_resources)" || exit 4
while read -r kind name where; do
  [ -n "$kind" ] || continue
  if [ "$kind" = vm ]; then
    del=(gcloud compute instances delete "$name" --project "$project" --zone "$where" --quiet)
  else
    del=(gcloud run services delete "$name" --project "$project" --region "$where" --quiet)
  fi
  if [ "$yes" = 1 ]; then
    "${del[@]}"
  else
    echo "would run: ${del[*]}"
  fi
done <<< "$found"

[ "$yes" = 1 ] || exit 0
found="$(list_resources)" || exit 4
if print_list "$found"; then exit 0; fi
exit 3
