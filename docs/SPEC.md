# Household Hub — Specification

| | |
| --- | --- |
| **Purpose** | The source of truth for what this project is, what it must do, and how we know it works |
| **Version** | 1.0 |
| **Date** | 2026-12-25 |
| **Status** | In development |

## How to use this document

- This document is authoritative. If work needs to differ from it, do not silently diverge: record the decision in
  [DECISIONS.md](DECISIONS.md) and update this document in the same change.
- Requirement keywords: **MUST** (required), **SHOULD** (expected; may be deferred with a logged reason), **MAY** (optional).
- Every requirement has an ID (`F-1`, `NF-2`, `AC-3`) so backlog items, sprint plans, tests and decisions can refer to it.
- Anything marked **[LATER]** is out of scope for now. Do not build it, but do not make choices that block it.
- Raise the version and date in the table above whenever requirements change, and name the decision that changed them.
- This specification was written before requirement IDs were used. Refer to its section numbers (`SPEC §3.2`); new requirements get IDs.
- Security requirements are in [security/SECURITY-SPEC.md](security/SECURITY-SPEC.md), which is authoritative for them.

Household Hub — Product Planning & Brainstorming Document

## 1. Product Vision

A self-hosted, mobile-first household management application designed to reduce the mental overhead of running a household.

The application should help household members keep track of responsibilities, appointments, important information, supplies, maintenance, and personal routines without requiring constant manual upkeep.

The central principle is simplicity: the application should make everyday household management easier, not become another system that requires significant effort to maintain.

#### Core philosophy

* The dashboard is the primary daily interface.
* Users should understand what needs attention within seconds of opening the app.
* Notifications proactively surface important information.
* Other pages primarily support initial data entry, organization, and retrieving details.
* Keep common actions quick and easy, especially on mobile.
* Avoid unnecessarily complicated systems and excessive data entry.
* Build for multiple users from the beginning, but support one household initially.

The application should be useful enough that household members naturally incorporate it into their everyday routines.

---

## 2. Users, Roles, and Visibility

#### Users and roles

Support multiple users from the beginning.

There are two roles:

#### Administrator

* Also functions as a normal household user.
* Add and remove household members.
* Configure application-wide settings.
* Manage retention periods and logging.
* Configure system-level settings.
* Restore recently removed accounts.
* Review information associated with account removal and data retention.

#### Standard user

* Create personal and shared content.
* View shared household content.
* Manage their own personal content.
* Create and manage personal routines.
* Assign shared items to household members where supported.

Avoid introducing complicated permission systems.

#### Content visibility

Only two visibility levels:

* Personal: Visible only to its creator.
* Shared: Visible to all household members.

Shared content may be assigned to individual users without changing its ownership.

#### Linking personal and shared information

If a shared item links to a personal knowledge page that other household members cannot access:

1. Warn the user that the linked page is private.
2. Offer to make the page shared and continue.
3. Allow the user to cancel.

Never silently expose personal information.

#### Passwords and sign-in

* A password has 12 to 256 characters. There are no rules about kinds of characters. Common passwords, the account's email address and a single repeated character are refused.
* The member chooses whether a device keeps them signed in. The box is ticked by default. A kept sign-in ends after 90 days without use or one year, and any other after 30 idle minutes or 12 hours.
* Changing the password, or signing out all devices, ends the other sign-ins at once.
* Inviting, restoring and removing an account each ask the administrator for their password again.
* The browser keeps no copy of pages or files, so nothing private stays behind after signing out.

#### Account removal and recovery

* Removing a user immediately blocks login and invalidates their sessions.
* Shared content always remains available to the household after its creator is removed and after the retention window expires.
* Personal content enters a private holding state on removal. Nobody, including administrators, can view or use it during that state.
* The retention window is configurable and defaults to 30 days. Administrators can restore an account during that window; restoration returns its held personal content to the user without restoring old sessions.
* When the retention window expires, the held personal content is deleted. The removed account cannot be restored through the normal recovery flow after expiry.
* Administrators should be able to see retention dates and what categories of information will be deleted without gaining access to the personal content itself.

Each future content module must implement these visibility and deletion rules for its records and attachments. References to shared content must survive the creator's removal and personal-content purge. The handling of shared assignments to removed users still needs a module-specific rule.

---

## 3. Core Modules — Phase 1

### 3.1 Dashboard

The dashboard is the application’s primary interface and should provide an at-a-glance view of what matters.

It should dynamically adapt to the current day and relevant household information.

Potential sections:

* Today’s calendar events.
* Overdue tasks.
* Tasks due today.
* Upcoming reminders.
* Important alerts.
* Personal routine progress.
* Quick capture.
* Shopping list preview, when implemented.

The dashboard should avoid displaying irrelevant or empty sections.

It stays plain: today's date, buttons to add a task, event, page or routine, and then what needs attention, starting with tasks. It holds no promotional content.

#### Alert severity

#### Yellow warnings

* Identification documents expiring soon.
* Upcoming maintenance.
* Approaching renewals.
* Important dates approaching.

#### Red critical alerts

* Overdue maintenance.
* Expired identification.
* Missed important deadlines.

Alerts should be actionable and link directly to the relevant information or task.

The dashboard should prioritize information that requires attention rather than simply displaying everything stored in the application.

### 3.2 Todo and Task Management

Support multiple independently configurable task lists.

Each list should have:

* Custom name.
* Optional description.
* Personal or shared visibility.
* A kind, chosen when the list is created: a task list, or a simple list (§4.2).
* A collection of tasks or, for a simple list, of items.

#### Task fields

* Title.
* Optional description.
* Due date and time.
* Priority.
* Optional assignment.
* Notification settings.
* Optional links to knowledge pages.
* Completion status.

Do not implement subtasks. Detailed instructions and procedures should live in linked knowledge pages.

#### Task interaction and linked knowledge pages

* Keep task lists compact. The task title opens a dedicated task detail view; completing or editing a task remains a separate action.
* The detail view should show the title, description, due date/time, priority, assignee, completion history, and any linked knowledge pages.
* Link knowledge pages through an explicit page picker and stored page relationships, then render page titles as normal links. Do not require users to type Markdown links into task descriptions.
* Add the picker and link rendering with the knowledge base, not the initial task-list implementation. Before displaying a link from a shared task, check that active household members can access the target page; warn when it is personal/private.

#### Recurring tasks

Support:

* Daily.
* Weekly.
* Monthly.
* Yearly.
* Custom intervals.

Recurrence must use a fixed calendar schedule rather than completion-based scheduling.

Finalized recurrence rules:

1. The recurrence schedule is independent of when the task is completed.
2. Completing a task late must never shift its future schedule.
3. If a weekly task is scheduled for Monday at 9 AM and completed Thursday, its next occurrence remains the following Monday at 9 AM.
4. If the next scheduled occurrence has already passed when the current occurrence is completed, the task should immediately appear overdue.
5. Monthly tasks scheduled for a day that does not exist in a particular month should occur on the final day of that month.
    * For example, a task scheduled for the 31st occurs on February 28 or 29, depending on the year.
6. Every scheduled occurrence should generate its configured notification when notifications are enabled, regardless of whether the previous occurrence was completed.
7. Missed occurrences should be consolidated into one visible task representation rather than creating multiple duplicate task entries.

#### Missed occurrences and overdue display

When a recurring task has been missed:

* Show the number of missed occurrences.
* Show how long the task has been overdue.
* Display overdue tasks in red.
* Preserve the scheduled due dates of individual occurrences.
* Maintain a historical record of each occurrence.

For example, a weekly task missed three times should appear as one task with an indication that three occurrences have been missed.

#### Task completion history

Task details should show:

* Historical completion dates and times.
* Scheduled due dates.
* Who completed each occurrence.
* Whether completion was late.
* Missed occurrences.

Completion history must remain available independently of disposable activity logs.

#### Notifications and reminders

Notifications are separate from recurrence and scheduling.

Each task should have an option to enable or disable notifications.

When notifications are enabled:

* Users can configure when reminders should be sent.
* Multiple reminder times may be supported.
* A notification should be sent for every scheduled occurrence, even if a previous occurrence remains incomplete.
* Notifications should follow the task’s recurrence schedule.

When notifications are disabled:

* No notifications should be sent for that task.
* The task still appears in the dashboard’s Tasks Due section when it is due or overdue.
* The task remains in its todo list.
* Its due dates and recurrence continue functioning normally.
* Completion tracking and history remain intact.

Disabling notifications must never disable recurrence, due dates, or completion tracking.

The notification setting should be independent of the task’s schedule.

#### Additional task behavior

Potential functionality:

* Snoozing reminders.
* Rescheduling tasks where appropriate.
* Adding completion notes.
* Configurable reminder times.
* Optional assignment to household members.

Keep task creation simple. Advanced options should not make quick task entry cumbersome.

### 3.3 Household Knowledge Base

A lightweight household wiki for storing useful information.

Examples:

* Computers and servers.
* Network equipment.
* Appliance manuals.
* Maintenance instructions.
* Vehicle information.
* Recipes.
* Freezer meal instructions.
* Important household references.
* Instructions for completing recurring tasks.

#### Features

* Rich-text editing.
* Personal and shared pages.
* Categories.
* Search.
* Images and attachments.
* Links between pages.
* Links from tasks to relevant pages.

Pages should be easy to create without requiring rigid categorization.

A page should look clean when it is opened: its text, its files, and its related pages, with nothing shown where there is none. Editing the page is where files are added and removed, pages are linked, and the page is deleted. Files are added in a dialog, and images open inside the app with a way back.

#### Optional equipment information

Knowledge pages may eventually support structured equipment information:

* Name.
* Location.
* Manufacturer and model.
* Optional serial number.
* Purchase date.
* Warranty expiration.
* Maintenance schedule.
* Linked documentation.

This can evolve into the equipment registry in Phase 2.

### 3.4 Shared Calendar

A simple household calendar, not intended to replace Google Calendar.

#### Dashboard integration

Display:

* Today’s events.
* Upcoming events.
* Relevant reminders.

#### Calendar page

* Monthly calendar view.
* Event list or sidebar.
* Add and edit events.
* Personal and shared events.
* Recurring events.
* All-day events.
* Optional location and notes.
* Configurable reminders.
* Links to associated tasks.

Support timezone-aware storage and display, including daylight-saving transitions.

### 3.5 Personal Routines

A separate system from the todo lists.

Routines are essentially personal checklist pages.

Examples:

* Morning routine.
* Night routine.
* Shower routine.
* Weekly reset.
* Personal checklists.

#### Features

* Multiple routine pages per user.
* Checklist items.
* One-tap clear/reset.
* Automatic reset schedules.
* Daily, weekly, and custom reset intervals.
* Optional completion history.
* Optional reminders.

Resetting a routine must not erase historical completion information.

---

## 4. Additional Modules — Phase 2

### 4.1 Quick Capture Inbox

A prominent, low-friction way to record something without deciding where it belongs.

Examples:

* Remember to buy detergent.
* Research a new water filter.
* Schedule an appointment.
* Add a movie to a watchlist.
* Investigate a strange refrigerator noise.

Users should be able to capture an item quickly and organize it later.

#### Features

* Personal or shared entries.
* Fast text-based entry.
* Accessible throughout the application.
* Potential home-screen quick-add access.
* Convert an entry into a task, event, knowledge page, shopping item, or watchlist entry.

The purpose is to prevent users from forgetting something because navigating to the correct module takes too long.

### 4.2 Shopping Lists

Support multiple shopping lists.

A simple list is the first form of a shopping list:

* A line to add an item is always at the bottom. Adding one keeps the keyboard open for the next.
* Ticking an item moves it to "Checked". Ticking it there puts it back. "Clear checked" removes those items.
* An item is one line of text. It has no due date, priority, reminder or completion history, and it never appears on
  the dashboard or where tasks are picked. A quantity is typed as part of the text.

Potential features:

* Shared and personal lists.
* Custom list names.
* Categories.
* Frequently purchased items.
* Recurring purchases.
* Quick item entry.

Keep the interface focused on quickly recording and checking off purchases.

### 4.3 Simple Household Inventory

A lightweight inventory system, not a full inventory-management application.

Each item should have:

* Name.
* Picture.
* Optional category.
* Status: In Stock or Out of Stock.

Users should be able to tap an item’s picture or status to toggle its availability.

When an item is marked out of stock, optionally add it to a selected shopping list.

Do not implement:

* Quantity tracking.
* Consumption tracking.
* Complicated stock management.
* Constant inventory upkeep.

The goal is simply to communicate whether common household supplies are available.

### 4.4 Equipment Registry

A structured view of household equipment and important assets.

Examples:

* Computers.
* Networking equipment.
* Appliances.
* HVAC equipment.
* Water filters.
* Other household equipment.

Potential fields:

* Name.
* Location.
* Manufacturer.
* Model.
* Serial number.
* Purchase date.
* Warranty expiration.
* Maintenance schedule.
* Linked knowledge pages.

Keep equipment information connected to the knowledge base rather than creating an entirely separate documentation system.

### 4.5 Household Maintenance

Maintenance should build on the existing recurring task system rather than introduce a separate task engine.

Examples:

* HVAC filter replacement.
* Refrigerator coil cleaning.
* Smoke detector battery replacement.
* Water filter replacement.
* Computer maintenance.

Potential functionality:

* Associate maintenance tasks with equipment.
* Configure recurring maintenance schedules.
* Show last and next maintenance dates.
* Maintain maintenance history.
* Link to instructions in the knowledge base.

### 4.6 Important Dates and Expiration Tracking

Track important household and personal dates.

Examples:

* Identification expiration.
* Vehicle registration.
* Insurance renewals.
* Warranty expiration.
* Annual renewals.
* Important appointments.

Features:

* Configurable advance reminders.
* Dashboard alerts.
* Personal or shared visibility.
* Links to associated knowledge pages or equipment.

### 4.7 Global Search

Search across relevant application content:

* Tasks.
* Knowledge pages.
* Calendar events.
* Shopping lists.
* Equipment.
* Important dates.

Search should make retrieving previously entered information fast and straightforward.

### 4.8 Activity History

A lightweight record of relevant household activity.

Potential examples:

* Tasks completed.
* Items added or removed.
* Important changes to shared information.

Activity history should have configurable retention and should remain separate from permanent task completion history.

---

## 5. Phase 3 Modules

### 5.1 Watchlists

A lightweight frontend for managing movies and television shows, using the TMDB API for search and metadata.

#### Organization

* Currently Watching.
* User-created named lists.
* Watched list.

Support personal and shared lists.

#### Features

* Movie and television search.
* TMDB import.
* Season and episode progress.
* Last watched episode.
* Automatic episode advancement.
* Optional ratings and notes.
* Distinguish a show’s viewing status from its placement in a list.

Keep the experience focused on tracking what household members want to watch and where they left off.

### 5.2 Bills and Subscriptions

Track recurring household financial obligations.

Potential features:

* Recurring bills.
* Subscription costs.
* Due dates.
* Renewal reminders.
* Payment status.
* Historical costs.

This is deferred because it introduces additional complexity and is not essential to the initial household management experience.

---

## 6. Future Ideas

These ideas should remain outside the initial implementation unless priorities change.

#### Pet Care

* Feeding schedules.
* Medication reminders.
* Veterinary appointments.
* Pet supply tracking.

Many basic pet-care responsibilities can already be handled through recurring tasks.

#### Vehicle Tracking

* Vehicle information.
* Registration and insurance dates.
* Maintenance schedules.
* Maintenance history.

#### Gift Lists

* Personal and shared gift ideas.
* Gift notes.
* Externally shareable links.

#### Household Project Tracker

* Larger household projects.
* Tasks and progress.
* Notes and related information.

#### Memory Journal

A potentially distinctive feature for the application.

Allow household members to save memories and experiences.

Potential features:

* Journal entries.
* Photos and videos.
* Dates and locations.
* Personal and shared memories.
* Search and filtering.
* Export functionality.
* Generate slideshow or scrapbook-style presentations from saved memories, notes, and media.

#### Document Storage

A centralized location for important household documents and files.

#### Additional Integrations

Potential future integrations with external services and household tools.

---

## 7. Navigation and User Experience

#### General design

* Mobile-first PWA.
* Responsive desktop interface.
* Minimalist visual design.
* Large touch targets.
* Consistent visual language.
* Fast, low-friction interactions.

#### Mobile navigation

Use a bottom navigation bar.

* Highlight the currently selected page.
* Allow horizontal swiping or sliding to reveal other pages.
* Allow tapping to navigate directly.

#### Desktop navigation

Use a conventional sidebar.

#### Finding the way back

* On wide screens, a line at the top shows where the page is, such as Home / Pages / page name. Every part except the last is a link.
* On wide screens, every page below a section has a back button at the top left that opens its parent page.
* On phones, the bottom bar is enough for pages directly below a section. Every deeper page has a back button, because an installed app has none of its own.

#### Saving settings

* Saving confirms that it worked, and the save button is available only when something has changed.

#### Dashboard priority

The dashboard should be the primary daily destination.

Users should generally only need to open other pages when:

* Adding or organizing information.
* Reviewing more detailed information.
* Completing a task that requires additional instructions.
* Managing application settings.

#### Quick actions

Quick task creation and quick capture should be accessible without requiring users to navigate through multiple pages.

#### PWA functionality

* Installable application.
* Push notifications.
* Fast access to recent content.
* Offline-friendly access where practical.
* Responsive behavior across mobile and desktop.

Important: Test push notifications on iOS early. iOS web push requires the application to be installed to the Home Screen and served over HTTPS. Android behavior should also be tested.

---

## 8. Notifications

Notifications are a foundational application feature, not an afterthought.

#### General requirements

* Configurable reminders for supported item types.
* Per-item notification opt-out.
* Configurable reminder times.
* Multiple reminders where appropriate.
* Recurring reminders.
* Snoozing where appropriate.
* Per-user notification preferences.
* Quiet hours.
* Push notifications through the PWA.
* Notifications through the household's own ntfy server, as an option alongside push. An administrator sets the server, and each member chooses a topic. They follow the same reminders, quiet hours, and privacy rules as push.

#### Task-specific finalized behavior

* Every scheduled task occurrence triggers its configured notification when notifications are enabled.
* This happens regardless of whether the previous occurrence was completed.
* Notifications disabled means no notifications for that task.
* Tasks with notifications disabled still appear in the dashboard’s Tasks Due section.
* Disabling notifications does not change the task’s schedule, recurrence, due dates, or completion history.

#### Remaining notification decisions

Further specification is needed for:

* Whether reminders are sent to the creator, assigned user, or both.
* How shared task notifications should behave when multiple users are involved.
* Default reminder settings for newly created items.
* How quiet hours interact with scheduled reminders.

---

## 9. Cross-Application Requirements

#### Personal and shared content

Every applicable module should support personal and shared visibility.

#### Search and relationships

Where useful, application modules should link to one another.

Examples:

* A maintenance task links to an equipment record.
* An equipment record links to its manual.
* A task links to a knowledge page with instructions.
* An important date links to the relevant document or asset.

Avoid creating duplicate information when a reference to an existing record is sufficient.

#### Deletion and recovery

Provide a recycle-bin experience accessible through user settings.

* Users can review their deleted items.
* Users can restore deleted items.
* Users can permanently delete eligible items.
* Retention periods are configurable.
* Users should be informed when an item is scheduled for permanent deletion.

Account retention and ordinary item deletion should be treated as related but distinct processes.

#### Retention and logging

Administrators should be able to configure retention periods for:

* Activity records.
* Application logs.
* Deleted content.
* Removed accounts.

Use rolling cleanup to prevent unbounded storage growth.

Task completion history must not be removed simply because activity logs expire.

---

## 10. Technical Architecture

#### Overall approach

A self-hosted modular monolith deployed through Docker Compose.

Avoid microservices unless a concrete future requirement justifies them.

#### Proposed components

* Frontend: Mobile-first PWA.
* Backend: Central application API.
* Database: PostgreSQL.
* Background processing: Worker for recurring tasks, scheduled events, retention cleanup, and notifications.
* Reverse proxy: HTTPS termination and routing.
* Storage: Persistent volumes for database and uploaded files.
* Backups: Automated database and file backups.

#### Architecture principles

* Multi-user support from the beginning.
* One household initially.
* Centralized authentication and authorization.
* Personal/shared ownership built into the data model.
* Modular separation of application functionality.
* Consistent API and data-access patterns.
* Persistent storage.
* Backup and restoration procedures.
* Avoid unnecessary infrastructure complexity.

#### Date and time handling

* Store timestamps consistently in UTC.
* Display dates and times in the relevant local timezone.
* Recurring schedules must preserve their intended local calendar time.
* Daylight-saving transitions must not unintentionally shift recurring task times.
* Store the timezone associated with recurring schedules.
* Monthly recurrence on a nonexistent calendar day uses the final day of that month.

#### Recurring task implementation considerations

The implementation must distinguish a recurring task’s schedule from its individual scheduled occurrences.

It should support:

* A stable task identity.
* Scheduled occurrence dates.
* Completion records.
* Missed occurrence counts.
* Notifications for each scheduled occurrence.
* One consolidated task representation in the UI.

The system must avoid duplicate visible task entries while preserving the history of every scheduled occurrence.

#### Notification processing

Use background processing rather than relying on a user having the application open.

The scheduler should:

* Identify scheduled occurrences.
* Determine which notifications are due.
* Deliver notifications according to item and user preferences.
* Avoid duplicate delivery caused by retries or worker restarts.
* Respect notification opt-outs and quiet hours.
* Preserve the distinction between schedule state and notification state.

#### Security and data ownership

* Enforce personal/shared visibility on the backend, not only in the frontend.
* Validate ownership and permissions for every relevant operation.
* Never expose private information through shared records or linked content without explicit user action.
* Keep authentication and authorization centralized.

---

## 11. Development Phases

#### MVP / Phase 1

* Authentication and multi-user support.
* Administrator and standard user roles.
* Personal/shared ownership.
* Dashboard.
* Todo lists and recurring tasks.
* Task completion history.
* Calendar.
* Household knowledge base.
* Personal routines.
* Notification infrastructure.

#### Phase 2

* Shopping lists.
* Simple household inventory.
* Equipment registry.
* Maintenance history.
* Global search.
* Activity history.
* Important dates and expiration tracking.

#### Phase 3

* TMDB integration.
* Watchlists.
* Bills and subscriptions.
* Additional household tracking.

#### Future

* Pet care enhancements.
* Vehicle tracking.
* Gift lists.
* Project tracker.
* Memory journal.
* Slideshow and scrapbook generation.
* Document storage.
* Additional integrations.

---

## 12. Open Questions for Further Specification

_Note, 2026-12-25: many of these were settled while the first version was built. The answers are in the
[sprint records](archive/sprints/README.md); questions that are still open are in [DECISIONS.md](DECISIONS.md)._

These are decisions that still need to be made before or during detailed technical planning.

#### Users and ownership

* How should shared content assigned to a removed user be handled?

#### Tasks and recurrence

* What should the default notification configuration be for new tasks?
* Should tasks support multiple reminder times by default?
* How should users handle a recurring task they intentionally want to skip?
* Should individual occurrences be manually rescheduled without changing the recurring schedule?
* How should users distinguish between skipping an occurrence and completing it?

#### Notifications

* Should notifications go to the creator, assigned user, or both?
* Should shared reminders be sent to every household member or only relevant users?
* What should the default quiet hours be?
* How should missed notifications be handled if a device is offline?

#### Calendar

* Should calendar events support assignments?
* Should calendar events be convertible into tasks?
* Should the application eventually support external calendar integrations?

#### Knowledge base

* Which rich-text editing capabilities are necessary for the initial release?
* What file types and attachment limits should be supported?
* Should pages support version history?

#### Technical implementation

* Which frontend and backend frameworks should be selected?
* How should uploaded files be stored and backed up?
* What should the initial backup and restore workflow look like?
* What timezone should household-level recurring schedules use when users have different local timezones?

---

## 13. Finalized Product Principles

1. The dashboard is the primary daily interface.
2. The application should reduce mental overhead, not create more administrative work.
3. Mobile usability and quick interactions are essential.
4. Support multiple users from the beginning.
5. Personal and shared are the only initial visibility levels.
6. Shared content can be assigned without changing ownership.
7. Never silently expose private information.
8. Recurring tasks follow fixed calendar schedules, not completion-based schedules.
9. Completing a recurring task late never shifts its future schedule.
10. Monthly recurrence on a nonexistent date uses the final day of that month.
11. Every scheduled task occurrence generates its configured notification when notifications are enabled, regardless of prior completion.
12. Disabling task notifications does not disable recurrence, due dates, or completion tracking.
13. Every due or overdue task appears in the dashboard’s Tasks Due section, whether or not its notifications are on. A task with a date and no time is due all that day.
14. Missed recurring occurrences are consolidated into one visible task representation while retaining occurrence history.
15. Task completion history is preserved independently of activity-log retention.
16. The knowledge base should be flexible and easy to use.
17. Household inventory should remain lightweight and avoid constant upkeep.
18. Household maintenance should build on the existing task system.
19. The application should be a modular monolith rather than a collection of microservices.
20. Additional modules should be introduced in phases rather than overloading the initial release.
21. Features should be evaluated by whether they meaningfully improve everyday household management.
22. Simplicity and actual daily usefulness take priority over feature count.

---

## 14. Cross-Cutting Requirements

_Moved here from the old backlog on 2026-12-25._

Track these with the owning feature rather than as separate product silos:

- Personal/shared visibility and server-side authorization apply to every content module.
- On account removal, hide personal content from everyone until restoration or retention expiry; delete it at expiry. Shared content remains available throughout.
- Keep common actions fast on mobile and avoid burdensome setup or upkeep.
- Use a modular monolith and preserve the PostgreSQL boundary; do not introduce microservices without a specific need.
- Keep task completion history independent from configurable activity-log retention.
- Support backups, tested restores, secure updates, and useful privacy-conscious logs as the application grows.
- Do not describe the app as production-ready or publicly deployable until Security Foundation D is complete.
