# Sprint: Request Safety and Activity Log

Backlog item SEC-06.

## Delivered

- **Activity log.** Administrators can open **Household accounts → View sign-in and administrator activity**. It records first-time setup, sign-ins and failures, sign-outs, password changes, invitations, account removal, restoration and deletion, settings changes, administrator recovery on the server, and standard members trying administrator pages.
- **Error pages.** Every error without its own page gets a plain one with the reason. Unexpected errors show a reference that matches the server log; the exception itself is only logged. A database outage returns 503.
- **Form checks.** Forms must be URL-encoded, except file uploads, which have their own checks. They may not repeat a field, and may not contain NUL characters. Names, titles, and categories must be one line without control characters. Due dates must fall between 2000 and 2199, because a repeating task creates an occurrence for every missed date.
- **Rate limits.** Each client address gets 1,200 page views and 240 changes a minute across the app, including at most 30 file uploads. Sign-in, setup, invitation, password, and account removal routes keep their limit of 10 a minute. Limited requests now return 429 instead of 503. IPv6 addresses in one /64 share a limit. Health checks are exempt.
- **Headers.** Added `Permissions-Policy`, cross-origin opener and resource policies, `private, no-cache` on pages, and a 30-day `Strict-Transport-Security` over HTTPS.

## Rules

- Entries store account ids, the time, and the client address. They never store passwords, invitation codes, session tokens, or the email address typed in a failed sign-in, because people sometimes type a password there. When an account is deleted, its entries stay without a name.
- The app's database role can add and read entries but cannot edit, backdate, or delete them. A database function removes expired entries and always keeps at least 30 days. The default is 180 days.
- Entries are written after the action finishes. If the database cannot store one, the action still succeeds and the entry remains in the container log.
- New routes belong on the `routes` group in `Program.cs` so that their error text reaches the error page.

## Upgrading

Run `scripts/Initialize-AuthSchema.ps1` to apply migration `009` before starting the new version. Until then, the home page shows "Setup required".

## Not included

- Failed sign-ins do not lock an account, because that would let anyone lock a member out. Limits are per client address.
- There are no alerts for unusual activity.

## Verification record

- Request guard checks run with the authorization checks in CI.
- `tests/HouseholdHub.Integration.ps1` passed against a fresh disposable database, covering error pages, rejected input, activity entries, database permissions, retention, and the sign-in limit. This local run used locally built stand-in images; CI builds the production images.
- The activity and error pages were reviewed in Chromium at desktop and 390px widths.
