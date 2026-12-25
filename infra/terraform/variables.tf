variable "project_id" {
  type        = string
  description = "Google Cloud project ID where CodeGenNetta resources are provisioned."
}

variable "region" {
  type        = string
  description = "Google Cloud region for Cloud Run and Artifact Registry."
  default     = "us-central1"
}

variable "service_name" {
  type        = string
  description = "Cloud Run service name (lowercase letters, digits, and hyphens)."
  default     = "codegennetta"

  validation {
    condition     = can(regex("^[a-z]([a-z0-9-]{0,47}[a-z0-9])?$", var.service_name))
    error_message = "service_name must be 1-49 characters, start with a lowercase letter, end with a letter or digit, and contain only lowercase letters, digits, and hyphens."
  }
}

variable "artifact_registry_repo" {
  type        = string
  description = "Artifact Registry Docker repository ID for CodeGenNetta container images."
  default     = "codegennetta"
}

variable "container_image" {
  type        = string
  description = "Full container image URI (including tag or digest) to deploy to Cloud Run."
}

variable "cpu" {
  type        = string
  description = "vCPU limit allocated to each Cloud Run container instance."
  default     = "4"

  validation {
    condition     = contains(["1", "2", "4", "6", "8"], var.cpu)
    error_message = "cpu must be one of: 1, 2, 4, 6, 8."
  }
}

variable "memory" {
  type        = string
  description = "Memory limit allocated to each Cloud Run container instance (e.g., 4Gi, 8Gi)."
  default     = "8Gi"

  validation {
    condition     = can(regex("^[0-9]+(Mi|Gi)$", var.memory))
    error_message = "memory must use Mi or Gi units (for example, 4Gi or 8Gi)."
  }
}

variable "timeout" {
  type        = string
  description = "Maximum request duration for Cloud Run (supports long SSE scaffolding streams)."
  default     = "1800s"
}

variable "min_instance_count" {
  type        = number
  description = "Minimum number of warm Cloud Run instances (0 enables scale-to-zero)."
  default     = 0

  validation {
    condition     = var.min_instance_count >= 0 && floor(var.min_instance_count) == var.min_instance_count
    error_message = "min_instance_count must be a non-negative integer."
  }
}

variable "max_instance_count" {
  type        = number
  description = "Maximum number of Cloud Run instances."
  default     = 3

  validation {
    condition     = var.max_instance_count >= 1 && floor(var.max_instance_count) == var.max_instance_count
    error_message = "max_instance_count must be an integer >= 1."
  }
}

variable "max_instance_request_concurrency" {
  type        = number
  description = "Maximum concurrent HTTP requests per Cloud Run instance."
  default     = 4
}

variable "max_concurrent_runs" {
  type        = number
  description = "Maximum concurrent migration runs per container (CODEGENNETTA_MAX_CONCURRENT_RUNS)."
  default     = 1

  validation {
    condition     = var.max_concurrent_runs >= 1 && var.max_concurrent_runs <= 4
    error_message = "max_concurrent_runs must be between 1 and 4."
  }
}

variable "enable_model_routing" {
  type        = bool
  description = "Enable dynamic 3-tier complexity-based model routing (Fast / Balanced / Reasoning)."
  default     = true
}

variable "gemini_fast_model" {
  type        = string
  description = "Fast-tier Gemini model (scaffolding, compaction, reflection, routine execution)."
  default     = "gemini-2.5-flash-lite"
}

variable "gemini_model" {
  type        = string
  description = "Balanced-tier Gemini model (schema analysis, test auditing, fallback)."
  default     = "gemini-2.5-flash"
}

variable "gemini_reasoning_model" {
  type        = string
  description = "Reasoning-tier Gemini model (planning, build repair, failure escalation)."
  default     = "gemini-2.5-pro"
}

variable "enable_apis" {
  type        = bool
  description = "Enable required Google Cloud APIs in the target project."
  default     = true
}

variable "create_secret_shells" {
  type        = bool
  description = "Create Secret Manager secret containers (secret values are populated out-of-band, never in Terraform)."
  default     = true
}

variable "gemini_api_key_secret_id" {
  type        = string
  description = "Secret Manager secret ID holding GEMINI_API_KEY."
  default     = "codegennetta-gemini-api-key"
}

variable "mount_gemini_api_key_secret" {
  type        = bool
  description = "Mount GEMINI_API_KEY from Secret Manager (set true once a secret version exists)."
  default     = true
}

variable "default_connection_string_secret_id" {
  type        = string
  description = "Optional Secret Manager secret ID holding CODEGENNETTA_CONNECTION_STRING for a shared demo DB."
  default     = "codegennetta-connection-string"
}

variable "mount_default_connection_string_secret" {
  type        = bool
  description = "Mount CODEGENNETTA_CONNECTION_STRING from Secret Manager (opt-in once a secret version exists)."
  default     = false
}

variable "mcp_allow_mutations" {
  type        = bool
  description = "Allow mutating/destructive tools over POST /mcp (false keeps HTTP MCP read-only)."
  default     = false
}

variable "otlp_endpoint" {
  type        = string
  description = "Optional OpenTelemetry OTLP exporter endpoint (leave blank for local JSONL traces only)."
  default     = ""
}

variable "enable_iap" {
  type        = bool
  description = "Enable native Identity-Aware Proxy (IAP) on the Cloud Run service."
  default     = true
}

variable "iap_members" {
  type        = list(string)
  description = "IAM principals granted roles/iap.httpsResourceAccessor when enable_iap is true (e.g., user:you@example.com)."
  default     = []
}

variable "invoker_members" {
  type        = list(string)
  description = "Optional IAM principals granted roles/run.invoker directly (never grant allUsers unless intentionally public)."
  default     = []
}

variable "deletion_protection" {
  type        = bool
  description = "Prevent accidental deletion of the Cloud Run service via Terraform."
  default     = false
}

variable "labels" {
  type        = map(string)
  description = "Labels applied to provisioned Google Cloud resources."
  default = {
    app        = "codegennetta"
    managed-by = "terraform"
  }
}
