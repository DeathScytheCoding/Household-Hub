# Running your own installation

This covers an installation that is built from this repository with Docker Compose. Start with [Installation](../README.md#installation).
For published images, see [Running Household Hub in Portainer](portainer.md) instead.

## First start and updates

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

The script is safe to rerun. It applies migrations `001` through `005`, then `007` through `014`, in order as the PostgreSQL bootstrap role; the application role cannot create schema objects. The app detects the schema on the next request, so a restart is not needed. First-run setup is available only until the first administrator is created. The form asks for a setup code, so that nobody else can claim a new installation: run `docker compose logs app` on the server and use the newest **Setup code**. It changes when the app restarts. Choose a unique email and a password of at least 12 characters. Common passwords are refused. A ticked **Keep me signed in on this device** box keeps a device signed in until it goes unused for 90 days, for a year at most; untick it on a borrowed computer. Administrators can issue seven-day enrollment codes at `/admin/accounts`; share codes out of band. Claiming a code signs the member in. The same page lists accounts, supports account removal/restoration, and sets the recovery window (default 30 days). Changes to the recovery window apply to future removals; existing removal deadlines stay fixed. Removal revokes sessions and blocks login. An administrator can restore an account before its deadline, and the member must start a new session. Expired removed accounts are purged by a background job and when an administrator opens the account list. Personal lists are hidden during recovery and purged with their tasks and completion history at expiry; shared lists and tasks remain. Session cookies are HttpOnly and SameSite=Strict. They are Secure over HTTPS; the LAN overlay disables the Secure attribute only for its explicitly enabled HTTP mode.

Existing installations must rerun `Initialize-AuthSchema.ps1` after updating. There is no migration `006`; the unreleased reminder draft that used it became `012`.

## Lost administrator account

If the administrator account is lost, an operator with Docker host access can run `./scripts/Reopen-FirstAdminSetup.ps1`. After typing `RESET ADMIN`, it revokes administrator sessions and credentials, demotes those accounts to locked standard accounts with reserved email addresses, then allows first-run setup again with a new setup code from `docker compose logs app`. Household data and list ownership are retained; personal lists remain private to the locked accounts until an operator performs a separate recovery. The original email address can be used for the new administrator. This recovery path is intentionally out-of-band and must only be used by a trusted host operator.

## Database credentials and image

The existing `db_password.txt` remains the PostgreSQL bootstrap/admin credential. The application receives only `db_app_password.txt` and connects as `householdhub_app`. Existing `postgres_data` is retained; do not remove it as part of this upgrade. The runtime role can connect and use the application schema, but cannot create schema objects. Schema changes must be applied by a controlled administrative migration step.

Compose builds the PostgreSQL service from `Dockerfile.postgres`, which uses the official PostgreSQL 18 Trixie image and replaces its bundled `gosu` with an upstream-source build using the current pinned Go toolchain. Keep the custom image build in CI so its OS and Go components are scanned together.

## Access from your home network

To access the app from devices on your LAN without HTTPS, bind it to the host's LAN IPv4 address with the LAN overlay. This enables HTTP form submissions and non-Secure session cookies for that deployment; HTTPS requests still use Secure cookies. Keep the app on a trusted private network and choose the host's LAN address explicitly:

```powershell
$env:LAN_BIND_IP = '192.168.1.20' # replace with this computer's LAN IPv4 address
docker compose -f compose.yaml -f compose.lan.yaml up --build -d
```

Then open `http://192.168.1.20:8081` from a LAN device. The app continues to require matching same-origin requests and account authentication. The base Compose deployment still requires a trusted HTTPS reverse proxy; the LAN overlay is an explicit opt-in for private networks.

Stop LAN mode with `docker compose -f compose.yaml -f compose.lan.yaml down`.

## Problems on the first start

If the database repeatedly fails during its first start with data-directory ownership errors, the existing volume may have been initialized partially. For this new, empty installation, stop the stack and remove its volumes with `docker compose -f compose.yaml -f compose.dev.yaml down -v`, then start it again. This permanently deletes any data already stored in this stack.

## Run on a server with Portainer

Private images are published to the GitHub container registry: `latest` when `development` is merged into `main` with a new version number, and `nightly` for merges into `development`. [Running Household Hub in Portainer](portainer.md) explains how to run them from a stack, without a copy of this repository or the PowerShell scripts.

## Reverse proxy deployment

The base Compose file publishes no host ports. Connect the app to the existing reverse proxy's Docker network by setting `PROXY_NETWORK` to its name and `PROXY_NETWORK_EXTERNAL=true`, then deploy with `docker compose up -d --build`. The database remains exclusively on the internal backend network. Terminate HTTPS at the proxy and configure the proxy to forward to `app:8080`.

Production requires an explicit trusted-proxy address or CIDR. Set `TRUSTED_PROXY_IPS` to the reverse proxy container's fixed IP, or `TRUSTED_PROXY_CIDRS` to the narrow Docker subnet containing only trusted proxy addresses. The app accepts only one `X-Forwarded-For`/`X-Forwarded-Proto` hop from those configured sources and uses the forwarded client IP for login throttling; it ignores forwarded host headers. Production startup fails when neither setting is provided. Keep the proxy's address stable or set a narrow subnet that contains it.

With Caddy, `reverse_proxy app:8080` supplies `X-Forwarded-For` and `X-Forwarded-Proto` by default. Configure the Caddy container's address/CIDR in the Household Hub environment. If Caddy itself sits behind a CDN or another proxy, configure Caddy's own trusted proxies so its forwarded client address is authoritative. See [Caddy's reverse_proxy header behavior](https://caddyserver.com/docs/caddyfile/directives/reverse_proxy) and [ASP.NET Core trusted proxy configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0).

This is not a public-release security sign-off. Follow [Before Household Hub goes on the public internet](security/go-live.md), which has the steps and scripts for the checks below. See also [Operations](security/operations.md) for backups, updates, and incidents, and [Security checks for every release](security/release-checks.md). Before public exposure, an operator must verify the following on the target host; Compose validation and CI cannot establish these host-specific facts:

- The reverse proxy redirects HTTP to HTTPS, has valid certificates, enforces modern TLS, and forwards only the expected host and scheme.
- The app trusts forwarded headers only from the actual proxy address/network; no arbitrary forwarded headers are trusted.
- Host firewall rules block unrelated LAN access to the app/database and prevent containers from reaching unrelated LAN or metadata services.
- Network isolation has been exercised from a public connection, an unrelated container, the app container, the database container, and a LAN device.
- An encrypted backup has been copied off-host and restored into a disposable environment, with application data verified afterward.
- Foundation B authentication/authorization, Foundation C automated security assurance, and all Foundation D checks in [SECURITY-SPEC.md](security/SECURITY-SPEC.md) are complete before production exposure.

Range settings wider than `/12` (IPv4) or `/48` (IPv6) in `TRUSTED_PROXY_CIDRS` stop the app from starting.

## Backups

See [Backup and restore](../scripts/README.md) for backup, restore, and recovery-key handling.
