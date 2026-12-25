# Household Hub

A self-hosted household management app with a hardened Docker foundation, account lifecycle controls, a responsive app shell with PWA install metadata, and personal/shared lists with fixed-calendar recurring tasks, durable occurrence history, a household knowledge base, a shared calendar, personal routines, and reminders in the app and as push notifications.

## Run locally

Requirements: Docker Desktop with the Linux container engine running and Docker Compose v2.

Create separate local database credentials (keep them private and out of source control):

```powershell
./scripts/Initialize-LocalSecrets.ps1
```

Start the app and PostgreSQL with a loopback-only development port:

```powershell
docker compose -f compose.yaml -f compose.dev.yaml up --build -d
```

On a fresh volume, PostgreSQL creates the restricted `householdhub_app` role and applies all schema migrations during initialization. For an existing database volume, run the idempotent role upgrade once before starting the app with the new configuration:

```powershell
docker compose -f compose.yaml up -d db
./scripts/Initialize-DatabaseRoles.ps1
docker compose -f compose.yaml -f compose.dev.yaml up --build -d
```

For an existing database volume, apply any missing schema migrations as the database administrator after starting the database. Keep the existing PostgreSQL volume:

```powershell
./scripts/Initialize-AuthSchema.ps1
```

The script is safe to rerun. It applies migrations `001` through `005`, then `007` through `012`, in order as the PostgreSQL bootstrap role; the application role cannot create schema objects. The app detects the schema on the next request, so a restart is not needed. First-run setup is available only until the first administrator is created. The form asks for a setup code, so that nobody else can claim a new installation: run `docker compose logs app` on the server and use the newest **Setup code**. It changes when the app restarts. Choose a unique email and a passphrase of at least 15 characters. Administrators can issue seven-day enrollment codes at `/admin/accounts`; share codes out of band. Claiming a code signs the member in. The same page lists accounts, supports account removal/restoration, and sets the recovery window (default 30 days). Changes to the recovery window apply to future removals; existing removal deadlines stay fixed. Removal revokes sessions and blocks login. An administrator can restore an account before its deadline, and the member must start a new session. Expired removed accounts are purged by a background job and when an administrator opens the account list. Personal lists are hidden during recovery and purged with their tasks and completion history at expiry; shared lists and tasks remain. Session cookies are HttpOnly and SameSite=Strict. They are Secure over HTTPS; the LAN overlay disables the Secure attribute only for its explicitly enabled HTTP mode.

Signed-in members use `/lists` to create personal or shared task lists and manage one-time and recurring tasks. Daily, weekly, monthly, yearly, and custom interval schedules are anchored to their original local calendar date and optional time. The interval input appears only for custom every-N schedules; the fixed cadences use an interval of one. Monthly and yearly dates clamp to the final day without drifting. Daylight-saving gaps move to the first valid local time; overlaps use the earlier instant. A background worker stores each occurrence independently with completion history, and the UI consolidates missed occurrences into one task row. Task details show schedule history and completion actors. Task priority appears as a labeled colored pill in task rows and details. Configure `HouseholdTimeZone` (default `America/Indianapolis`) for new one-time tasks; recurring schedules retain the timezone saved with their rule. The reminder checkbox on a task turns on its reminder and shows it under Tasks due on the dashboard.

Members use `/pages` for household instructions and references. Pages are personal or shared, with an optional category, search, simple formatting (Markdown with toolbar buttons and a preview), and links to other pages. Any member can edit or delete a shared page; only its creator can change whether it is shared. If two people edit the same page, the later save is held with a warning so it cannot silently replace the newer version. Task details have a page picker. Linking a personal page from a shared task or page asks the owner to share it first, and a page made personal later disappears from other members' links. Version history is not available yet.

A saved page can hold JPEG, PNG, WebP, and GIF images and PDFs, up to 10 MB each and 2 GB for the whole household. The app checks each file's contents, not its name. While editing, **Insert image** places one of the page's images in the text. Files follow their page: only members who can open the page can open its files, and any member can add or remove files on a shared page. Removing a file or deleting its page also deletes the stored contents. Images are stored without the details cameras add, such as where a photo was taken; only the orientation and color information needed to show them is kept. PDFs are stored unchanged. Files are not scanned for malware. They are stored in the `page_files` volume, outside the database, so back up both with `scripts/db_backup.py`. If the reverse proxy limits request sizes, allow at least 11 MB for `/pages/`.

Members use `/calendar` for personal and shared events, as a month or a 30-day list. Events can be all-day, timed, or span several days, and can repeat on the same schedules as tasks. A single date of a repeating event can be removed and put back; other edits apply to every date. Repeating events keep their local time across daylight-saving changes, and each event keeps the time zone it was entered in. Any member can edit or delete a shared event; only its creator can change whether it is shared. Events can link to tasks, and a link shows only to members who can open both sides. The dashboard shows today's events and the next seven days.

Tasks, events, and routines can each have a reminder. Tasks and events are reminded at their time, 15 minutes, 1 hour, or 1 day before (events also 1 week before), or at a chosen time when they have only a date. Routines are reminded on chosen weekdays while unfinished. Shared events remind everyone; shared tasks remind the assignee, or whoever added the task. Due reminders appear on the dashboard and under `/notifications`, where each member chooses what to be reminded about, sets quiet hours, and manages devices. See the [sprint record](docs/archive/sprints/reminders-and-notifications.md) for the exact rules.

Existing installations must rerun `Initialize-AuthSchema.ps1` after updating. There is no migration `006`; the unreleased reminder draft that used it became `012`.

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

If the administrator account is lost, an operator with Docker host access can run `./scripts/Reopen-FirstAdminSetup.ps1`. After typing `RESET ADMIN`, it revokes administrator sessions and credentials, demotes those accounts to locked standard accounts with reserved email addresses, then allows first-run setup again with a new setup code from `docker compose logs app`. Household data and list ownership are retained; personal lists remain private to the locked accounts until an operator performs a separate recovery. The original email address can be used for the new administrator. This recovery path is intentionally out-of-band and must only be used by a trusted host operator.

The existing `db_password.txt` remains the PostgreSQL bootstrap/admin credential. The application receives only `db_app_password.txt` and connects as `householdhub_app`. Existing `postgres_data` is retained; do not remove it as part of this upgrade. The runtime role can connect and use the application schema, but cannot create schema objects. Schema changes must be applied by a controlled administrative migration step.

Compose builds the PostgreSQL service from `Dockerfile.postgres`, which uses the official PostgreSQL 18 Trixie image and replaces its bundled `gosu` with an upstream-source build using the current pinned Go toolchain. Keep the custom image build in CI so its OS and Go components are scanned together.

Open <http://localhost:8081>. The host port is bound to loopback and can be changed in `compose.dev.yaml`; the final `8080` remains the app's internal container port. Check liveness at `/health/live` and readiness (including the database connection) at `/health/ready`.

To access the app from devices on your LAN without HTTPS, bind it to the host's LAN IPv4 address with the LAN overlay. This enables HTTP form submissions and non-Secure session cookies for that deployment; HTTPS requests still use Secure cookies. Keep the app on a trusted private network and choose the host's LAN address explicitly:

```powershell
$env:LAN_BIND_IP = '192.168.1.20' # replace with this computer's LAN IPv4 address
docker compose -f compose.yaml -f compose.lan.yaml up --build -d
```

Then open `http://192.168.1.20:8081` from a LAN device. The app continues to require matching same-origin requests and account authentication. The base Compose deployment still requires a trusted HTTPS reverse proxy; the LAN overlay is an explicit opt-in for private networks.

Stop LAN mode with `docker compose -f compose.yaml -f compose.lan.yaml down`.

Stop the containers with `docker compose -f compose.yaml -f compose.dev.yaml down`. Persistent data remains in the named `postgres_data` and `page_files` volumes. To remove them and all household data, use `docker compose -f compose.yaml -f compose.dev.yaml down -v`.

If the database repeatedly fails during its first start with data-directory ownership errors, the existing volume may have been initialized partially. For this new, empty installation, stop the stack and remove its volumes with `docker compose -f compose.yaml -f compose.dev.yaml down -v`, then start it again. This permanently deletes any data already stored in this stack.

## Run on a server with Portainer

Every merge to `main` that passes all checks publishes private images to the GitHub container registry. [Running Household Hub in Portainer](docs/portainer.md) explains how to run them from a stack, without a copy of this repository or the PowerShell scripts.

## Reverse proxy deployment

The base Compose file publishes no host ports. Connect the app to the existing reverse proxy's Docker network by setting `PROXY_NETWORK` to its name and `PROXY_NETWORK_EXTERNAL=true`, then deploy with `docker compose up -d --build`. The database remains exclusively on the internal backend network. Terminate HTTPS at the proxy and configure the proxy to forward to `app:8080`.

Production requires an explicit trusted-proxy address or CIDR. Set `TRUSTED_PROXY_IPS` to the reverse proxy container's fixed IP, or `TRUSTED_PROXY_CIDRS` to the narrow Docker subnet containing only trusted proxy addresses. The app accepts only one `X-Forwarded-For`/`X-Forwarded-Proto` hop from those configured sources and uses the forwarded client IP for login throttling; it ignores forwarded host headers. Production startup fails when neither setting is provided. Keep the proxy's address stable or set a narrow subnet that contains it.

With Caddy, `reverse_proxy app:8080` supplies `X-Forwarded-For` and `X-Forwarded-Proto` by default. Configure the Caddy container's address/CIDR in the Household Hub environment. If Caddy itself sits behind a CDN or another proxy, configure Caddy's own trusted proxies so its forwarded client address is authoritative. See [Caddy's reverse_proxy header behavior](https://caddyserver.com/docs/caddyfile/directives/reverse_proxy) and [ASP.NET Core trusted proxy configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0).

This is not a public-release security sign-off. Follow [Before Household Hub goes on the public internet](docs/security/go-live.md), which has the steps and scripts for the checks below. See also [Operations](docs/security/operations.md) for backups, updates, and incidents, and [Security checks for every release](docs/security/release-checks.md). Before public exposure, an operator must verify the following on the target host; Compose validation and CI cannot establish these host-specific facts:

- The reverse proxy redirects HTTP to HTTPS, has valid certificates, enforces modern TLS, and forwards only the expected host and scheme.
- The app trusts forwarded headers only from the actual proxy address/network; no arbitrary forwarded headers are trusted.
- Host firewall rules block unrelated LAN access to the app/database and prevent containers from reaching unrelated LAN or metadata services.
- Network isolation has been exercised from a public connection, an unrelated container, the app container, the database container, and a LAN device.
- An encrypted backup has been copied off-host and restored into a disposable environment, with application data verified afterward.
- Foundation B authentication/authorization, Foundation C automated security assurance, and all Foundation D checks in `SECURITY-SPEC.md` are complete before production exposure.

Range settings wider than `/12` (IPv4) or `/48` (IPv6) in `TRUSTED_PROXY_CIDRS` stop the app from starting.

See `scripts/README.md` for backup, restore, and recovery-key handling.
