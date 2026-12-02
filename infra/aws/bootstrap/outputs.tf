output "deploy_role_arn" {
  description = "Value for the repository variable AWS_DEPLOY_ROLE_ARN."
  value       = aws_iam_role.deploy.arn
}

output "state_bucket" {
  description = "Value for the repository variable AWS_TFSTATE_BUCKET."
  value       = aws_s3_bucket.state.bucket
}
