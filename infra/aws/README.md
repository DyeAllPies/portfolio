# Gateway on AWS (Terraform)

The gateway on AWS Lambda behind an API Gateway HTTP API, with DynamoDB for results, S3 for raw messages, and a budget alert. Two Terraform stacks and two workflows.

**Status: written and validated offline (`terraform fmt`, `validate`, `terraform test`, actionlint), and applied, smoke-tested and destroyed on LocalStack locally (three fresh runs locally on the .NET 8 build; the `localstack` job of `aws-validate` passed on GitHub on 2026-12-02 on the .NET 8 build, run 46950327008, commit `7ed2d36`, and on 2026-12-16 on the .NET 10 build with the `dotnet10` runtime, run 49888941258, commit `f2b923a`); never applied to a real AWS account: the account is not upgraded; no live URL, no measured cost, no latency figure.** No `plan`, no `apply` and no call to AWS has been made; the LocalStack run talks only to an emulator on the runner (see "Run it on LocalStack"). All data is synthetic. Nothing here is a free-tier guarantee.

## What is built

| Stack | Applied by | Holds |
|---|---|---|
| `infra/aws/bootstrap/` | the owner, once, by hand, with their own credentials, after the account is upgraded | the GitHub OIDC provider, the IAM role `<name_prefix>-deploy`, and the S3 bucket for Terraform state |
| `infra/aws/` | the `aws-deploy` workflow | the Lambda function and its role, the HTTP API, the DynamoDB table, the raw-message bucket, the log group and the budget |

The pipeline cannot create the OIDC provider and the deploy role it signs in with, which is why the bootstrap is a separate stack. Teardown destroys only `infra/aws/`. The bootstrap keeps an OIDC provider, an IAM role and a state bucket, which are free or near free; no price is claimed here.

Every name starts with `name_prefix` (default `labgw`). Every resource of `infra/aws/` is tagged `owner = lab-aws` through the provider's `default_tags`; the bootstrap stack uses `owner = lab-aws-bootstrap`, so the teardown leftover check does not list it.

## How the gateway runs on Lambda

- Runtime `dotnet10` on `arm64`, handler `LabGateway` (the assembly name). The Minimal API is hosted by the AWS Lambda hosting adapter (`AddAWSLambdaHosting`) and receives HTTP API payload format 2.0.
- The package is `dotnet publish gateway/src/LabGateway -c Release -r linux-arm64 --self-contained false`, zipped from the publish folder's contents into `gateway/out/lambda.zip`.
- Configuration is by environment variables: `Storage__Backend=dynamodb`, `Storage__DynamoTable`, `Storage__RawBucket`. The table has the hash key `pk` and the range key `sk`, both strings. Raw messages go under the key prefix `raw/` and expire after 30 days.
- The function's role may `PutItem`, `GetItem` and `Query` on that one table, and `PutObject` on `raw/*` of that one bucket, plus the basic logging role. It has no other permission.
- The gRPC and mTLS listeners are not available behind API Gateway; only the HTTP routes are.

## The endpoint is public

The API has no authorizer. The stage throttle (burst 10, 5 requests per second by default) and the fact that all data is synthetic are the safeguards. Do not post real patient data to it.

## One-time owner steps

1. Upgrade the account, then apply the bootstrap with your own credentials:

   ```sh
   cd infra/aws/bootstrap
   terraform init
   terraform apply -var github_repository=<owner>/<repo> -var state_bucket_name=<globally-unique-bucket-name>
   ```

   `github_branch` defaults to `main`: only runs on that branch may assume the role.
2. Copy the two outputs into the repository's Actions variables:

   | Variable | Value |
   |---|---|
   | `AWS_DEPLOY_ROLE_ARN` | output `deploy_role_arn`; while it is empty every `aws-deploy` job is skipped |
   | `AWS_TFSTATE_BUCKET` | output `state_bucket` |
   | `AWS_ALERT_EMAIL` | the address the budget alert goes to |
   | `AWS_REGION` | optional, default `us-east-1` |

   No secret and no access key is stored.
3. Run `aws-deploy` with `plan`, read the plan, then run it with `deploy`. `deploy` publishes and zips the gateway, applies, then posts `gateway/samples/oru_r01_cbc_glucose.hl7` to `/hl7/oru`, checks `/health`, and searches `/fhir/Observation` for the patient in the returned Bundle; the URL and the results go to the job summary.

The deploy role's policy is read from what the stack creates and was never tried against an account, so a missing permission is likely to show on the first run. Lambda, DynamoDB, S3, logs and budget statements are scoped by name prefix. IAM is scoped to the one role the stack creates (`<name_prefix>-lambda`), never to the prefix, so the deploy role holds no permission on itself and cannot rewrite its own policy or trust; `iam:PassRole` is limited to Lambda, and attaching a policy to that role is limited to the basic execution policy. The wildcard resources that remain are those AWS forces: HTTP API ids are generated, so `apigateway` is scoped to `/apis*` rather than a name; `logs:DescribeLogGroups` and `tag:GetResources` take no resource-level scope.

## Teardown

Run `aws-deploy` with `teardown`. It runs `terraform destroy` on `infra/aws/` (the raw bucket has `force_destroy`, so it is emptied), then fails if `terraform state list` prints anything or if the resource tagging API still lists a resource tagged `owner=lab-aws`, three tries 20 seconds apart. The tagging API lists only taggable resource types and can lag behind a delete, so this check is not claimed to be complete. The bootstrap stack stays; remove it by hand with `terraform destroy` in `infra/aws/bootstrap/` (empty the state bucket first).

## Cost guard

`budget_limit_usd` defaults to `0.01`, the smallest limit that AWS's own zero-spend budget template uses; `0` may be rejected, and only a live apply shows whether `0.01` is accepted. The budget emails `alert_email` when actual spend is above the limit. A budget notifies; it does not stop spending.

## Run it on LocalStack

The `localstack` job of `aws-validate` applies `infra/aws/` (not the bootstrap) to a LocalStack container, invokes the gateway function, checks the DynamoDB and S3 writes, destroys the stack and checks that nothing is left. No account, secret or LocalStack auth token is involved; the AWS key is the dummy `test`. Locally, with Docker, `terraform`, the AWS CLI, `jq` and `curl`:

```sh
docker run -d --name localstack -p 127.0.0.1:4566:4566 -v /var/run/docker.sock:/var/run/docker.sock localstack/localstack:4.14.0
dotnet publish gateway/src/LabGateway -c Release -r linux-x64 --self-contained false -o gateway/out/publish
(cd gateway/out/publish && zip -qr ../lambda.zip .)
LAMBDA_ZIP="$PWD/gateway/out/lambda.zip" bash infra/aws/localstack/run.sh
docker rm -f localstack
```

`infra/aws/localstack/run.sh` copies the `.tf` files to a temporary directory, adds an override file there (local state instead of the S3 backend, the provider pointed at LocalStack with the key `test`) and applies with `lambda_architecture=x86_64`, `create_budget=false`, `create_api=false` and `lambda_extra_env` set to the LocalStack endpoints. Nothing tracked changes, so the real deploy is untouched.

What was measured on `localstack/localstack:4.14.0` (the newest tag that starts without an auth token: `2026.3.0`, `2026.4.0`, `2026.10.8`, `2026.11.1` and `2026.11.2` stop at start-up asking for `LOCALSTACK_AUTH_TOKEN`):

- Ran: the Lambda function (`dotnet8` in the runs of 2026-12-02, `dotnet10` since the .NET 10 move) in a container on `x86_64` (the runner is x86_64, hence `lambda_architecture`), DynamoDB, S3 with its public access block, lifecycle and encryption configuration, IAM, CloudWatch Logs and STS. All 10 resources of the stack applied and destroyed. The function reaches DynamoDB and S3 inside LocalStack through `AWS_ENDPOINT_URL` and `AWS_ENDPOINT_URL_S3`: one `POST /hl7/oru` left items in the table and one object under `raw/`, and `GET /fhir/Observation?patient=<id>` found the Observation. The script prints one `ok:` line per check, and the run was repeated on fresh containers.
- Not exercised: API Gateway. `CreateApi` of `apigatewayv2` returns 501 in the community image, so the HTTP API, route, stage and invoke permission are left out (`create_api=false`) and the script invokes the function directly with hand-written payload format 2.0 events for `/health`, `/hl7/oru` and `/fhir/Observation`. The API Terraform is validated and has plan tests only.
- Not exercised: the budget. `CreateBudget` of `budgets` returns 501, so the job passes `create_budget=false`.

LocalStack is an emulator: this proves the Terraform applies and the gateway runs on the Lambda runtime and writes both stores, not that the IAM policies or the deploy role are right, nor how AWS behaves (throttling, the real budget alert, cold-start time).

## Validate locally

```sh
terraform fmt -check -recursive infra/aws
(cd infra/aws/bootstrap && terraform init -backend=false -input=false && terraform validate)
(cd infra/aws && terraform init -backend=false -input=false && terraform validate)
(cd infra/aws && terraform test)
LAMBDA_ZIP=<absolute path of lambda.zip> bash infra/aws/localstack/run.sh   # needs a LocalStack container, see above
```

`terraform test` uses a mocked provider (`infra/aws/tests/`) and checks that `alert_email` rejects an empty or malformed address and that `create_budget` and `create_api` leave their resources out when false and keep them by default. An empty `AWS_DEPLOY_ROLE_ARN` skips every `aws-deploy` job (the job-level `if`), so the first step does not check it; an empty `AWS_TFSTATE_BUCKET` or `AWS_ALERT_EMAIL` fails that first step. The `aws-validate` workflow runs the same, plus actionlint, on every change under `infra/aws/` or `.github/workflows/aws-*.yml`. It has no AWS step and no `id-token` permission. Each stack's `.terraform.lock.hcl` is committed with the hashes of four platforms.
