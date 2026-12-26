# Running Household Hub in Portainer

[`deploy/portainer.yaml`](../deploy/portainer.yaml) runs the published images as a Portainer stack. It creates its own passwords and push key, and it updates the database on every deployment, so the PowerShell scripts are not needed.

It needs a Docker standalone environment (not Swarm) on a 64-bit Intel or AMD server.

## Install

1. On GitHub, create a [classic personal access token](https://github.com/settings/tokens/new?scopes=read:packages&description=Portainer) with only the `read:packages` scope. The registry does not accept fine-grained tokens.
2. In Portainer, open **Registries → Add registry → Custom registry**. Use the URL `ghcr.io`, turn on **Authentication**, and enter your GitHub username and the token as the password.
3. Open **Stacks → Add stack → Web editor**, name the stack `household-hub`, and paste in `deploy/portainer.yaml`.
4. Add the environment variables you need from the table below, then deploy the stack.
5. Open the address. On a new installation, the page asks for a setup code. It appears in the log of the `app` container once that page has been opened.

| Variable | Purpose |
|---|---|
| `BIND_IP` | The server address to listen on. The default, `127.0.0.1`, allows only the server itself. Use the server's home network address to reach it from other devices. |
| `PORT` | The port to listen on. The default is `8081`. |
| `ALLOW_INSECURE_HTTP` | `true` allows sign-in over plain HTTP. Use it only on a trusted home network, and remove it once HTTPS works. |
| `PUSH_CONTACT` | A contact address for the push services, such as `mailto:you@example.com`. Push notifications stay off without it. |
| `TIME_ZONE` | The household's time zone. The default is `America/Indianapolis`. |
| `TRUSTED_PROXY_IPS`, `TRUSTED_PROXY_CIDRS` | The reverse proxy's address or narrow network, as the app sees it. Without one, all visitors who come through the proxy share the same sign-in limits. |
| `HUB_VERSION` | `latest`, the default, is the stable version. `nightly` is the newest development build; see [Nightly builds](#nightly-builds) before you use it. A fixed version such as `v0.3.0` also works. |

Phones allow push notifications only over HTTPS. Forward an HTTPS address from a reverse proxy to `BIND_IP` and `PORT`, and keep the original `Host` header. Allow requests of at least 11 MB for page files.

## Update

New `latest` images are published when `development` is merged into `main` with a new version number. Each one also has a fixed tag, such as `v0.3.0`. To install them, open the stack's **Editor** tab and choose **Update the stack**. It downloads the newest images, applies new database changes, and then starts the app. Two containers, `prepare-secrets` and `update-database`, are meant to exit after each deployment. If `update-database` fails, the app does not start, and that container's log says why.

When `deploy/portainer.yaml` itself changes, paste in the new file first.

## Nightly builds

Every merge into `development` that raises the version above the stable one, and passes all checks, publishes `nightly` images and a fixed tag such as `v0.3.0-nightly.123`. Run them in a second stack with its own data. A nightly can change the database in ways that `latest` cannot undo, so never point it at your real data, and never switch a stack from `nightly` back to `latest`.

1. Add another stack from the same file and name it `household-hub-nightly`. The name keeps its volumes and passwords apart from the normal stack's.
2. Use the same variables as the normal stack, with these two changed:

   ```
   HUB_VERSION=nightly
   PORT=8082
   ```

3. Open the new address and create an administrator account, as in a new installation. The nightly stack starts empty.

Browsers share sign-ins between ports of the same address, so signing in to one stack signs you out of the other. To stay signed in to both, give each its own host name, or use a private window for one of them.

## Data

Everything is in the stack's volumes: `postgres_data`, `page_files`, `database_secrets`, and `app_secrets`. Do not delete them. The database cannot be opened by the app without `database_secrets`, and losing `app_secrets` means turning on notifications again on every device.

`scripts/db_backup.py` and the other operator scripts work with `compose.yaml`, not with this stack. Until they support it, make copies on the server:

```sh
docker exec household-hub-db-1 pg_dump -U householdhub -Fc householdhub > household-hub.dump
docker cp household-hub-app-1:/data/page-files ./page-files
```

These copies are not encrypted. This stack has not been through the checks in [Before Household Hub goes on the public internet](security/go-live.md), so keep it on the home network or a private network for now.
