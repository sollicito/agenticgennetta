terraform {
  required_version = ">= 1.6.0"

  required_providers {
    google = {
      source  = "hashicorp/google"
      version = ">= 6.45.0, < 8.0.0"
    }
  }

  # For shared/CI environments, store state remotely in a versioned GCS bucket:
  # backend "gcs" {
  #   bucket = "your-terraform-state-bucket"
  #   prefix = "codegennetta/prod"
  # }
}

provider "google" {
  project = var.project_id
  region  = var.region
}
