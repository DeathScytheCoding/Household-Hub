# Household Hub

A self-hosted household management app, starting with a small, hardened Docker foundation. The app currently provides a welcome page and liveness/readiness endpoints; product modules are intentionally not part of this initial container milestone.

## Run locally

Requirements: Docker Desktop with the Linux container engine running and Docker Compose v2.

Create a local database password file (keep it private and out of source control):

```powershell
./scripts/Initialize-LocalSecrets.ps1
```

Start the app and PostgreSQL with a loopback-only development port:

```powershell
docker compose -f compose.yaml -f compose.dev.yaml up --build -d
```

Open <http://localhost:8081>. The host port is bound to loopback and can be changed in `compose.dev.yaml`; the final `8080` remains the app's internal container port. Check liveness at `/health/live` and readiness (including the database connection) at `/health/ready`.

Stop the containers with `docker compose -f compose.yaml -f compose.dev.yaml down`. Persistent PostgreSQL data remains in the named `postgres_data` volume. To remove it and all household data, use `docker compose -f compose.yaml -f compose.dev.yaml down -v`.

If the database repeatedly fails during its first start with data-directory ownership errors, the existing volume may have been initialized partially. For this new, empty installation, stop the stack and remove its volumes with `docker compose -f compose.yaml -f compose.dev.yaml down -v`, then start it again. This permanently deletes any data already stored in this stack.

## Reverse proxy deployment

The base Compose file publishes no host ports. Connect the app to the existing reverse proxy's Docker network by setting `PROXY_NETWORK` to its name and `PROXY_NETWORK_EXTERNAL=true`, then deploy with `docker compose up -d --build`. The database remains exclusively on the internal backend network. Terminate HTTPS at the proxy and configure the proxy to forward to `app:8080`.

This is a development foundation, not a public-release security sign-off. Authentication, authorization, TLS/proxy configuration, firewall/egress policy, backup and restore, automated scans, and network isolation testing still need to be completed before public exposure, as called out in `SECURITY-SPEC.md`.
