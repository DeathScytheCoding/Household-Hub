# Household Hub

A self-hosted household management app with a hardened Docker foundation, account lifecycle controls, a responsive app shell with PWA install metadata, personal/shared lists, fixed-calendar recurring tasks, durable occurrence history, and task reminders with minimal Web Push delivery. Calendar and wiki remain future work.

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

On a fresh volume, PostgreSQL creates the restricted `householdhub_app` role and applies migrations `001` through `006` during initialization. For an existing database volume, run the idempotent role upgrade once before starting the app with the new configuration:

```powershell
docker compose -f compose.yaml up -d db
./scripts/Initialize-DatabaseRoles.ps1
docker compose -f compose.yaml -f compose.dev.yaml up --build -d
```

For an existing database volume, apply any missing schema migrations as the database administrator after starting the database. Keep the existing PostgreSQL volume:

```powershell
./scripts/Initialize-AuthSchema.ps1
```

The script is safe to rerun. It applies migrations `001` through `006` in order as the PostgreSQL bootstrap role; the application role cannot create schema objects. The app detects the schema on the next request, so a restart is not needed. First-run setup is available only until the first administrator is created. Choose a unique email and a passphrase of at least 15 characters. Administrators can issue seven-day enrollment codes at `/admin/accounts`; share codes out of band. Claiming a code signs the member in. The same page lists accounts, supports account removal/restoration, and sets the recovery window (default 30 days). Changes to the recovery window apply to future removals; existing removal deadlines stay fixed. Removal revokes sessions and blocks login. An administrator can restore an account before its deadline, and the member must start a new session. Expired removed accounts are purged by a background job and when an administrator opens the account list. Personal lists are hidden during recovery and purged with their tasks and completion history at expiry; shared lists and tasks remain. Session cookies are HttpOnly and SameSite=Strict. They are Secure over HTTPS; the LAN overlay disables the Secure attribute only for its explicitly enabled HTTP mode.

Signed-in members use `/lists` to create personal or shared task lists and manage one-time and recurring tasks. Daily, weekly, monthly, yearly, and custom interval schedules are anchored to their original local calendar date and optional time. The interval input appears only for custom every-N schedules; the fixed cadences use an interval of one. Monthly and yearly dates clamp to the final day without drifting. Daylight-saving gaps move to the first valid local time; overlaps use the earlier instant. A background worker stores each occurrence independently with completion history, and the UI consolidates missed occurrences into one task row. Task details show schedule history and completion actors. Task priority appears as a labeled colored pill in task rows and details. Configure `HouseholdTimeZone` (default `America/Indianapolis`) for new one-time tasks; recurring schedules retain the timezone saved with their rule. Task reminders are opt-in. Timed tasks can remind at due time or 15 minutes, 1 hour, or 1 day before; date-only reminders default to 9:00 AM in the task schedule timezone and allow a custom local time. Dashboard Tasks Due continues to hide tasks with reminders turned off. Dedicated task/wiki page relationships remain deferred until the knowledge base can provide page visibility checks.

### Private Web Push setup and test

Web Push is optional until the three VAPID values are configured. Generate a P-256 key pair with a contact subject and keep the generated `.env.vapid` file private and out of source control:

```powershell
./scripts/New-VapidKeys.ps1 -Subject 'mailto:you@example.com'
```

Use the configuration only in the existing private environment. For the development overlay, load it with `docker compose --env-file .env.vapid -f compose.yaml -f compose.dev.yaml up --build -d`. This keeps the development binding loopback-only. For an already configured private HTTPS reverse proxy, pass the same environment values to the app without changing its network exposure. Keep the private key stable; devices subscribe against its matching public key.

On iPhone, open the existing private HTTPS address in Safari, add Household Hub to the Home Screen, launch that installed app, sign in, and enable push in Account. Create a personal test task due a minute or two ahead with reminders enabled and “At due time” selected. Close the app, wait for the generic notification, tap it, and confirm the authorized task opens. The lock-screen text is generic. Account shows current-browser permission plus each server-registered device’s subscription and last push-service outcome; “accepted” means the provider accepted the push, not that the phone displayed it. Do not expose the app publicly for this test.

If the administrator account is lost, an operator with Docker host access can run `./scripts/Reopen-FirstAdminSetup.ps1`. After typing `RESET ADMIN`, it revokes administrator sessions and credentials, demotes those accounts to locked standard accounts with reserved email addresses, then allows first-run setup again. Household data and list ownership are retained; personal lists remain private to the locked accounts until an operator performs a separate recovery. The original email address can be used for the new administrator. This recovery path is intentionally out-of-band and must only be used by a trusted host operator.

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

Stop the containers with `docker compose -f compose.yaml -f compose.dev.yaml down`. Persistent PostgreSQL data remains in the named `postgres_data` volume. To remove it and all household data, use `docker compose -f compose.yaml -f compose.dev.yaml down -v`.

If the database repeatedly fails during its first start with data-directory ownership errors, the existing volume may have been initialized partially. For this new, empty installation, stop the stack and remove its volumes with `docker compose -f compose.yaml -f compose.dev.yaml down -v`, then start it again. This permanently deletes any data already stored in this stack.

## Reverse proxy deployment

The base Compose file publishes no host ports. Connect the app to the existing reverse proxy's Docker network by setting `PROXY_NETWORK` to its name and `PROXY_NETWORK_EXTERNAL=true`, then deploy with `docker compose up -d --build`. The database remains exclusively on the internal backend network. Terminate HTTPS at the proxy and configure the proxy to forward to `app:8080`.

Production requires an explicit trusted-proxy address or CIDR. Set `TRUSTED_PROXY_IPS` to the reverse proxy container's fixed IP, or `TRUSTED_PROXY_CIDRS` to the narrow Docker subnet containing only trusted proxy addresses. The app accepts only one `X-Forwarded-For`/`X-Forwarded-Proto` hop from those configured sources and uses the forwarded client IP for login throttling; it ignores forwarded host headers. Production startup fails when neither setting is provided. Keep the proxy's address stable or set a narrow subnet that contains it.

With Caddy, `reverse_proxy app:8080` supplies `X-Forwarded-For` and `X-Forwarded-Proto` by default. Configure the Caddy container's address/CIDR in the Household Hub environment. If Caddy itself sits behind a CDN or another proxy, configure Caddy's own trusted proxies so its forwarded client address is authoritative. See [Caddy's reverse_proxy header behavior](https://caddyserver.com/docs/caddyfile/directives/reverse_proxy) and [ASP.NET Core trusted proxy configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0).

This is a development foundation, not a public-release security sign-off. Before public exposure, an operator must verify the following on the target host; Compose validation and CI cannot establish these host-specific facts:

- The reverse proxy redirects HTTP to HTTPS, has valid certificates, enforces modern TLS, and forwards only the expected host and scheme.
- The app trusts forwarded headers only from the actual proxy address/network; no arbitrary forwarded headers are trusted.
- Host firewall rules block unrelated LAN access to the app/database and prevent containers from reaching unrelated LAN or metadata services.
- Network isolation has been exercised from a public connection, an unrelated container, the app container, the database container, and a LAN device.
- An encrypted backup has been copied off-host and restored into a disposable environment, with application data verified afterward.
- Foundation B authentication/authorization, Foundation C automated security assurance, and all Foundation D checks in `SECURITY-SPEC.md` are complete before production exposure.

See `scripts/README.md` for backup, restore, and recovery-key handling.
