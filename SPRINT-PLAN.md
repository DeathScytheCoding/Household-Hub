# Sprint Plan: Security Foundation B — Authentication and Sessions

## Assessment

The repository has a hardened container and database foundation, but the web app is still a public welcome page with health endpoints. No account, authentication, session, CSRF, or authorization implementation exists. The security specification requires these controls before household data modules are developed. Security Foundation A's target-host network isolation matrix and off-host backup recovery remain operator verification items; this sprint does not claim to close them or approve public deployment.

## Sprint goal

Deliver the first usable, security-reviewed application identity boundary: securely initialize the first administrator, authenticate users, maintain revocable server-side sessions, protect cookie-authenticated state changes against CSRF, and enforce centralized administrator/standard-user authorization. Keep product data modules out of scope.

## Proposed work

1. **Account and first-run setup**
   - Add persistent account records with unique normalized identifiers, administrator/standard-user roles, and secure password hashes using Argon2id or an equivalently reviewed modern password-hashing scheme.
   - Provide a one-time first-run administrator setup flow with no default password; make setup unavailable after an administrator exists and safe under concurrent requests.
   - Define and document password change and administrator account recovery behavior. Do not add a weak default or secret URL backdoor.
2. **Authentication and server-side sessions**
   - Add login and logout with generic failure responses, bounded authentication attempts, and no credential or token logging.
   - Store opaque, high-entropy session identifiers server-side; rotate on login and privilege change; set Secure, HttpOnly, and appropriate SameSite cookies; enforce idle/absolute expiry and logout/password-change invalidation.
   - Keep session state in PostgreSQL so it survives app restarts and can be revoked centrally.
3. **CSRF and authorization boundary**
   - Add antiforgery protection to every cookie-authenticated state-changing request; do not rely on SameSite alone.
   - Implement centralized role/ownership authorization primitives for administrator and standard-user access, with deny-by-default behavior and protection against self-service role escalation.
   - Add a minimal authenticated account surface to exercise the boundary; do not begin household feature modules.
4. **Security verification and documentation**
   - Add automated coverage for first-run uniqueness, password-hash verification, authentication failures, session rotation/expiry/revocation, CSRF rejection, role enforcement, and cross-user access denial.
   - Document schema migration, first-run setup, cookie/proxy assumptions, recovery, and operational session invalidation.
   - Update the backlog and security checklist with evidence and remaining gaps; do not mark Foundation B or public-deployment approval complete while required MFA, account lifecycle, or release-gate controls remain unresolved.

## Implementation delivered on this branch

- Added PostgreSQL user and session tables with an operator-run, idempotent migration for the restricted app role.
- Added one-time administrator setup, salted Identity password hashing, generic login errors, per-IP login throttling, secure opaque PostgreSQL-backed sessions, idle/absolute expiry, logout, and password change with all-session revocation.
- Added same-origin checks and CSRF tokens for setup/login and authenticated state changes, plus initial centralized role and owner/shared authorization helpers.
- Added Compose integration coverage and [SECURITY-FOUNDATION-B-CHECKLIST.md](SECURITY-FOUNDATION-B-CHECKLIST.md).
- Mandatory administrator MFA, account recovery/invitations, broad resource authorization tests, and public-deployment approval remain open. Docker integration could not be run in this environment because Docker Desktop was unavailable.

## Acceptance criteria

- No default administrator credentials; first administrator creation is one-time, race-safe, and persists only a modern one-way password hash.
- Login errors do not reveal whether an account exists, and authentication attempts are rate-limited.
- Session tokens are opaque, high entropy, server-side, rotated at authentication, protected by secure cookie attributes, expire, and are invalidated by logout and password changes.
- All state-changing cookie-authenticated requests require a valid antiforgery token.
- Server-side authorization denies by default, distinguishes administrator and standard-user capabilities, and prevents a user from elevating their own role.
- Tests exercise the security boundaries, including cross-user denial; schema and setup changes are documented for existing deployments.
- No household data module is introduced and no public-deployment approval is implied.

## Out of scope

Household accounts/invitations/removal and recovery lifecycle beyond what the identity boundary needs, MFA enrollment (mandatory administrator MFA remains a release blocker), household ownership/content modules, full OWASP ASVS Level 2 closure, Foundation C/D sign-off, target-host network isolation and off-host backup drills, and public exposure.

## Risks and dependencies

- The runtime database role cannot create schema objects. Account/session schema changes need an explicit controlled administrative migration path that preserves the existing-volume upgrade guarantees.
- Administrator recovery and MFA enrollment need deliberate workflows; do not create a bypass to make setup convenient.
- Reverse-proxy HTTPS and forwarded-header trust assumptions affect secure-cookie behavior and must be documented and tested.
- Authentication and authorization defects have high impact. Passing tests support this sprint's scope but do not establish that the app is ready for public exposure.
