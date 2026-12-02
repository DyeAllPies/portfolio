# Gateway on AWS (Terraform)

The gateway on AWS Lambda behind an API Gateway HTTP API, with DynamoDB for results, S3 for raw messages, and a budget alert. Two Terraform stacks and two workflows.

**Status: written and validated offline (`terraform fmt`, `validate`, `terraform test`, actionlint); never applied: the account is not upgraded; no live URL, no measured cost, no latency figure.** No `plan`, no `apply` and no AWS call has been made, and LocalStack was not used. All data is synthetic. Nothing here is a free-tier guarantee.

## What is built

| Stack | Applied by | Holds |
|---|---|---|
| `infra/aws/bootstrap/` | the owner, once, by hand, with their own credentials, after the account is upgraded | the GitHub OIDC provider, the IAM role `<name_prefix>-deploy`, and the S3 bucket for Terraform state |
| `infra/aws/` | the `aws-deploy` workflow | the Lambda function and its role, the HTTP API, the DynamoDB table, the raw-message bucket, the log group and the budget |

The pipeline cannot create the OIDC provider and the deploy role it signs in with, which is why the bootstrap is a separate stack. Teardown destroys only `infra/aws/`. The bootstrap keeps an OIDC provider, an IAM role and a state bucket, which are free or near free; no price is claimed here.

Every name starts with `name_prefix` (default `labgw`). Every resource of `infra/aws/` is tagged `owner = lab-aws` through the provider's `default_tags`; the bootstrap stack uses `owner = lab-aws-bootstrap`, so the teardown leftover check does not list it.

## How the gateway runs on Lambda

- Runtime `dotnet8` on `arm64`, handler `LabGateway` (the assembly name). The Minimal API is hosted by the AWS Lambda hosting adapter (`AddAWSLambdaHosting`) and receives HTTP API payload format 2.0.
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

## Validate locally

```sh
terraform fmt -check -recursive infra/aws
(cd infra/aws/bootstrap && terraform init -backend=false -input=false && terraform validate)
(cd infra/aws && terraform init -backend=false -input=false && terraform validate)
(cd infra/aws && terraform test)
```

`terraform test` uses a mocked provider (`infra/aws/tests/`) and checks that `alert_email` rejects an empty or malformed address. An empty `AWS_DEPLOY_ROLE_ARN` skips every `aws-deploy` job (the job-level `if`), so the first step does not check it; an empty `AWS_TFSTATE_BUCKET` or `AWS_ALERT_EMAIL` fails that first step. The `aws-validate` workflow runs the same, plus actionlint, on every change under `infra/aws/` or `.github/workflows/aws-*.yml`. It has no AWS step and no `id-token` permission. Each stack's `.terraform.lock.hcl` is committed with the hashes of four platforms.
