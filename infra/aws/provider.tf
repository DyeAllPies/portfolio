provider "aws" {
  region = var.region

  default_tags {
    tags = {
      owner = "lab-aws"
    }
  }
}
