output "service_name" {
  description = "Provisioned Cloud Run service name."
  value       = google_cloud_run_v2_service.codegennetta.name
}

output "service_url" {
  description = "Primary HTTPS URL for the Cloud Run service."
  value       = google_cloud_run_v2_service.codegennetta.uri
}

output "latest_ready_revision" {
  description = "Most recent ready Cloud Run revision serving traffic."
  value       = google_cloud_run_v2_service.codegennetta.latest_ready_revision
}

output "artifact_registry_url" {
  description = "Artifact Registry Docker repository base URL."
  value       = "${var.region}-docker.pkg.dev/${var.project_id}/${google_artifact_registry_repository.docker.repository_id}"
}

output "runtime_service_account_email" {
  description = "Dedicated least-privilege service account email used by Cloud Run."
  value       = google_service_account.runtime.email
}

output "gemini_api_key_secret_id" {
  description = "Secret Manager secret ID configured for GEMINI_API_KEY."
  value       = local.gemini_secret_id
}

output "default_connection_string_secret_id" {
  description = "Secret Manager secret ID configured for optional CODEGENNETTA_CONNECTION_STRING."
  value       = local.conn_secret_id
}
