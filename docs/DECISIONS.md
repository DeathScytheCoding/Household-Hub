# Household Hub — Decisions Log

> Decisions about scope, architecture, security, data, dependencies and acceptance criteria, and every approval the user gives.
> This log is subordinate to [SPEC.md](SPEC.md): if a decision changes the spec, update the spec in the same change.
>
> **Rule:** a change that weakens an acceptance criterion always needs an entry here.

## How to use this log

- One row per decision, newest at the bottom, with the next free `D-` number. Numbers are never reused.
- Record decisions as they are made. Do not log trivial or purely cosmetic choices.
- **Author:** `User`, or `Agent` for a choice the agent made itself (an assumption it recorded instead of asking).
- **Status:** `Accepted` (in effect), `Proposed` (waiting for the user), `Superseded by D-NNN`, `Open` (still being decided).
- Never edit an old decision's meaning. Supersede it with a new one and update the old row's status.
- Large decisions also get a decision record below the table, with the options considered.

## Decisions

| ID | Date | Decision | Rationale | Author | Status | Affects |
| --- | --- | --- | --- | --- | --- | --- |
| D-001 | 2026-12-25 | Sprint 01 plan approved; S01-Q1 to S01-Q4 as recommended | Puts the standards in place before the next patch | User | Accepted | Sprint 01 |
| D-002 | 2026-12-25 | The version starts at 0.1.0; the user decides when it becomes 1.0.0 | Hand testing and the next patch are still ahead | User | Accepted | Version, `CHANGELOG.md` |
| D-003 | 2026-12-25 | Exception to dev-standards: Claude merges sprint pull requests, but only after the user approves that merge | The user's choice for this project | User | Accepted | `AGENTS.md` Project notes |
| D-004 | 2026-12-25 | Exception to dev-standards: Claude credits and the "Requested by" line are allowed in commits and pull requests | The user is fine with them in this project | User | Accepted | `AGENTS.md` Project notes, `.githooks/commit-msg` |
| D-005 | 2026-12-25 | Old planning files are converted as listed in the sprint 01 plan, and the old sprint records are archived without numbers | They were never numbered | User | Accepted | `docs/` |
| D-006 | 2026-12-25 | S01-Q1: existing C# code keeps its missing doc comments and long lines for now; new and changed code follows the rules | Keeps the migration reviewable | User | Accepted | B-003, B-004 |
| D-007 | 2026-12-25 | S01-Q2: no Node, npm or ESLint; the JavaScript rules are followed by hand | The only JavaScript is `sw.js` and small scripts inside pages | User | Accepted | B-003 |
| D-008 | 2026-12-25 | S01-Q3: format and lint checks run in CI | A badly formatted pull request should fail | User | Accepted | B-003, `security.yml` |
| D-009 | 2026-12-25 | S01-Q4: existing `unittest` tests and console checks stay; new C# unit tests use xUnit | They work and CI runs them | User | Accepted | Tests |
| D-010 | 2026-12-25 | The cleanup of existing C# code (missing doc comments, long lines) is planned as its own future sprint, after the next patch | The user asked for it. It follows from D-006 and is not approval to start | User | Accepted | B-007, B-008 |
| D-011 | 2026-12-25 | How shared content assigned to a removed member should be reassigned or shown in each affected module. | Carried over from "Open product decisions" in the old backlog | User | Open | Each content module |
| D-012 | 2026-12-25 | Malware scanning for uploaded files. Storage, limits, backups, and deletion are settled in the [images and files record](archive/sprints/knowledge-base-images-and-files.md). | Carried over from "Open product decisions" in the old backlog | User | Open | P1-07 |
| D-013 | 2026-12-25 | Account enrollment uses administrator-issued, single-use codes shared out of band; revisit delivery only if the household needs automated invitations. MFA remains a possible future feature and is deferred from MVP. | Carried over from "Open product decisions" in the old backlog | User | Open | P1-01, SEC-04 |
| D-014 | 2026-12-25 | Images are published only when features are done and ready to test, never by a merge. Until 1.0.0, every image is tagged `latest` and has no other tag | The server should change only when there is something to test | User | Superseded by D-017 | B-016, `security.yml` |
| D-015 | 2026-12-25 | From 1.0.0 on, builds for testing use a nightly train, and `latest` is the stable train | The user's plan for after the first release | User | Superseded by D-017 | B-017 |
| D-016 | 2026-12-25 | Sprint 02 holds only B-016 and starts without a separate plan approval | The user asked for this change directly. The merge still needs the user's approval | Agent | Accepted | Sprint 02 |
| D-017 | 2026-12-25 | Exception to dev-standards, for this project only: development happens on `develop`, which publishes `nightly` images. The user approves a merge of `develop` into `main` when it is ready, and that publishes `latest`. It starts now instead of at 1.0.0 | Merging to `main` then means "this is ready", with no separate publishing step to remember | User | Superseded by D-019 | B-017, `security.yml`, `AGENTS.md` Project notes |
| D-018 | 2026-12-25 | `nightly` and `latest` are the only image tags. D-003 covers merges into `develop` as well as into `main`. When a release brings several versions to `main`, only the newest one gets a tag and a GitHub release | Fills in what D-017 leaves open, and keeps the existing rules where it says nothing | Agent | Superseded by D-020 | B-017, `AGENTS.md` Project notes |
| D-019 | 2026-12-25 | Work stays on a named sprint branch, without a `develop` branch. Merges into the sprint branch publish `nightly` images, and merging the sprint into `main` publishes `latest`. This applies to this project only | The user's choice, made clear before anything was merged into `develop` | User | Superseded by D-028 | B-017, `security.yml`, `AGENTS.md` Project notes |
| D-020 | 2026-12-25 | `nightly` and `latest` are the only image tags. A push that changes only documents starts no checks and publishes nothing. A newer push cancels the older run, except on `main` | Sprint branches get many bookkeeping commits, and each full run takes about ten minutes | Agent | Superseded by D-028 | B-017, `security.yml` |
| D-021 | 2026-12-25 | The first patch is sprint 03 and holds B-018 to B-022. It starts without a separate plan approval, and it stays on its sprint branch as a nightly build until the user approves the merge | The user listed the changes and said to make them ("Go ahead and make the first patch and keep it on its branch so it becomes a nightly build for now") | User | Accepted | Sprint 03 |
| D-022 | 2026-12-25 | On phones, pages directly below a section in the bottom bar have no back button. Every deeper page has one | The user finds the bottom bar enough there, but an installed app has no back button of its own | User | Accepted | B-018, SPEC §7 |
| D-023 | 2026-12-25 | An administrator sets one ntfy server for the household, which may be on the home network. Members choose only a topic | The user runs their own server, and members must not be able to point the app at other addresses | User | Accepted | B-022, SPEC §8 |
| D-024 | 2026-12-25 | The ntfy access token is stored in the database, is never shown again, and is dropped when the server address changes. Links in ntfy messages open the address that the administrator enters, or else the one they saved the settings from | A secret file cannot be set from the app or easily in Portainer. The app does not know its own public address any other way | Agent | Accepted | B-022 |
| D-025 | 2026-12-26 | An opened knowledge page shows only its content, files and links. Adding and removing files, linking pages, and deleting the page are all under Edit page. This replaces the "Add images" button next to "Edit page". Tasks keep their own page picker | The user wants pages clean, with one way into the other options | User | Accepted | B-020, SPEC §3.3 |
| D-026 | 2026-12-26 | The dashboard drops its large welcome card. It shows the date, four quick add buttons, then tasks due, reminders, calendar and routines | The user finds the card looks like a demo and wants to see what needs doing and add things easily | User | Accepted | B-023, SPEC §3.1 |
| D-027 | 2026-12-26 | The dashboard shows every due task, with or without a reminder. A task with a date and no time is due all day and is late only afterward. This replaces the rule that hid tasks with notifications off | The user wants to see what needs doing, and asked for both fixes | User | Accepted | B-024, SPEC §3.2, §8 |
| D-028 | 2026-12-26 | The dev-standards 1.4.0 upgrade plan is approved: Jira with Scrum, and the registry profile with a `development` branch, on GHCR with the same two images, channel `nightly`, amd64 only. Replaces D-019 once publishing is switched on | The user wants both | User | Accepted | Sprint 04 |
| D-029 | 2026-12-26 | Exception to dev-standards: a merge into `main` publishes the stable version and `latest` only when it raises the version number | A documents-only change should not publish a release | User | Accepted | `security.yml`, `AGENTS.md` |
| D-030 | 2026-12-26 | Merged sprint and delivery branches are deleted, by a workflow. `main` and `development` are never deleted, and GitHub's automatic deletion of head branches stays off | The user does not want old branches to pile up; the GitHub setting would also delete `development` | User | Superseded by D-043 | B-029 |
| D-031 | 2026-12-26 | The merge exception of D-003 also covers pull requests into `development` and from `development` into `main` | The user keeps their rule under the new profile | User | Accepted | `AGENTS.md` |
| D-032 | 2026-12-26 | Sprint 04 starts from the approved upgrade plan, without a separate sprint plan approval | The user asked for the migration to start once sprint 03 merged | Agent | Accepted | Sprint 04 |
| D-033 | 2026-12-26 | A push to `development` without a new version publishes nothing, and fails when files that go into the images changed | A forgotten version bump should not silently skip a nightly | Agent | Superseded by D-042 | B-026 |
| D-034 | 2026-12-26 | Sprint 05 plan approved: HH-57, HH-58, HH-22 and HH-19, 12 points, v0.3.0 | The next patch, with staying signed in because it bothers the user most | User | Accepted | Sprint 05 |
| D-035 | 2026-12-26 | "Keep me signed in on this device" is ticked by default. Ticked, a session ends after 90 days without use or 1 year after sign-in. Unticked, it ends after 30 idle minutes and 12 hours at most, as before | An installed app should rarely ask for sign-in, and a borrowed computer still can | User | Accepted | HH-19 |
| D-036 | 2026-12-26 | Administrators enter their password to invite or restore an account, as they already do to remove one | A phone that stays signed in should not be enough to change who is in the household | User | Accepted | HH-19 |
| D-037 | 2026-12-26 | The shortest password is 12 characters. Common passwords are refused, using the entries of 12 characters or more from the SecLists common-password list (MIT), stored in the repository. The account's email address and a single repeated character are refused too | 15 was too long for the user; a block list keeps the shorter minimum safe without complexity rules | User | Accepted | HH-22 |
| D-038 | 2026-12-27 | Sprint 06 plan approved: HH-12, HH-60 and HH-59, 16 points, v0.4.0 | Grocery lists that can be read in a store | User | Accepted | Sprint 06 |
| D-039 | 2026-12-27 | A list is a task list or a simple list, chosen when it is created and then fixed. Simple list items are kept apart from tasks, and have no quantities field | Quick entry without task fields; a quantity can be typed into the item | User | Accepted | HH-12, `docs/SPEC.md` |
| D-040 | 2026-12-27 | A member may keep a copy of what they can see on a device, off until turned on there. It is erased on sign-out, when the sign-in page is shown, and after 30 days without contact | Reading with no connection. A lost phone that stays offline cannot be erased remotely, so its screen lock protects the copy | User | Accepted | HH-60, `docs/SPEC.md` |
| D-041 | 2026-12-28 | Sprint 07 plan approved: HH-70 to HH-73. Content that passed the full checks in the last 7 days is not checked again, documents alone need only the secret scan, and the scheduled check runs monthly. Exception to dev-standards, which asks for successful checks on both branches. Start moved from 2027-01-01 to 2026-12-30 | The user wants to use less GitHub Actions time, also now that the repository is public | User | Accepted | HH-70 to HH-73, `security.yml`, `AGENTS.md` |
| D-042 | 2026-12-30 | The upgrade to dev-standards 1.5.0 is approved. It runs after sprint 07. Every merge into `development` publishes a nightly, numbered as the next patch when the version is unchanged. Replaces D-033, and D-029 is now the standard rule | The user's standards | User | Accepted | `publish_images.py`, `AGENTS.md` |
| D-043 | 2026-12-30 | GitHub's automatic branch deletion replaces the cleanup workflow (D-030), also for `claude/` and `dependabot/` branches. The user adds a rule that protects all other branches from deletion, then turns the setting on. Pending | The repository is public, so GitHub can protect branches | User | Accepted | `delete-merged-branch.yml` |
| D-044 | 2026-12-30 | Commands and handoff hooks are installed for Claude Code and Codex | Both are used with this repository | User | Accepted | `.claude/`, `.codex/`, `.agents/` |
| D-045 | 2026-12-30 | `development` is protected as `main` is. The user sets the rule. Pending | The standard asks for it | User | Accepted | Repository settings |

## Decision records

<!--
### D-NNN: The decision in a few words (YYYY-MM-DD)

**Context.** What forced the decision.

**Options considered.**

| Option | For | Against |
| --- | --- | --- |
| 1. ... | ... | ... |

**Decision.** Which option, and why.

**Acceptance criteria changes.** Any criterion added, removed or weakened, by ID. Write "None" if none.

**Consequences.** Backlog items, spec sections or code that change because of it.
-->
