locals {
  function_name = "${var.name_prefix}-gateway"
}

data "aws_iam_policy_document" "lambda_trust" {
  statement {
    actions = ["sts:AssumeRole"]

    principals {
      type        = "Service"
      identifiers = ["lambda.amazonaws.com"]
    }
  }
}

resource "aws_iam_role" "lambda" {
  name               = "${var.name_prefix}-lambda"
  assume_role_policy = data.aws_iam_policy_document.lambda_trust.json
}

resource "aws_iam_role_policy_attachment" "lambda_logs" {
  role       = aws_iam_role.lambda.name
  policy_arn = "arn:aws:iam::aws:policy/service-role/AWSLambdaBasicExecutionRole"
}

data "aws_iam_policy_document" "lambda_data" {
  statement {
    sid       = "Table"
    actions   = ["dynamodb:PutItem", "dynamodb:GetItem", "dynamodb:Query"]
    resources = [aws_dynamodb_table.results.arn]
  }

  statement {
    sid       = "RawObjects"
    actions   = ["s3:PutObject"]
    resources = ["${aws_s3_bucket.raw.arn}/raw/*"]
  }
}

resource "aws_iam_role_policy" "lambda_data" {
  name   = "${var.name_prefix}-data"
  role   = aws_iam_role.lambda.id
  policy = data.aws_iam_policy_document.lambda_data.json
}

# Created here so that destroy removes it.
resource "aws_cloudwatch_log_group" "lambda" {
  name              = "/aws/lambda/${local.function_name}"
  retention_in_days = var.log_retention_days
}

resource "aws_lambda_function" "gateway" {
  function_name    = local.function_name
  role             = aws_iam_role.lambda.arn
  runtime          = "dotnet10"
  architectures    = [var.lambda_architecture]
  handler          = "LabGateway"
  filename         = var.lambda_zip
  source_code_hash = filebase64sha256(var.lambda_zip)
  memory_size      = 1024
  timeout          = 30

  environment {
    variables = merge(var.lambda_extra_env, {
      Storage__Backend     = "dynamodb"
      Storage__DynamoTable = aws_dynamodb_table.results.name
      Storage__RawBucket   = aws_s3_bucket.raw.bucket
    })
  }

  depends_on = [aws_cloudwatch_log_group.lambda]
}
