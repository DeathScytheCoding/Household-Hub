# Sprint Plan: Security Foundation B — Authentication and Sessions

**Sprint status: Complete for the agreed MVP scope.** MFA is deferred as a possible future feature; remaining host-specific security checks are deferred until after MVP and remain required before public exposure.

## Assessment

The repository has a hardened container and database foundation plus the completed Foundation B MVP identity surface: first-administrator setup, sign-in, PostgreSQL-backed sessions, password changes, logout, same-origin/CSRF checks, and initial authorization helpers. The account surface is intentionally minimal; household data modules and resource-specific authorization are still future work. Security Foundation A's target-host network-isolation matrix and off-host backup recovery remain operator verification items; this sprint does not close them or approve public deployment.

## Sprint goal

Deliver the first usable application identity boundary: securely initialize the first administrator, authenticate users, maintain revocable server-side sessions, protect cookie-authenticated state changes against CSRF, and enforce centralized administrator/standard-user authorization. Keep product data modules out of scope.

## Proposed work

1. **Account and first-run setup**
   - Add persistent account records with unique normalized identifiers, administrator/standard-user roles, and secure password hashes using Argon2id or an equivalently reviewed modern password-hashing scheme.
   - Provide a one-time first-run administrator setup flow with no default password; make setup unavailable after an administrator exists and safe under concurrent requests.
   - Add password change and document a host-operator-only recovery procedure. Do not add a weak default or public recovery backdoor.
2. **Authentication and server-side sessions**
   - Add login and logout with generic failure responses, bounded authentication attempts, and no credential or token logging.
   - Store opaque, high-entropy session identifiers server-side; rotate on login and privilege change; set Secure, HttpOnly, and appropriate SameSite cookies; enforce idle/absolute expiry and logout/password-change invalidation.
   - Keep session state in PostgreSQL so it survives app restarts and can be revoked centrally.
3. **CSRF and authorization boundary**
   - Add antiforgery protection to every cookie-authenticated state-changing request; do not rely on SameSite alone.
   - Implement centralized role/ownership authorization primitives for administrator and standard-user access, with deny-by-default behavior and protection against self-service role escalation.
   - Add a minimal authenticated account surface to exercise the boundary; do not begin household feature modules.
4. **Security verification and documentation**
   - Add automated coverage for first-run uniqueness, password-hash verification, authentication failures, session rotation/expiry/revocation, CSRF rejection, role enforcement, and cross-user access denial through the centralized policy.
   - Document schema migration, first-run setup, cookie/proxy assumptions, recovery, and operational session invalidation.
   - Update the backlog and security checklist with evidence and remaining gaps; do not imply public-deployment approval while deferred Foundation A/C/D checks remain open.

5. **Operator-directed deferrals**
   - Defer MFA as a possible future feature, outside MVP acceptance.
   - Defer the remaining target-host network-isolation matrix and off-host backup recovery exercise until after MVP; keep them required before public exposure.

## Implementation delivered on this branch

- Added PostgreSQL user and session tables with an operator-run, idempotent migration for the restricted app role.
- Added one-time administrator setup, salted Identity password hashing, generic login errors, per-IP login throttling, secure opaque PostgreSQL-backed sessions, idle/absolute expiry, logout, password change with all-session revocation, and an operator-only first-administrator recovery script.
- Added same-origin checks and CSRF tokens for setup/login and authenticated state changes, plus initial centralized role and owner/shared authorization helpers.
- Added Compose integration coverage and [SECURITY-FOUNDATION-B-CHECKLIST.md](../../security/SECURITY-FOUNDATION-B-CHECKLIST.md).
- MFA is deferred as a possible future feature. The host-specific isolation and off-host backup checks are deferred until after MVP and remain required before public exposure. Broader resource authorization must be applied as modules are added. The sprint environment did not have Docker Desktop available for a local integration run; the repository CI workflow runs the Compose integration suite.

## Acceptance criteria

- No default administrator credentials; first administrator creation is one-time, race-safe, and persists only a modern one-way password hash.
- Login errors do not reveal whether an account exists, and authentication attempts are rate-limited.
- Session tokens are opaque, high entropy, server-side, rotated at authentication, protected by secure cookie attributes, expire, and are invalidated by logout and password changes.
- All state-changing cookie-authenticated requests require a valid antiforgery token.
- Central authorization rules distinguish administrator and standard-user capabilities, reject anonymous access, and deny cross-user access to private resources; no user role-editing endpoint exists.
- Tests exercise the central role/ownership rules and auth flows; schema, setup, and operator recovery are documented for existing deployments.
- No household data module is introduced and no public-deployment approval is implied.

## Out of scope

Household invitations/removal and recovery lifecycle beyond the documented first-administrator procedure, MFA enrollment (deferred possible future feature), household ownership/content modules, full OWASP ASVS Level 2 closure, Foundation C/D sign-off, target-host network isolation and off-host backup drills (deferred until after MVP and required before public exposure), and public exposure.

## Risks and dependencies

- The runtime database role cannot create schema objects. Account/session schema changes need an explicit controlled administrative migration path that preserves the existing-volume upgrade guarantees.
- The operator recovery script is intentionally destructive to administrator accounts and sessions; it is appropriate only for the current MVP identity model and must be revisited when invitations, multiple administrators, or household-owned data are added.
- Reverse-proxy HTTPS and forwarded-header trust assumptions affect secure-cookie behavior and must be documented and tested.
- Authentication and authorization defects have high impact. Passing tests support this sprint's scope but do not establish that the app is ready for public exposure.
