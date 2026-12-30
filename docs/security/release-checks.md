# Security checks for every release

A version may be deployed only from a commit on `main` where the **Security checks** workflow passed. It runs on every pull request, on every change to `main` or `development`, and on the 1st of every month.

A run does not repeat checks that the same content has already passed. When a commit that differs from this one in
nothing but documents (Markdown files and `docs/`) passed the full checks in the last 7 days, only the secret scan
runs, and publishing goes ahead as usual (D-041). The run's summary links the earlier run, which also holds the build
record. The monthly run and a run started by hand always check everything, as does any run where the lookup fails.

## Checks and where they run

This covers the list in section 13 of [SECURITY-SPEC.md](SECURITY-SPEC.md).

| Required check | Where it runs in the workflow |
|---|---|
| Automated application tests | `tests/HouseholdHub.Integration.ps1`, authorization and schedule checks, and `test_*.py` |
| Portainer stack | `tests/PortainerStack.Integration.py` |
| Static analysis | .NET security rules (`-p:SecurityAnalysis=true`) and Semgrep. Any finding fails the build. |
| Dependency vulnerabilities | Trivy scan of the repository |
| Container image vulnerabilities | Trivy scans of the app and database images |
| Secret scanning | Gitleaks over each change, and over the whole history on the 1st of every month. Reviewed test values are in `.gitleaksignore`. |
| Dockerfile linting | Hadolint on both Dockerfiles |
| Compose configuration | `scripts/validate-compose.py` |
| Authorization | `tests/RouteAccess.Integration.py` tries every route as a visitor, another member, and an administrator. It fails when a route is not in its list. |
| Sign-in and sessions | `tests/HouseholdHub.Integration.ps1` |
| Security headers | `tests/HouseholdHub.Integration.ps1` and the OWASP ZAP page scan |
| Running containers | `scripts/security_check.py deployment --development` |
| Parts list and build record | CycloneDX lists for both images, and `build-record.json` with the commit, image ids, and base image digests. Kept for 90 days as the `build-record` artifact. |
| Backup and restore | `tests/BackupRestore.Integration.py`, including the restore drill |

The page scan opens every page while signed in and inspects the responses. Before a release that changes sign-in, access rules, or file handling, also start the workflow by hand with **attack_scan** on. It sends attack requests to the disposable copy. The app's own rate limits refuse many of them, so for a deeper scan, raise the limits in `RequestGuards.cs` on a throwaway copy first.

## A version must not be deployed when

- any check above failed or was skipped;
- a secret was found in the source or an image;
- an image has a critical or high vulnerability that has a fix, unless it is listed under Exceptions;
- `scripts/security_check.py deployment` reports a `FAIL` on the server.

## Exceptions

Write down who approved it, why, and when to look again. An exception without a date does not count.

| Finding | Reason | Approved by | Look again |
|---|---|---|---|
| None | | | |

## Limits

- **Published images are built again after the checks.** The images in the GitHub container registry, and images built on a server, come from the reviewed commit and pinned base images, but they are not the same files that CI scanned. The build record shows what CI built. To scan the server's own images, run `trivy image household-hub-app`.
- **Build records are not signed.** GitHub signs them only for public repositories and Enterprise plans.
- **`main` is not protected by GitHub.** Private repositories need a paid plan for that, so checking that the workflow passed is a manual step.
- **Trivy skips vulnerabilities that have no fix yet.** The build would otherwise fail with nothing to do about it.
