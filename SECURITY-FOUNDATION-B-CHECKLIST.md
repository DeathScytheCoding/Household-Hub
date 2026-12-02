# Security Foundation B — Authentication and Session Checklist

This checklist records the completed authentication/session sprint for MVP scope. MFA is deferred as a possible future feature. Host-specific deployment checks remain deferred until after MVP and are required before public exposure.

| Requirement | Evidence | Status |
|---|---|---|
| One-time first administrator with no default password | `/setup` creates the first administrator only; PostgreSQL advisory transaction lock serializes concurrent setup attempts | Implemented; covered by Compose integration test |
| Modern salted password hashing and generic login errors | ASP.NET Core Identity V3 PBKDF2 hasher configured for 600,000 iterations; equal-cost dummy hash and same failure response for unknown account and wrong password | Implemented; covered by integration test |
| Login throttling and proxy client IP | Fixed-window limit of 10 attempts per minute per client IP; `X-Forwarded-For`/`X-Forwarded-Proto` are accepted only from configured IPs/CIDRs, one hop; production refuses to start without trusted proxy configuration | Implemented; executable checks verify the allowlist and forwarded-header scope; set the actual Caddy/proxy address or narrow subnet for deployment |
| Opaque, server-side sessions | 256-bit random cookie token; only SHA-256 token hash stored in PostgreSQL; 30-minute idle and 12-hour absolute expiry | Implemented; covered by integration test |
| Secure cookie and fixation resistance | HttpOnly, SameSite=Strict, path `/`, Secure outside Development; new random session at login | Implemented; covered by integration test |
| Logout and password-change invalidation | Logout deletes current session; password change verifies the current password, updates hash, revokes all sessions transactionally, and issues a new session | Implemented; covered by integration test |
| Administrator recovery | `scripts/Reopen-FirstAdminSetup.ps1` requires Docker host access and explicit typed confirmation, removes administrator accounts and their sessions, and reopens one-time setup | Implemented and documented; use only for the current MVP account model |
| CSRF and origin validation | Per-session random CSRF token checked on authenticated mutations; setup/login tokens plus exact same-origin Origin/Referer validation; production requires HTTPS origin | Implemented; integration covers invalid setup token and cross-origin rejection |
| Local first-run over the documented URL | Production permits HTTP Origin only when the request Host is exactly `localhost` or a loopback IP; HTTPS is required for non-loopback production hosts | Integration posts first-admin setup through `http://localhost:8081` |
| Central role and personal-resource authorization primitives | `HouseholdAuthorization` exposes administrator and owner/shared checks; account route uses administrator policy | Implemented; `tests/HouseholdHub.AuthorizationChecks.csproj` checks administrator, standard-user, owner, cross-user-private, shared, and anonymous cases; apply to resource endpoints as modules are added |
| MFA | Not implemented | Deferred possible future feature; excluded from MVP acceptance |
| Invitations, broader user lifecycle, administrator audit and reauthentication | Not implemented | Deferred to later MVP work as needed |
| Schema migration for existing DB volumes | `scripts/Initialize-AuthSchema.ps1` applies the versioned migration as the bootstrap database role | Implemented; operator must run once before app use |

## Running the integration checks

With Docker Desktop running and the CI Compose stack started, run:

```powershell
pwsh -File tests/HouseholdHub.Integration.ps1
```

The integration script applies the idempotent schema migration and exercises first-run setup, cookie flags, login rotation, generic failures, password-change invalidation, logout, and one-time setup closure. It expects a fresh test database with no administrator account. CI also runs the centralized authorization checks. The open target-host network-isolation and off-host recovery checks are deferred until after MVP, before any public exposure.
