# Sprint: Knowledge Base Pages and Links

Backlog item P1-07, first slice. Task reminders (P1-06) are on hold until the rest of the MVP is ready.

## Delivered

- Personal and shared pages with a title, optional free-text category, and formatted text. Search matches every word against the title, category, and text, and can be limited to one category.
- Formatting uses a small Markdown subset with toolbar buttons and a preview. The server encodes all page text and emits only its own tags. Links open only `http`, `https`, and `mailto` addresses.
- Links from tasks to pages and between pages use a page picker and stored relationships. A page lists the tasks and pages that link to it.
- Migration `007` adds the page and link tables. `006` is reserved for task reminders; neither depends on the other.

## Rules

- Shared pages follow shared lists: any active member can read, edit, and delete them. Only the creator can change whether a page is shared.
- Linking a personal page from a shared task or page first asks the owner to share it or cancel. If a linked page later becomes personal, other members no longer see the link, and its owner sees a private-page label.
- Each save names the version it edited. A stale save is held with the member's text intact instead of replacing the newer version.
- Personal pages are hidden while an account is in recovery and deleted when it is purged. Shared pages remain.
- Page saves accept requests up to 512 KB; the app-wide limit stays 16 KB. Page text is limited to 50,000 characters.

## Not included

- Images and attachments were added later; see [Knowledge Base Images and Files](knowledge-base-images-and-files.md).
- Page version history is an open product question.

## Verification record

- Page markup checks cover formatting, HTML encoding, unsafe link addresses, and worst-case input. They run with the authorization checks in CI.
- `tests/HouseholdHub.Integration.ps1` passed against a fresh disposable database, covering page access, search privacy, stale edits, link warnings, unsharing, recovery, and purge. This local run used locally built stand-in images; CI builds the production images.
- Desktop and 390px mobile layouts, the toolbar, and preview were reviewed in Chromium. iPhone Safari was not tested.
