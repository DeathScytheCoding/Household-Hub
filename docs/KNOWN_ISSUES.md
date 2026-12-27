# Household Hub — Known Issues

> Technical, environment and process problems that are not fully resolved. Record them as soon as they are found;
> keep entries short and factual. Never hide a failure or claim a check passed without evidence.
> Report environment limits (a missing toolchain, no network, a check that cannot run here) as issues too.

Product bugs, features and technical debt are tracked in Jira (project HH). Keep only environment limitations and technical
evidence here. Old IDs in the Owner column map to Jira keys in [the migration record](jira/MIGRATION.md).

## How to use this log

- One row per issue, with the next free `K-` number. Numbers are never reused.
- **Status:** `Open` (not resolved), `Mitigated` (a workaround is in place), `Resolved` (fixed; say how and when in the Workaround column).
- **Owner:** `User`, `Agent`, or the backlog item that will fix it.
- When an issue needs real work to fix, add a backlog item and put its ID in Owner.

## Issues

| ID | Date | Issue | Impact | Workaround / follow-up | Status | Owner |
| --- | --- | --- | --- | --- | --- | --- |
| K-001 | 2026-12-25 | Semgrep and the OWASP ZAP page scan cannot run in the agent's cloud environment | Their findings appear only in CI | Check both on every pull request | Mitigated | Agent |
| K-002 | 2026-12-25 | GitHub does not protect `main`, because the repository's plan does not include it | Nothing stops a direct push or a merge with failed checks | Check that the workflow passed before merging | Mitigated | User |
| K-003 | 2026-12-25 | 389 public C# members have no doc comment, and many C# lines are over 120 characters | Existing code does not meet the style rules; the missing-comment warning is off | New and changed code follows the rules (D-006) | Open | B-007, B-008 |
| K-004 | 2026-12-25 | Push delivery has not been tested on a real iPhone or Android phone | Reminders may not reach a phone as expected | The user tests it by hand | Open | P1-10 |
| K-005 | 2026-12-25 | The backup and other operator scripts do not work with the Portainer stack | Backups of that installation are made by hand and are not encrypted | See [portainer.md](portainer.md#data) | Mitigated | User |
| K-006 | 2026-12-25 | Uploaded files are not scanned for malware | A harmful file could be shared inside the household | See D-012 | Open | User |
| K-007 | 2026-12-25 | How images and PDFs open in the installed iPhone app was only imitated in a browser, not tried on an iPhone | A PDF might still not open as intended there | The user tries both in the nightly build | Open | B-021 |
| K-008 | 2026-12-27 | Offline reading, the offline banner and the keyboard on simple lists were tried only in Chromium, not on an iPhone | Safari may keep or drop the saved copy differently, or close the keyboard | The user tries them in the nightly build | Open | HH-60, HH-59, HH-12 |
