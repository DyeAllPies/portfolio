output "api_url" {
  description = "Invoke URL of the gateway, without a trailing slash."
  value       = try(trimsuffix(aws_apigatewayv2_stage.default[0].invoke_url, "/"), "")
}

output "table_name" {
  value = aws_dynamodb_table.results.name
}

output "raw_bucket" {
  value = aws_s3_bucket.raw.bucket
}

output "function_name" {
  value = aws_lambda_function.gateway.function_name
}
