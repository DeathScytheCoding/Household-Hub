# Security Foundation A Verification

Foundation A is partially implemented in this repository. Passing CI establishes only the repository and disposable-container checks below; it does not establish the host-specific deployment conditions.

| Requirement | Evidence or verification | Status |
|---|---|---|
| App and PostgreSQL are separate containers | Compose services and integration workflow | Verified |
| App uses a non-root user | Runtime image `USER app`; container UID check | Verified |
| Database is not publicly exposed or on proxy network | Compose validator and live container inspection | Verified |
| No host networking, privileged mode, Docker socket, or unnecessary capabilities | Compose validator and `scripts/security_check.py`; both containers set no-new-privileges, the app drops all capabilities, and the database keeps only the five its start-up needs | Verified |
| App root filesystem is read-only and resources are limited | Compose validator | Verified |
| Backend network is internal; DB is isolated from proxy network | Compose validator and live inspection | Verified |
| App DB identity is non-superuser and schema-restricted | Role initialization SQL and live PostgreSQL assertions | Verified |
| PostgreSQL image has no unapproved HIGH/CRITICAL findings | CI builds the configured custom PostgreSQL image with a refreshed Debian base and rebuilt `gosu`, then scans that exact image | **Verified — CI green (2026-12-02)** |
| Existing database volume can be upgraded without deletion | `Initialize-DatabaseRoles.ps1`; preserve existing admin secret and volume | Operator must run once per existing volume |
| Encrypted backup can be restored and data/application-role access verified | CI round trip and `scripts/restore_drill.py`, plus operator restore of an off-host encrypted backup | CI round trip and drill verified; **off-host recovery exercise deferred until after MVP; required before public exposure** |
| Reverse proxy provides HTTPS, redirect, restrictive forwarded-header trust, size/time limits, and auth rate limits | Inspect actual reverse-proxy configuration and probe public endpoint | Verified |
| Host firewall blocks unintended LAN access and container egress | Probe from unrelated LAN/container and inspect firewall/egress policy | Verified |
| Network isolation holds from public, LAN, app, and DB vantage points | Run `scripts/security_check.py` on the deployment host and from outside, as described in [Before going public](docs/security/go-live.md) | **Deferred until after MVP; required before public exposure** |
| Database/app storage, backup retention, and recovery keys have protected operational handling | Verify host encryption, off-host archive retention, credential separation, and restore drill | Verified; recovery exercise remains in future verification |

CI was green on the previous Foundation A branch as of 2026-12-02. At operator direction, the off-host backup recovery exercise and full network-isolation matrix are deferred until after MVP and remain required before public exposure. Other Foundation A host checks above are marked verified based on the operator's report. Public exposure also requires the applicable Security Foundations B, C, and D checks from `SECURITY-SPEC.md`.
