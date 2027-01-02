# Household Hub

A self-hosted household app for tasks, calendar, routines, reminders and a shared knowledge base.

## Features

- Personal and shared task lists, with one-time and repeating tasks and a history of every occurrence
- Simple lists for things like groceries
- An optional copy on your own device, to read with no connection (needs HTTPS)
- A shared calendar with month and list views
- Knowledge base pages with links, images and PDFs
- Private routines that reset by themselves
- Reminders in the app, as push notifications, and through your own ntfy server
- Accounts for each household member, by invitation, with an option to stay signed in on your own devices
- A layout for phones and computers that can be installed on the home screen

## Requirements

- Docker with the Linux container engine and Docker Compose v2, such as Docker Desktop
- PowerShell 7 for the set-up scripts. The [Portainer stack](docs/portainer.md) does not need it.

## Installation

To run the app on a server from published images, follow [Running Household Hub in Portainer](docs/portainer.md).
To build and run it from this repository:

Create separate local database credentials (keep them private and out of source control):

```powershell
./scripts/Initialize-LocalSecrets.ps1
```

Start the app and PostgreSQL with a loopback-only development port:

```powershell
docker compose -f compose.yaml -f compose.dev.yaml up --build -d
```

Open <http://localhost:8081>. The host port is bound to loopback and can be changed in `compose.dev.yaml`; the final `8080` remains the app's internal container port. Check liveness at `/health/live` and readiness (including the database connection) at `/health/ready`.

The first visit asks for a setup code: run `docker compose logs app` and use the newest **Setup code**.
[Running your own installation](docs/self-hosting.md) covers the first administrator, updating an existing installation,
recovery, access from other devices at home and a reverse proxy.

Stop the containers with `docker compose -f compose.yaml -f compose.dev.yaml down`. Persistent data remains in the named `postgres_data` and `page_files` volumes. To remove them and all household data, use `docker compose -f compose.yaml -f compose.dev.yaml down -v`.

## Usage

### Lists and tasks

Signed-in members use `/lists` to create personal or shared task lists and manage one-time and recurring tasks. Daily, weekly, monthly, yearly, and custom interval schedules are anchored to their original local calendar date and optional time. The interval input appears only for custom every-N schedules; the fixed cadences use an interval of one. Monthly and yearly dates clamp to the final day without drifting. Daylight-saving gaps move to the first valid local time; overlaps use the earlier instant. A background worker stores each occurrence independently with completion history, and the UI consolidates missed occurrences into one task row. Task details show schedule history and completion actors. Task priority appears as a labeled colored pill in task rows and details. Configure `HouseholdTimeZone` (default `America/Indianapolis`) for new one-time tasks; recurring schedules retain the timezone saved with their rule. The reminder checkbox on a task turns on its reminder and shows it under Tasks due on the dashboard.

### Knowledge base pages

Members use `/pages` for household instructions and references. Pages are personal or shared, with an optional category, search, simple formatting (Markdown with toolbar buttons and a preview), and links to other pages. Any member can edit or delete a shared page; only its creator can change whether it is shared. If two people edit the same page, the later save is held with a warning so it cannot silently replace the newer version. Task details have a page picker. Linking a personal page from a shared task or page asks the owner to share it first, and a page made personal later disappears from other members' links. Version history is not available yet.

A page shows only what it holds. **Edit page** is where files are added and removed, other pages are linked, and the page is deleted. **Add images** there opens a dialog. A page can hold JPEG, PNG, WebP, and GIF images and PDFs, up to 10 MB each and 2 GB for the whole household. The app checks each file's contents, not its name. While editing, **Insert image** places one of the page's images in the text. Files follow their page: only members who can open the page can open its files, and any member can add or remove files on a shared page. Removing a file or deleting its page also deletes the stored contents. Images are stored without the details cameras add, such as where a photo was taken; only the orientation and color information needed to show them is kept. PDFs are stored unchanged. Files are not scanned for malware. They are stored in the `page_files` volume, outside the database, so back up both with `scripts/db_backup.py`. If the reverse proxy limits request sizes, allow at least 11 MB for `/pages/`.

### Calendar

Members use `/calendar` for personal and shared events, as a month or a 30-day list. Events can be all-day, timed, or span several days, and can repeat on the same schedules as tasks. A single date of a repeating event can be removed and put back; other edits apply to every date. Repeating events keep their local time across daylight-saving changes, and each event keeps the time zone it was entered in. Any member can edit or delete a shared event; only its creator can change whether it is shared. Events can link to tasks, and a link shows only to members who can open both sides. The dashboard shows today's events and the next seven days.

### Reminders

The dashboard lists every due and overdue task, with or without a reminder. A task with a date and no time is due all that day.

Tasks, events, and routines can each have a reminder. Tasks and events are reminded at their time, 15 minutes, 1 hour, or 1 day before (events also 1 week before), or at a chosen time when they have only a date. Routines are reminded on chosen weekdays while unfinished. Shared events remind everyone; shared tasks remind the assignee, or whoever added the task. Due reminders appear on the dashboard and under `/notifications`, where each member chooses what to be reminded about, sets quiet hours, and manages devices. See the [sprint record](docs/archive/sprints/reminders-and-notifications.md) for the exact rules.

### Reading without a connection

On the account page, "Keep a copy on this device" saves your dashboard, lists, calendar, pages and routines, including your personal ones. Images and files are kept once you have opened them. The copy is read only. It is erased when you sign out, when the server no longer accepts the device, and after 30 days without reaching the server. A lost device that stays offline cannot be erased from elsewhere, so use it only with a screen lock. It needs HTTPS.

## Configuration

| Setting | Purpose |
| --- | --- |
| `HouseholdTimeZone` | App setting for the household's time zone. The default is `America/Indianapolis`. In the Portainer stack, set `TIME_ZONE`. |
| `LAN_BIND_IP` | The address to use with `compose.lan.yaml`. See [Access from your home network](docs/self-hosting.md#access-from-your-home-network). |
| `PROXY_NETWORK`, `PROXY_NETWORK_EXTERNAL` | The reverse proxy's Docker network. See [Reverse proxy deployment](docs/self-hosting.md#reverse-proxy-deployment). |
| `TRUSTED_PROXY_IPS`, `TRUSTED_PROXY_CIDRS` | The reverse proxy's address or narrow network, required in production. |

The Portainer stack has its own [list of settings](docs/portainer.md#install).

### Push notifications

Reminders work in the app without any setup. To also send them to phones and computers, create a push key once, giving a contact address for the push services:

```powershell
./scripts/New-PushKey.ps1 -Contact 'mailto:you@example.com'
```

Then add `compose.push.yaml` every time you start the app, next to the files you already use:

```powershell
docker compose -f compose.yaml -f compose.dev.yaml -f compose.push.yaml up --build -d
```

The key is stored in `secrets/push_key.txt` and reaches only the app, as a file. Keep a private copy: with a different key, every device has to be turned on again. Without the overlay the app runs normally and `/notifications` says that push is not set up.

Each member then opens **Notifications** on each device and chooses **Turn on for this device**. Browsers allow this only over HTTPS or on `localhost`. On an iPhone or iPad, first add Household Hub to the Home Screen from Safari's Share menu and open it from there. **Send a test** checks a device at once.

The app needs outbound HTTPS to the push services of the browsers in use: `*.push.apple.com` (Safari), `fcm.googleapis.com` (Chrome), `*.push.services.mozilla.com` (Firefox), and `*.notify.windows.com` (Edge). It refuses any other address. Messages are encrypted and say only what kind of reminder is due.

### ntfy

Reminders can also go through your own [ntfy](https://ntfy.sh) server, with or without push notifications. No key or restart is needed.

1. An administrator opens **Household accounts → Set up notifications through ntfy** and enters the server's address. An address on the home network works, such as `http://192.168.1.20:8080`. If the server needs an access token, use one that may write to every member's topic.
2. Each member subscribes to a topic in the ntfy app, enters the same topic under **Notifications**, and chooses **Send a test**.

The same reminders and quiet hours apply as for push, and the messages say only what kind of reminder is due. The app container must be able to reach the server. Only an administrator can choose the server, and redirects are not followed. The access token is kept in the database, so it is also in backups.

## Development

This project follows [dev-standards](https://github.com/DeathScytheCoding/dev-standards).
See `AGENTS.md` for how work is planned, written and released here, and [Running the tests](docs/testing.md) for the container tests.

| Task | Command |
| --- | --- |
| Run tests | `dotnet test tests/recurrence-checks/HouseholdHub.RecurrenceChecks.csproj -c Release` and the others in [Running the tests](docs/testing.md) |
| Format | `python scripts/code_style.py format` |
| Lint | `python scripts/code_style.py check` |

## Changelog

See [CHANGELOG.md](CHANGELOG.md).

## License

[GNU General Public License, version 3](LICENSE).
