# Changelog

All notable changes to Household Hub, newest first, written for people who use it.
This project uses [semantic versioning](https://semver.org).

<!--
Each release gets a section like this. Leave out empty subsections.

## [1.3.0] - YYYY-MM-DD

### Added

- Login page with email and password

### Changed

### Fixed

### Removed
-->

## [0.4.1] - Pending release

### Fixed

- The Notifications page shows the 10 latest reminders, with "All reminders" for the rest
- A screen you come back to shows what changed on another device
- A list item that could not be saved stays listed, so you can try again or remove it
- Saved pictures and files show sooner when the server stops answering

## [0.4.0] - 2027-01-02

### Added

- Simple lists, such as a grocery list: type on the line, tick items off, and clear what is ticked
- "Keep a copy on this device", on the account page, to read your dashboard, lists, calendar, pages and routines with no connection
- An "Offline" banner and notice when the server cannot be reached

### Changed

- A late task says how often it was missed and how long ago, such as "Missed 2 times · 1 day ago"

### Fixed

- Complete keeps you on the same screen and in the same place, also for repeating tasks

## [0.3.0] - Pending release

### Added

- A "Keep me signed in on this device" box, ticked by default. A ticked device is signed out only after 90 days without use, or a year after signing in

### Changed

- The shortest password is now 12 characters instead of 15, and common passwords are refused
- Administrators enter their password to invite or restore an account

### Fixed

- New styles show straight after an update, without a hard reload
- After signing out, the browser no longer shows private pages or files it had kept

## [0.2.0] - 2026-12-26

### Added

- Reminders through your own ntfy server, alongside push notifications
- A back button and clickable breadcrumbs on pages below a section
- A "Saved" confirmation after saving settings
- Quick add buttons for a task, event, page or routine on the dashboard
- A view inside the app for images, with a way back

### Changed

- The dashboard starts with what is due, without the large welcome card
- The dashboard shows every due task, with or without a reminder
- A knowledge page shows only its text, files and related pages. Adding files, linking pages and deleting are under Edit page
- The save button on settings is grey until something changes

### Fixed

- A task with a date and no time no longer shows midnight or counts as late on its own day
- Opening an image in the installed iPhone app no longer traps you

## Before versioning

Household Hub had no version numbers until December 2026. Earlier changes were not recorded by version.
By then it had accounts, task lists with repeating tasks, a knowledge base with images and PDFs, a shared calendar, routines,
reminders with push notifications, encrypted backups, and a Portainer stack.
