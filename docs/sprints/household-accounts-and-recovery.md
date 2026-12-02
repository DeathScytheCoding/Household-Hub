# Sprint Plan: Household Accounts and Recovery

**Sprint status: Complete and reviewed.** PR [#3](https://github.com/DeathScytheCoding/Personal-Tracker/pull/3) was merged to `main`; its review finding about path-variant rate-limit bypass was fixed in commit `a864c59` and the review thread was resolved. This sprint completed the account and retention-policy foundation for P1-01. Content modules remain future work and must implement the specified personal/shared retention behavior before release.

## Starting point

The app has one-time administrator setup, password login, server-side sessions, password change, logout, and initial role/visibility helpers. The database supports administrator and standard roles, but the application has no way to invite another member, list accounts, disable an account, or restore one. There are no household content modules yet. The runtime database role cannot change schema; the migration must run through the operator-controlled administrative path.

## Sprint goal

Let an administrator add a standard household member and manage that account through removal and recovery, while preserving the existing authentication boundary. Establish explicit account and ownership rules that future personal/shared data modules can use.

## Product decisions for this sprint

- **Invitation:** An administrator creates an invitation for a specific email address. The app shows a one-time enrollment code for the administrator to share out of band; it does not send email. The code expires after seven days, is stored only as a hash, and can be used once. The invited user chooses a password during enrollment. Public self-registration remains closed.
- **Roles:** New members are standard users. This sprint adds no self-service role changes or administrator promotion. Preserve the first administrator; the last active administrator cannot be removed.
- **Removal and recovery:** Removing an account immediately revokes all its sessions and blocks login. The recovery window is configurable and defaults to 30 days. An administrator can restore the account within that window; restoration returns its held personal content to the user but does not restore sessions. Show removal and expiry dates in the administrator UI. After expiry, the account cannot be restored through the normal recovery flow.
- **Content retention:** Shared content always remains available after its creator's removal. Personal content is hidden from everyone, including administrators, throughout the recovery window and is deleted when that window expires. Future modules must enforce this rule for records and attachments and preserve shared content when the creator's personal content is purged. No content records exist yet, so this sprint establishes the account state, retention timing, and cleanup contract; each content module must implement and verify its own purge path before release.

## Work

1. **Schema and upgrade**
   - Add a versioned, repeatable administrative migration for invitation records, account removal/recovery timestamps, and the configurable recovery window. Preserve existing users, sessions, and the PostgreSQL volume; do not grant schema creation to the app role.
   - Ensure active-account checks are enforced in login and session lookup so removing an account invalidates access immediately. Keep setup closed while a recoverable administrator exists, and prevent removing the last active administrator.
2. **Administrator account management**
   - Add an authenticated administrator view to list active and removed members, issue and revoke invitations, remove a member with reauthentication and explicit confirmation, and restore a member within the recovery window.
   - Reject duplicate active/recoverable emails and concurrent invitation claims safely. Avoid exposing enrollment codes, password hashes, or unnecessary personal data in logs or routine responses.
3. **Enrollment and member controls**
   - Add a rate-limited invitation claim flow with the same origin and CSRF protections as other account mutations. Require a strong password, consume the code atomically, and issue a fresh session after successful enrollment.
   - Let an authenticated user revoke all their own sessions. Preserve the current password-change behavior and generic login failures.
4. **Verification and documentation**
   - Cover administrator-only actions, standard-user denial, single-use/expired/revoked invitations, duplicate/concurrent claims, removed-account login and session rejection, restoration, last-administrator protection, CSRF, and migration of an existing volume.
   - Update the README, backlog, and security checklist with the implemented behavior, migration/recovery instructions, and the content-retention contract for future modules.

## Acceptance criteria

- A new standard user can enroll only through a valid administrator-issued invitation; an invitation cannot be reused, and unrestricted registration remains unavailable.
- Standard users cannot manage accounts, change roles, or view another member's personal information. Only an active administrator can manage invitations and account lifecycle.
- Removing a member immediately ends their sessions and prevents login; an authorized restore within the configured recovery window re-enables login without reviving old sessions.
- The account state and retention timing support hiding personal content during recovery and deleting it at expiry. Future content modules must prove their personal records and attachments follow that rule while shared content survives; there are no content records to delete in this sprint.
- An administrator cannot remove the last active administrator or reopen first-run setup through ordinary account management.
- The schema upgrade works on a populated existing volume without deleting users or changing the restricted app role's privileges.
- Automated checks and operator docs cover the flows above. The backlog records any remaining work accurately.

## Boundaries and dependencies

- Household content is excluded. Each future content module must implement the specified personal-content holding and deletion behavior and preserve shared content; end-to-end content deletion cannot be exercised before those modules exist.
- Email delivery, password reset by email, MFA, general administrator promotion, and a full settings UI are outside this sprint.
- The deferred target-host network-isolation matrix and off-host backup recovery exercise remain required before public exposure. This sprint does not approve public deployment or complete Security Foundations C and D.

## Verification

- Fresh isolated Compose deployments passed the expanded integration suite for enrollment, single use, revoked and expired codes, duplicate invitations, concurrent claims, role denial, removal and session invalidation, recovery, rejection of late restoration, expiry purge, self-revocation of every session, CSRF, health, and production startup guards.
- A populated disposable database was reverted to the prior account schema, upgraded with migration `002`, and retained its administrator account. Reapplying the migrations is safe.
- The in-app browser at `http://10.0.0.141:18081` completed login, administrator account view, removed-account date display, and sign-out flows on an isolated test deployment. After the disposable test deployment was removed, the existing household deployment served the landing and sign-in pages at the same address and returned a healthy database readiness response.
- `dotnet build` and the authorization checks passed. The build reported NU1900 because package vulnerability metadata was unavailable in this environment.
- PR #3 received automated code review; the rate-limit partition finding was fixed and the thread resolved before the PR was merged.
