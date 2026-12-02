# Security Foundation B — Authentication and Session Checklist

This checklist records the first application identity slice. The implementation is not a public-deployment approval; mandatory administrator MFA, secure account recovery, broader authorization, and release assurance remain open.

| Requirement | Evidence | Status |
|---|---|---|
| One-time first administrator with no default password | `/setup` creates the first administrator only; PostgreSQL advisory transaction lock serializes concurrent setup attempts | Implemented; covered by Compose integration test |
| Modern salted password hashing and generic login errors | ASP.NET Core Identity V3 PBKDF2 hasher configured for 600,000 iterations; equal-cost dummy hash and same failure response for unknown account and wrong password | Implemented; covered by integration test |
| Login throttling | Fixed-window limit of 10 attempts per minute per source IP | Implemented; proxy address trust/rate behavior needs deployment verification |
| Opaque, server-side sessions | 256-bit random cookie token; only SHA-256 token hash stored in PostgreSQL; 30-minute idle and 12-hour absolute expiry | Implemented; covered by integration test |
| Secure cookie and fixation resistance | HttpOnly, SameSite=Strict, path `/`, Secure outside Development; new random session at login | Implemented; covered by integration test |
| Logout and password-change invalidation | Logout deletes current session; password change verifies the current password, updates hash, revokes all sessions transactionally, and issues a new session | Implemented; covered by integration test |
| CSRF and origin validation | Per-session random CSRF token checked on authenticated mutations; setup/login tokens plus exact same-origin Origin/Referer validation; production requires HTTPS origin | Implemented; integration covers invalid setup token and cross-origin rejection |
| Central role and personal-resource authorization primitives | `HouseholdAuthorization` exposes administrator and owner/shared checks; account route uses administrator policy | Partial; no household resource modules or cross-user endpoint tests exist yet |
| Mandatory administrator MFA | Not implemented | Open release blocker |
| Recovery, invitations, user lifecycle, administrator audit and reauthentication | Not implemented | Open |
| Schema migration for existing DB volumes | `scripts/Initialize-AuthSchema.ps1` applies the versioned migration as the bootstrap database role | Implemented; operator must run once before app use |

## Running the integration checks

With Docker Desktop running and the CI Compose stack started, run:

```powershell
pwsh -File tests/HouseholdHub.Integration.ps1
```

The integration script applies the idempotent schema migration and exercises first-run setup, cookie flags, login rotation, generic failures, password-change invalidation, logout, and one-time setup closure. It expects a fresh test database with no administrator account.
