# A budget notifies; it does not stop spending.
resource "aws_budgets_budget" "zero" {
  count        = var.create_budget ? 1 : 0
  name         = "${var.name_prefix}-budget"
  budget_type  = "COST"
  time_unit    = "MONTHLY"
  limit_amount = var.budget_limit_usd
  limit_unit   = "USD"

  notification {
    comparison_operator        = "GREATER_THAN"
    threshold                  = 100
    threshold_type             = "PERCENTAGE"
    notification_type          = "ACTUAL"
    subscriber_email_addresses = [var.alert_email]
  }
}
