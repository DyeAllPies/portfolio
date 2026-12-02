# Offline: the AWS provider is mocked, nothing reaches an account.

mock_provider "aws" {
  mock_data "aws_iam_policy_document" {
    defaults = {
      json = "{\"Version\":\"2012-10-17\",\"Statement\":[]}"
    }
  }
}

variables {
  # any existing file: the plan only hashes it
  lambda_zip = "versions.tf"
}

run "accepts_an_address" {
  command = plan

  variables {
    alert_email = "someone@example.org"
  }
}

run "rejects_empty" {
  command = plan

  variables {
    alert_email = ""
  }

  expect_failures = [var.alert_email]
}

run "rejects_no_at_sign" {
  command = plan

  variables {
    alert_email = "not an email"
  }

  expect_failures = [var.alert_email]
}

run "budget_is_created_by_default" {
  command = plan

  variables {
    alert_email = "someone@example.org"
  }

  assert {
    condition     = length(aws_budgets_budget.zero) == 1
    error_message = "the budget must be created unless create_budget is false"
  }
}

run "budget_can_be_left_out" {
  command = plan

  variables {
    alert_email   = "someone@example.org"
    create_budget = false
  }

  assert {
    condition     = length(aws_budgets_budget.zero) == 0
    error_message = "create_budget = false must leave the budget out"
  }
}

run "api_is_created_by_default" {
  command = plan

  variables {
    alert_email = "someone@example.org"
  }

  assert {
    condition     = length(aws_apigatewayv2_api.gateway) == 1 && length(aws_apigatewayv2_stage.default) == 1
    error_message = "the HTTP API and its stage must be created unless create_api is false"
  }
}

run "api_can_be_left_out" {
  command = plan

  variables {
    alert_email = "someone@example.org"
    create_api  = false
  }

  assert {
    condition     = length(aws_apigatewayv2_api.gateway) == 0 && length(aws_apigatewayv2_stage.default) == 0 && length(aws_apigatewayv2_route.default) == 0 && length(aws_apigatewayv2_integration.lambda) == 0 && length(aws_lambda_permission.api) == 0
    error_message = "create_api = false must leave out the API, its stage, route, integration and invoke permission"
  }
}
