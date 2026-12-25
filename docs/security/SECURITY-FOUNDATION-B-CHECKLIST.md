# Security Foundation B — Authentication and Session Checklist

This checklist records the completed and reviewed household account lifecycle sprint (merged PR #3) alongside the authentication/session MVP scope. MFA is deferred as a possible future feature. Host-specific deployment checks remain deferred until after MVP and are required before public exposure.

| Requirement | Evidence | Status |
|---|---|---|
| One-time first administrator with no default password | `/setup` creates the first administrator only; PostgreSQL advisory transaction lock serializes concurrent setup attempts; the form needs a one-time code from the server log, so a visitor cannot claim a new or reopened installation | Implemented; covered by Compose integration test |
| Modern salted password hashing and generic login errors | ASP.NET Core Identity V3 PBKDF2 hasher configured for 600,000 iterations; equal-cost dummy hash and same failure response for unknown account and wrong password | Implemented; covered by integration test |
| Login throttling and proxy client IP | Fixed-window limit of 10 attempts per minute per client IP and account endpoint; `X-Forwarded-For`/`X-Forwarded-Proto` are accepted only from configured IPs/CIDRs, one hop; production refuses to start without trusted proxy configuration | Implemented; executable checks verify the allowlist and forwarded-header scope; set the actual Caddy/proxy address or narrow subnet for deployment |
| Opaque, server-side sessions | 256-bit random cookie token; only SHA-256 token hash stored in PostgreSQL; 30-minute idle and 12-hour absolute expiry | Implemented; covered by integration test |
| Secure cookie and fixation resistance | HttpOnly, SameSite=Strict, path `/`; Secure over HTTPS and unless the private-LAN HTTP mode is explicitly enabled; new random session at login and invitation claim | Implemented; covered by integration test |
| Logout and password-change invalidation | Logout deletes current session; password change verifies the current password, updates hash, revokes all sessions transactionally, and issues a new session | Implemented; covered by integration test |
| Administrator recovery | `scripts/Reopen-FirstAdminSetup.ps1` requires Docker host access and explicit typed confirmation, removes administrator accounts and their sessions, and reopens one-time setup | Implemented and documented; use only for the current MVP account model |
| CSRF and origin validation | Per-session random CSRF token checked on authenticated mutations; setup/login tokens plus exact same-origin Origin/Referer validation; production requires HTTPS origin | Implemented; integration covers invalid setup token and cross-origin rejection |
| Local first-run over the documented URL | Production permits HTTP Origin on loopback and in explicitly enabled private-LAN HTTP mode; the base deployment requires HTTPS for non-loopback hosts | Integration posts first-admin setup through the documented local URL; the LAN test also passed on `10.0.0.141:18081` |
| Central role and personal-resource authorization primitives | `HouseholdAuthorization` exposes administrator and owner/shared checks; account route uses administrator policy | Implemented; `tests/HouseholdHub.AuthorizationChecks.csproj` checks administrator, standard-user, owner, cross-user-private, shared, and anonymous cases; `tests/RouteAccess.Integration.py` tries every route as a visitor, another member, and an administrator, and fails for a route that is not listed |
| MFA | Not implemented | Deferred possible future feature; excluded from MVP acceptance |
| Invitations and account lifecycle | Administrator-issued, seven-day, single-use codes; administrator-only account list, invitation revocation, password-confirmed removal, recovery, and configurable retention; removed accounts lose login and sessions immediately | Implemented and covered by the expanded integration suite, including duplicate and concurrent claims, expired/revoked codes, last-administrator protection, restoration, and expiry purge |
| Content retention and administrator audit | Lists, tasks, and knowledge pages follow the retention rules; sign-in and administrator actions are recorded in the [activity log](../archive/sprints/request-safety-and-activity-log.md) | Implemented and covered by integration tests; each future module must hide personal records during recovery, purge them at expiry, and preserve shared records |
| Schema migration for existing DB volumes | `scripts/Initialize-AuthSchema.ps1` applies migrations `001` and `002` as the bootstrap database role | Implemented; a populated disposable volume retained its administrator through the `002` upgrade; rerunning the migrations is safe |
| Reviewed rate-limit endpoint partitioning | Rate-limit keys use the matched endpoint identity and client IP, not the raw request path | Reviewer finding about path casing and trailing slash variants fixed in `a864c59`; PR #3 review thread resolved before merge |

## Running the integration checks

With Docker Desktop running and the CI Compose stack started, run:

```powershell
pwsh -File tests/HouseholdHub.Integration.ps1
```

The integration script reapplies the idempotent migrations and exercises first-run setup, cookie flags, login rotation, generic failures, password-change invalidation, logout, one-time setup closure, invitations, account removal, recovery, and expiry purge. It expects a fresh test database with no administrator account. CI also runs the centralized authorization checks. The open target-host network-isolation and off-host recovery checks are deferred until after MVP, before any public exposure.
