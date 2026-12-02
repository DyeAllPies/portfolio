#!/usr/bin/env bash
# Applies infra/aws to a running LocalStack container, smoke-tests the gateway
# by invoking the function with HTTP API events, checks the DynamoDB and S3 writes, destroys the stack and
# checks that nothing is left. Needs terraform, aws, jq and curl on PATH.
#
#   LAMBDA_ZIP      absolute path of the zipped dotnet publish output (required)
#   LOCALSTACK_URL  default http://localhost:4566
#
# Nothing tracked changes: the Terraform files are copied to a temporary
# directory together with an override file that points the provider at
# LocalStack and the state at a local file.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
url="${LOCALSTACK_URL:-http://localhost:4566}"
: "${LAMBDA_ZIP:?LAMBDA_ZIP must be the absolute path of the lambda zip}"

zip_for_tf="$LAMBDA_ZIP"
if command -v cygpath >/dev/null 2>&1; then
  zip_for_tf="$(cygpath -m "$LAMBDA_ZIP")"
fi

# A dummy key: LocalStack accepts any.
export AWS_ACCESS_KEY_ID=test
export AWS_SECRET_ACCESS_KEY=test
export AWS_DEFAULT_REGION=us-east-1

# The community image has no budgets and no apigatewayv2 API, so the stack leaves
# both out and the function is invoked directly with an HTTP API v2 event.
tfvars=(
  -var "alert_email=localstack@example.org"
  -var "lambda_zip=$zip_for_tf"
  -var "lambda_architecture=x86_64"
  -var "create_budget=false"
  -var "create_api=false"
  -var 'lambda_extra_env={AWS_ENDPOINT_URL="http://localhost.localstack.cloud:4566",AWS_ENDPOINT_URL_S3="http://s3.localhost.localstack.cloud:4566"}'
)

work="$(mktemp -d)"

teardown() {
  status=$?
  trap - EXIT
  cd "$work"
  if [ -f terraform.tfstate ] && [ -n "$(terraform state list 2>/dev/null)" ]; then
    echo "teardown: destroying what is left" >&2
    terraform destroy -input=false -auto-approve "${tfvars[@]}" >&2 || [ "$status" -ne 0 ] || status=1
  fi
  cd /
  rm -rf "$work"
  exit "$status"
}
trap teardown EXIT

ok() { echo "ok: $*"; }
fail() {
  echo "FAIL: $*" >&2
  exit 1
}

# S3 Control puts the account id in front of the host name, so it needs a name
# with a wildcard DNS entry.
s3control_url="${url//localhost:/localhost.localstack.cloud:}"

cp "$repo"/infra/aws/*.tf "$repo/infra/aws/.terraform.lock.hcl" "$work/"
cat >"$work/localstack_override.tf" <<TF
terraform {
  backend "local" {
    path = "terraform.tfstate"
  }
}

provider "aws" {
  region                      = "us-east-1"
  access_key                  = "test"
  secret_key                  = "test"
  skip_credentials_validation = true
  skip_metadata_api_check     = true
  s3_use_path_style           = true

  endpoints {
    budgets        = "$url"
    cloudwatchlogs = "$url"
    dynamodb       = "$url"
    iam            = "$url"
    lambda         = "$url"
    s3             = "$url"
    s3control      = "$s3control_url"
    sts            = "$url"
  }
}
TF

cd "$work"
terraform init -input=false
terraform apply -input=false -auto-approve "${tfvars[@]}"
ok "terraform apply on LocalStack"

function_name="$(terraform output -raw function_name)"
table="$(terraform output -raw table_name)"
bucket="$(terraform output -raw raw_bucket)"
mkdir -p out

# call METHOD PATH QUERY BODYFILE: invokes the function with a payload format 2.0
# event and leaves the response body in out/body.json.
call() {
  local method="$1" path="$2" query="$3" bodyfile="${4:-}" body="" encoded=false
  if [ -n "$bodyfile" ]; then
    body="$(base64 <"$bodyfile" | tr -d '
')"
    encoded=true
  fi
  jq -n --arg method "$method" --arg path "$path" --arg query "$query"     --arg body "$body" --argjson encoded "$encoded" '{
      version: "2.0",
      routeKey: "$default",
      rawPath: $path,
      rawQueryString: $query,
      headers: {"content-type": "x-application/hl7-v2+er7"},
      requestContext: {
        accountId: "000000000000",
        apiId: "localstack",
        stage: "$default",
        requestId: "smoke",
        domainName: "localstack.invalid",
        http: {method: $method, path: $path, protocol: "HTTP/1.1", sourceIp: "127.0.0.1", userAgent: "run.sh"}
      },
      body: $body,
      isBase64Encoded: $encoded
    } | if .body == "" then del(.body) else . end' >out/event.json
  aws --endpoint-url "$url" lambda invoke --function-name "$function_name"     --cli-binary-format raw-in-base64-out --payload fileb://out/event.json     out/response.json >out/invoke.json
  if jq -e '.FunctionError' <out/invoke.json >/dev/null; then
    cat out/response.json >&2
    fail "the function failed on $method $path"
  fi
  jq -e '.statusCode == 200' <out/response.json >/dev/null || {
    cat out/event.json out/response.json >&2
    fail "$method $path did not answer 200"
  }
  jq -r '.body' <out/response.json >out/body.json
}

# The first invocation starts the function container, so it can take a while.
call GET /health "" ""
jq -e '.status == "ok"' <out/body.json >/dev/null || fail "health status is not ok"
ok "invoke GET /health: status ok"

call POST /hl7/oru "" "$repo/gateway/samples/oru_r01_cbc_glucose.hl7"
jq -e '.resourceType == "Bundle" and any(.entry[]; .resource.resourceType == "Observation")'   <out/body.json >/dev/null || fail "POST /hl7/oru did not return a Bundle with an Observation"
ok "invoke POST /hl7/oru: Bundle with an Observation entry"

patient="$(jq -r '[.entry[] | select(.resource.resourceType == "Patient")][0].resource.id' <out/body.json)"
if [ -z "$patient" ] || [ "$patient" = "null" ]; then
  fail "no Patient entry in the posted Bundle"
fi
call GET /fhir/Observation "patient=$patient" ""
jq -e '.total > 0 and .entry[0].resource.resourceType == "Observation"'   <out/body.json >/dev/null || fail "GET /fhir/Observation found nothing"
ok "invoke GET /fhir/Observation?patient=$patient: $(jq '.total' <out/body.json) found"

items="$(aws --endpoint-url "$url" dynamodb scan --table-name "$table" --select COUNT --query Count --output text)"
if [ "$items" -le 0 ]; then
  fail "table $table holds no item"
fi
ok "DynamoDB table $table holds $items item(s)"

keys="$(aws --endpoint-url "$url" s3api list-objects-v2 --bucket "$bucket" --prefix raw/ --query 'length(Contents)' --output text)"
case "$keys" in
  None | "" | 0) fail "bucket $bucket holds no raw/ object" ;;
esac
ok "S3 bucket $bucket holds $keys raw/ object(s)"

terraform destroy -input=false -auto-approve "${tfvars[@]}"
ok "terraform destroy"

if [ -n "$(terraform state list)" ]; then
  fail "terraform state is not empty after destroy"
fi
ok "terraform state list is empty"

tables="$(aws --endpoint-url "$url" dynamodb list-tables --query 'TableNames' --output text)"
case "$tables" in
  *labgw-results*) fail "table labgw-results is still there" ;;
esac
ok "no table named labgw-results"

buckets="$(aws --endpoint-url "$url" s3api list-buckets --query 'Buckets[].Name' --output text)"
case "$buckets" in
  *labgw-raw-*) fail "a bucket labgw-raw-* is still there" ;;
esac
ok "no bucket starting labgw-raw-"
