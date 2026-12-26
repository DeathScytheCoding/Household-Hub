# Ideas

Raw ideas, in any order and any wording. The agent turns them into backlog items and marks each one with the
backlog IDs it became. Processed ideas stay here as a record.

## New

- Household-wide search: one word finds results in lists, calendar events, pages, routines and anything else relevant, with personal items visible only to their owner (after the patch; see P2-07)
- Some day: show plant tasks from What's Growing On? in the daily to-do on the dashboard, read from an API endpoint in that app. A read-only feed first, checking off later. Information gathering only for now
- Before 1.0.0: one Household Hub image. Use the official Postgres image for the database, and move the set-up and database updates into the app image. There are still two running containers, and existing data must move across safely
- Changing a password gives no confirmation either (found while planning sprint 03)
- A task with a date but no time shows "12:00 AM" and counts as overdue on its own due day (seen while checking the dashboard, sprint 03)

## Processed

<!-- Example: - Users should be able to sign in → B-001, B-002 -->
- Doc comments on the public C# members that lack them, and C# lines over 120 characters wrapped (found while planning sprint 01) → B-007, B-008
- Every detail page needs a clear way back: a distinct button at the top left to the section's main page, like "Back to routine" in routine history. Existing "Back to..." links may move there too, as black text with a back arrow if that looks better → B-018
- Clickable breadcrumbs on every section: "home / pages / page-name", where Home opens the dashboard and Pages opens all pages → B-018
- Saving settings should confirm that it saved, and the save button should stay grey until something changes → B-019
- Knowledge base pages should look clean when opened: replace the images and files adder with an "Add images" button next to "Edit page" that opens a modal. It must still take PDFs, and files already added stay visible on the page → B-020
- ntfy notifications alongside push, with the same reminders, quiet hours and generic text. An administrator sets the server address once, including private addresses and an access token; members pick only their topic → B-022
- Opening an image on a page leaves no way back in the installed iPhone app → B-021
