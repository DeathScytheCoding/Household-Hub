# Security Foundation A Verification

Foundation A is partially implemented in this repository. Passing CI establishes only the repository and disposable-container checks below; it does not establish the host-specific deployment conditions.

| Requirement | Evidence or verification | Status |
|---|---|---|
| App and PostgreSQL are separate containers | Compose services and integration workflow | Automated in CI |
| App uses a non-root user | Runtime image `USER app`; container UID check | Automated in CI |
| Database is not publicly exposed or on proxy network | Compose validator and live container inspection | Automated in CI |
| No host networking, privileged mode, Docker socket, or unnecessary app capabilities | Compose configuration review; app drops all capabilities and sets no-new-privileges | Repository configuration |
| App root filesystem is read-only and resources are limited | Compose validator | Automated in CI |
| Backend network is internal; DB is isolated from proxy network | Compose validator and live inspection | Automated in CI |
| App DB identity is non-superuser and schema-restricted | Role initialization SQL and live PostgreSQL assertions | Automated in CI |
| Existing database volume can be upgraded without deletion | `Initialize-DatabaseRoles.ps1`; preserve existing admin secret and volume | Operator must run once per existing volume |
| Encrypted backup can be restored and data/application-role access verified | Disposable CI backup/restore round trip; operator recovery drill documented | Automated in CI; repeat against off-host backup before production |
| Reverse proxy provides HTTPS, redirect, restrictive forwarded-header trust, size/time limits, and auth rate limits | Inspect actual reverse-proxy configuration and probe public endpoint | **Not verified; operator action required** |
| Host firewall blocks unintended LAN access and container egress | Probe from unrelated LAN/container and inspect firewall/egress policy | **Not verified; operator action required** |
| Network isolation holds from public, LAN, app, and DB vantage points | Run the Security Spec network test matrix on the deployment host | **Not verified; operator action required** |
| Database/app storage, backup retention, and recovery keys have protected operational handling | Verify host encryption, off-host archive retention, credential separation, and restore drill | **Not verified; operator action required** |

Do not treat Foundation A as complete for a specific deployment until every operator action has evidence recorded. Public exposure also requires Security Foundations B, C, and D from `SECURITY-SPEC.md`.
