# CodeGenNetta Terraform Infrastructure (Google Cloud)

This directory defines declarative **Infrastructure as Code (IaC)** using Terraform (`>= 1.6.0`) and the `hashicorp/google` provider to provision CodeGenNetta on **Google Cloud Run (v2, `gen2`)** with least-privilege IAM, Secret Manager secret containers, Artifact Registry lifecycle policies, and native **Identity-Aware Proxy (IAP)**.

## What It Provisions

| File | Resources |
| --- | --- |
| `versions.tf` | Terraform & `hashicorp/google` version constraints, provider setup, and commented GCS remote-state backend |
| `variables.tf` | Typed, validated inputs (region, compute limits, 3-tier model routing defaults, Secret Manager IDs, IAP accessors) |
| `main.tf` | Required GCP APIs (`google_project_service`), Artifact Registry Docker repo with cleanup policies (`keep-recent-versions` = 10, `delete-stale-untagged` > 7d), dedicated runtime service account (`<service>-runner`) with logging/monitoring/trace roles, Secret Manager secret shells + secret-scoped `secretAccessor` IAM bindings, Cloud Run v2 `gen2` service (`8Gi` / `4` vCPU / `1800s` / `/healthz` startup & liveness probes / Secret Manager env refs / 3-tier model routing env vars), and private IAM + native IAP bindings (no `allUsers`) |
| `outputs.tf` | Service name, HTTPS URL, latest ready revision, Artifact Registry URL, runtime SA email, and secret IDs |
| `terraform.tfvars.example` | Placeholder template (real `*.tfvars` and `*.tfstate*` are excluded by `.gitignore`) |

## Usage (New Environment)

1. Copy the example variables file (it is git-ignored) and set `project_id`, `container_image`, and `iap_members`:
   ```bash
   cd infra/terraform
   cp terraform.tfvars.example terraform.tfvars
   ```
2. Build and push the repository root `Dockerfile` to your Artifact Registry repository so `container_image` exists.
3. Initialize and preview the plan:
   ```bash
   terraform init
   terraform plan -out=tfplan
   ```
   *(For shared/CI environments, uncomment the `backend "gcs"` block in `versions.tf` or pass `-backend-config` flags to `terraform init`.)*
4. **Bootstrap secret versions safely (never stored in Terraform or `.tfvars`):**
   - Run `terraform apply -target=google_secret_manager_secret.gemini_api_key` (and `default_connection_string` if `mount_default_connection_string_secret = true`), or set `mount_gemini_api_key_secret = false` on the first apply.
   - Add the secret values out-of-band in **Google Cloud Console → Secret Manager** (or via the `gcloud secrets versions add` CLI) so plaintext credentials never enter Terraform state.
5. Apply the full configuration:
   ```bash
   terraform plan -out=tfplan
   terraform apply tfplan
   ```

## Adopting an Existing Cloud Run Service

If a `codegennetta` service already exists in your project from an earlier source deployment, import it into Terraform state (`terraform import`) before running `terraform apply` so Terraform manages it in place rather than conflicting on creation. For day-to-day code-only rollouts of an existing service, you can continue deploying new container images via `gcloud run deploy` with `--no-allow-unauthenticated` and update `container_image` to keep state aligned.

## CI Validation

The `Terraform Format & Validate` job in `.github/workflows/ci.yml` automatically checks formatting (`terraform fmt -check -recursive -diff`), initializes providers without a backend (`terraform init -backend=false`), and validates the configuration (`terraform validate`) on every push and pull request.
