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
