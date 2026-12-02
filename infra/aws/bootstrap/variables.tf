variable "region" {
  description = "AWS region for the state bucket."
  type        = string
  default     = "us-east-1"
}

variable "name_prefix" {
  description = "Prefix of every resource name; the deploy role may only manage names that start with it."
  type        = string
  default     = "labgw"
}

variable "github_repository" {
  description = "The repository allowed to assume the deploy role, as owner/repo."
  type        = string
}

variable "github_branch" {
  description = "The branch whose workflow runs may assume the deploy role."
  type        = string
  default     = "main"
}

variable "state_bucket_name" {
  description = "Globally unique name of the S3 bucket that holds the Terraform state of infra/aws."
  type        = string
}
