locals {
  required_apis = var.enable_apis ? toset([
    "artifactregistry.googleapis.com",
    "cloudbuild.googleapis.com",
    "iam.googleapis.com",
    "iap.googleapis.com",
    "logging.googleapis.com",
    "monitoring.googleapis.com",
    "run.googleapis.com",
    "secretmanager.googleapis.com",
  ]) : toset([])

  runtime_telemetry_roles = toset([
    "roles/cloudtrace.agent",
    "roles/logging.logWriter",
    "roles/monitoring.metricWriter",
  ])

  gemini_secret_id = var.create_secret_shells ? google_secret_manager_secret.gemini_api_key[0].secret_id : var.gemini_api_key_secret_id
  conn_secret_id   = var.create_secret_shells ? google_secret_manager_secret.default_connection_string[0].secret_id : var.default_connection_string_secret_id
}

data "google_project" "current" {
  project_id = var.project_id
}

resource "google_project_service" "required" {
  for_each = local.required_apis

  project                    = var.project_id
  service                    = each.value
  disable_dependent_services = false
  disable_on_destroy         = false
}

resource "google_artifact_registry_repository" "docker" {
  project                = var.project_id
  location               = var.region
  repository_id          = var.artifact_registry_repo
  description            = "Container images for CodeGenNetta (.NET 8 migration agent and MCP server)."
  format                 = "DOCKER"
  labels                 = var.labels
  cleanup_policy_dry_run = false

  cleanup_policies {
    id     = "delete-stale-untagged"
    action = "DELETE"
    condition {
      tag_state  = "UNTAGGED"
      older_than = "604800s"
    }
  }

  cleanup_policies {
    id     = "keep-recent-versions"
    action = "KEEP"
    most_recent_versions {
      keep_count = 10
    }
  }

  depends_on = [google_project_service.required]
}

resource "google_service_account" "runtime" {
  project      = var.project_id
  account_id   = "${substr(var.service_name, 0, 23)}-runner"
  display_name = "CodeGenNetta Cloud Run Runtime"
  description  = "Dedicated least-privilege runtime identity for the ${var.service_name} Cloud Run service."

  depends_on = [google_project_service.required]
}

resource "google_project_iam_member" "runtime_telemetry" {
  for_each = local.runtime_telemetry_roles

  project = var.project_id
  role    = each.value
  member  = "serviceAccount:${google_service_account.runtime.email}"
}

# Secret containers only — secret versions/values are added out-of-band so credentials never enter Terraform state.
resource "google_secret_manager_secret" "gemini_api_key" {
  count = var.create_secret_shells ? 1 : 0

  project   = var.project_id
  secret_id = var.gemini_api_key_secret_id
  labels    = var.labels

  replication {
    auto {}
  }

  depends_on = [google_project_service.required]
}

resource "google_secret_manager_secret" "default_connection_string" {
  count = var.create_secret_shells ? 1 : 0

  project   = var.project_id
  secret_id = var.default_connection_string_secret_id
  labels    = var.labels

  replication {
    auto {}
  }

  depends_on = [google_project_service.required]
}

resource "google_secret_manager_secret_iam_member" "gemini_accessor" {
  count = var.mount_gemini_api_key_secret ? 1 : 0

  project   = var.project_id
  secret_id = local.gemini_secret_id
  role      = "roles/secretmanager.secretAccessor"
  member    = "serviceAccount:${google_service_account.runtime.email}"

  depends_on = [google_secret_manager_secret.gemini_api_key]
}

resource "google_secret_manager_secret_iam_member" "connection_string_accessor" {
  count = var.mount_default_connection_string_secret ? 1 : 0

  project   = var.project_id
  secret_id = local.conn_secret_id
  role      = "roles/secretmanager.secretAccessor"
  member    = "serviceAccount:${google_service_account.runtime.email}"

  depends_on = [google_secret_manager_secret.default_connection_string]
}

resource "google_cloud_run_v2_service" "codegennetta" {
  project             = var.project_id
  name                = var.service_name
  location            = var.region
  description         = "CodeGenNetta autonomous .NET 8 SQL Server migration agent, web dashboard, and MCP server."
  ingress             = "INGRESS_TRAFFIC_ALL"
  iap_enabled         = var.enable_iap
  deletion_protection = var.deletion_protection
  labels              = var.labels

  template {
    service_account                  = google_service_account.runtime.email
    execution_environment            = "EXECUTION_ENVIRONMENT_GEN2"
    timeout                          = var.timeout
    max_instance_request_concurrency = var.max_instance_request_concurrency
    labels                           = var.labels

    scaling {
      min_instance_count = var.min_instance_count
      max_instance_count = var.max_instance_count
    }

    containers {
      name  = var.service_name
      image = var.container_image

      ports {
        name           = "http1"
        container_port = 8080
      }

      resources {
        limits = {
          cpu    = var.cpu
          memory = var.memory
        }
        cpu_idle          = true
        startup_cpu_boost = false
      }

      env {
        name  = "CODEGENNETTA_CodeGenNetta__StateDirectory"
        value = "/tmp/.codegennetta"
      }

      env {
        name  = "CODEGENNETTA_CodeGenNetta__EnableModelRouting"
        value = tostring(var.enable_model_routing)
      }

      env {
        name  = "CODEGENNETTA_CodeGenNetta__GeminiFastModel"
        value = var.gemini_fast_model
      }

      env {
        name  = "CODEGENNETTA_CodeGenNetta__GeminiModel"
        value = var.gemini_model
      }

      env {
        name  = "CODEGENNETTA_CodeGenNetta__GeminiReasoningModel"
        value = var.gemini_reasoning_model
      }

      env {
        name  = "CODEGENNETTA_MCP_ALLOW_MUTATIONS"
        value = tostring(var.mcp_allow_mutations)
      }

      env {
        name  = "CODEGENNETTA_MAX_CONCURRENT_RUNS"
        value = tostring(var.max_concurrent_runs)
      }

      dynamic "env" {
        for_each = var.otlp_endpoint != "" ? [var.otlp_endpoint] : []
        content {
          name  = "OTEL_EXPORTER_OTLP_ENDPOINT"
          value = env.value
        }
      }

      dynamic "env" {
        for_each = var.mount_gemini_api_key_secret ? [1] : []
        content {
          name = "GEMINI_API_KEY"
          value_source {
            secret_key_ref {
              secret  = local.gemini_secret_id
              version = "latest"
            }
          }
        }
      }

      dynamic "env" {
        for_each = var.mount_default_connection_string_secret ? [1] : []
        content {
          name = "CODEGENNETTA_CONNECTION_STRING"
          value_source {
            secret_key_ref {
              secret  = local.conn_secret_id
              version = "latest"
            }
          }
        }
      }

      startup_probe {
        initial_delay_seconds = 5
        timeout_seconds       = 3
        period_seconds        = 5
        failure_threshold     = 12
        http_get {
          path = "/healthz"
          port = 8080
        }
      }

      liveness_probe {
        initial_delay_seconds = 15
        timeout_seconds       = 3
        period_seconds        = 30
        failure_threshold     = 3
        http_get {
          path = "/healthz"
          port = 8080
        }
      }
    }
  }

  traffic {
    type    = "TRAFFIC_TARGET_ALLOCATION_TYPE_LATEST"
    percent = 100
  }

  depends_on = [
    google_project_service.required,
    google_artifact_registry_repository.docker,
    google_project_iam_member.runtime_telemetry,
    google_secret_manager_secret_iam_member.gemini_accessor,
    google_secret_manager_secret_iam_member.connection_string_accessor,
  ]
}

resource "google_cloud_run_v2_service_iam_member" "iap_invoker" {
  count = var.enable_iap ? 1 : 0

  project  = google_cloud_run_v2_service.codegennetta.project
  location = google_cloud_run_v2_service.codegennetta.location
  name     = google_cloud_run_v2_service.codegennetta.name
  role     = "roles/run.invoker"
  member   = "serviceAccount:service-${data.google_project.current.number}@gcp-sa-iap.iam.gserviceaccount.com"
}

resource "google_cloud_run_v2_service_iam_member" "direct_invokers" {
  for_each = toset(var.invoker_members)

  project  = google_cloud_run_v2_service.codegennetta.project
  location = google_cloud_run_v2_service.codegennetta.location
  name     = google_cloud_run_v2_service.codegennetta.name
  role     = "roles/run.invoker"
  member   = each.value
}

resource "google_iap_web_cloud_run_service_iam_member" "accessors" {
  for_each = var.enable_iap ? toset(var.iap_members) : toset([])

  project                = google_cloud_run_v2_service.codegennetta.project
  location               = google_cloud_run_v2_service.codegennetta.location
  cloud_run_service_name = google_cloud_run_v2_service.codegennetta.name
  role                   = "roles/iap.httpsResourceAccessor"
  member                 = each.value
}
