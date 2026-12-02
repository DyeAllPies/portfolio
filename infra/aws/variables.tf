variable "region" {
  description = "AWS region."
  type        = string
  default     = "us-east-1"
}

variable "name_prefix" {
  description = "Prefix of every resource name; the deploy role is scoped to it."
  type        = string
  default     = "labgw"
}

variable "lambda_zip" {
  description = "Path of the zipped dotnet publish output."
  type        = string
  default     = "../../gateway/out/lambda.zip"
}

variable "alert_email" {
  description = "Address the budget alert is sent to."
  type        = string

  validation {
    condition     = can(regex("^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$", var.alert_email))
    error_message = "alert_email must be an address of the form name@domain.tld."
  }
}

variable "budget_limit_usd" {
  description = "Monthly cost limit in USD; the alert fires when actual spend is above it."
  type        = string
  default     = "0.01"
}

variable "log_retention_days" {
  description = "Days the function logs are kept."
  type        = number
  default     = 7
}

variable "throttle_burst" {
  description = "API stage burst limit (requests)."
  type        = number
  default     = 10
}

variable "throttle_rate" {
  description = "API stage steady rate limit (requests per second)."
  type        = number
  default     = 5
}

variable "lambda_architecture" {
  description = "Lambda instruction set: arm64 (the deploy) or x86_64."
  type        = string
  default     = "arm64"

  validation {
    condition     = contains(["arm64", "x86_64"], var.lambda_architecture)
    error_message = "lambda_architecture must be arm64 or x86_64."
  }
}

variable "lambda_extra_env" {
  description = "Extra environment variables of the function."
  type        = map(string)
  default     = {}
}

variable "create_budget" {
  description = "Create the budget alert. False only where the budgets API is not available."
  type        = bool
  default     = true
}

variable "create_api" {
  description = "Create the HTTP API. False only where the apigatewayv2 API is not available."
  type        = bool
  default     = true
}
