#!/usr/bin/env python3
"""Check a running Household Hub deployment before it goes on the public internet.

deployment  run on the server. Inspects the running containers and tries connections that must fail.
public      run from outside the home network, such as a laptop on a phone hotspot. Checks the public address.
"""

from __future__ import annotations

import argparse
import datetime as dt
import http.client
import json
import os
import socket
import ssl
import subprocess
import sys
import urllib.parse
import warnings
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PROJECT = os.environ.get("COMPOSE_PROJECT_NAME", "household-hub")
# Ports on the server itself that a container has no reason to reach: SSH, Windows sharing and remote desktop, Docker.
HOST_PORTS = (22, 445, 2375, 2376, 3389)
# These must not answer on the public address: SSH, PostgreSQL, Docker, and the app's own ports.
CLOSED_PORTS = (22, 2375, 2376, 5432, 8080, 8081)
results: list[tuple[str, str, str]] = []


def record(status: str, name: str, detail: str = "") -> None:
    """Print one result and keep it for the report."""
    results.append((status, name, detail))
    print(f"{status:<6} {name}{f': {detail}' if detail else ''}", flush=True)


def check(name: str, passed: bool, detail: str = "") -> None:
    """Record a check as passed or failed. The detail is shown only for a failure."""
    record("PASS" if passed else "FAIL", name, "" if passed else detail)


def docker(*command: str, allow_failure: bool = False) -> str:
    """Run a Docker command and return its output, stopping if it fails unless that is allowed."""
    result = subprocess.run(["docker", *command], capture_output=True, text=True, check=False)
    if result.returncode and not allow_failure:
        raise SystemExit(f"docker {command[0]} failed: {result.stderr.strip()}")
    return result.stdout.strip()


def container(service: str) -> dict:
    """Return the details of the one running container of a service."""
    ids = docker(
        "ps",
        "-q",
        "--filter",
        f"label=com.docker.compose.project={PROJECT}",
        "--filter",
        f"label=com.docker.compose.service={service}",
        "--filter",
        "label=com.docker.compose.oneoff=False",
    ).split()
    if len(ids) != 1:
        raise SystemExit(
            f"Expected one running {service} container in project {PROJECT}, found {len(ids)}. "
            "Start the deployment first."
        )
    return json.loads(docker("inspect", ids[0]))[0]


def environment(info: dict) -> dict[str, str]:
    """Return a container's environment variables."""
    return dict(item.split("=", 1) for item in info["Config"]["Env"] if "=" in item)


def check_container(name: str, info: dict, allowed_capabilities: set[str], development: bool) -> None:
    """Check the security settings of one container.

    Args:
        name: What to call the container in the results.
        info: The output of docker inspect for it.
        allowed_capabilities: The Linux capabilities that it may add.
        development: Allow ports that only this computer can reach.
    """
    host = info["HostConfig"]
    capabilities = {c.removeprefix("CAP_") for c in host.get("CapAdd") or []}
    options = host.get("SecurityOpt") or []
    mounts = [f"{m.get('Source', '')} {m['Destination']}" for m in info["Mounts"]]
    published = [
        f"{b['HostIp']}:{b['HostPort']}"
        for bindings in (info["NetworkSettings"]["Ports"] or {}).values()
        for b in bindings or []
    ]
    check(f"{name} is not privileged", not host["Privileged"])
    check(
        f"{name} drops Linux capabilities",
        "ALL" in (host.get("CapDrop") or []) and capabilities <= allowed_capabilities,
        f"added {sorted(capabilities)}",
    )
    check(
        f"{name} cannot gain privileges",
        any(o.startswith("no-new-privileges") and not o.endswith("false") for o in options),
    )
    check(
        f"{name} keeps Docker's system call and AppArmor filters",
        not any("unconfined" in o for o in options),
        str(options),
    )
    check(
        f"{name} does not share the host's network, processes, or IPC",
        host["NetworkMode"] != "host" and host["PidMode"] != "host" and host["IpcMode"] != "host",
    )
    check(f"{name} has no Docker socket", not any("docker.sock" in m for m in mounts), str(mounts))
    check(
        f"{name} has memory, CPU, and process limits",
        bool(host["Memory"] and host["NanoCpus"] and (host.get("PidsLimit") or 0) > 0),
    )
    check(f"{name} has a log size limit", "max-size" in (host["LogConfig"].get("Config") or {}))
    # The development stack publishes the app to this computer only.
    allowed = development and all(address.startswith("127.0.0.1:") for address in published)
    check(f"{name} publishes no ports", allowed or not published, f"published on {', '.join(published)}")
    uid = docker("exec", info["Id"], "stat", "-c", "%u", "/proc/1")
    check(f"{name} main process is not root", uid != "0", f"user id {uid}")


def answer(output: str) -> str:
    """Return the last line of a probe's output."""
    return output.strip().splitlines()[-1] if output.strip() else "no answer"


def probe_script(host: str, port: int) -> str:
    """Return a shell script that says whether an address answers."""
    # Bash opens the connection itself, so nothing has to be installed in the containers.
    return (
        f"if out=$(timeout 4 bash -c 'exec 3<>/dev/tcp/{host}/{port}' 2>&1); then echo open; "
        "elif echo \"$out\" | grep -qi refused; then echo refused; else echo 'no answer'; fi"
    )


def probe_from(info: dict, host: str, port: int) -> str:
    """Try to connect to an address from inside a running container."""
    return answer(docker("exec", info["Id"], "bash", "-c", probe_script(host, port), allow_failure=True))


def probe_beside(network: str, image: str, host: str, port: int) -> str:
    """Try to connect to an address from a new container on a network."""
    return answer(
        docker(
            "run",
            "--rm",
            "--network",
            network,
            "--cap-drop",
            "ALL",
            "--entrypoint",
            "bash",
            image,
            "-c",
            probe_script(host, port),
            allow_failure=True,
        )
    )


def must_block(name: str, result: str) -> None:
    """Record the result of a connection that must not work."""
    # "Refused" means nothing is listening there now, but the packets may have got through.
    record(
        {"open": "FAIL", "refused": "REVIEW"}.get(result, "PASS"),
        name,
        {
            "open": "the connection worked",
            "refused": "refused, so the path may be open even though nothing is listening",
        }.get(result, ""),
    )


def must_open(name: str, result: str) -> None:
    """Record the result of a connection that must work."""
    check(name, result == "open", result)


def target(value: str) -> tuple[str, int]:
    """Read an ADDRESS:PORT value from the command line."""
    host, _, port = value.rpartition(":")
    # The value goes into a shell command, so accept only an address or host name.
    if not host or not port.isdigit() or not all(c.isalnum() or c in ".-" for c in host):
        raise argparse.ArgumentTypeError("use ADDRESS:PORT, such as 192.168.1.1:80")
    return host, int(port)


def check_deployment(lan: list[tuple[str, int]], development: bool) -> None:
    """Check the running containers and what they can reach.

    Args:
        lan: Home network addresses that the containers must not reach.
        development: Use the looser rules for the development stack.
    """
    app, db = container("app"), container("db")
    check_container("app", app, set(), development)
    check_container("database", db, {"CHOWN", "DAC_OVERRIDE", "FOWNER", "SETGID", "SETUID"}, development)
    check("app filesystem is read-only", app["HostConfig"]["ReadonlyRootfs"])

    env = environment(app)
    check(
        "app runs in production mode",
        env.get("ASPNETCORE_ENVIRONMENT") == "Production",
        env.get("ASPNETCORE_ENVIRONMENT", "not set"),
    )
    check(
        "app requires HTTPS",
        env.get("AllowInsecureHttp", "false").lower() != "true",
        "AllowInsecureHttp is on, which is only for a private network",
    )
    trusted = [v for v in (env.get("TrustedProxyIps"), env.get("TrustedProxyCidrs")) if v]
    if not development:
        check(
            "app trusts only a named reverse proxy",
            env.get("RequireTrustedProxy", "true").lower() == "true" and bool(trusted),
            "set TRUSTED_PROXY_IPS and deploy with compose.yaml alone",
        )
    leaked = [
        name
        for info in (app, db)
        for name, value in environment(info).items()
        if value
        and any(word in name.upper() for word in ("PASSWORD", "SECRET", "PRIVATE"))
        and not name.upper().endswith("FILE")
    ]
    check("no passwords or keys in environment variables", not leaked, ", ".join(leaked))
    if os.name == "posix":
        # The containers read the files as other users, so the folder is what keeps people on the server out.
        check(
            "only the owner can open the secrets folder",
            not (ROOT / "secrets").stat().st_mode & 0o077,
            "run chmod 700 secrets",
        )

    revision = (app["Config"].get("Labels") or {}).get("org.opencontainers.image.revision", "unknown")
    commit = subprocess.run(
        ["git", "-C", str(ROOT), "rev-parse", "HEAD"], capture_output=True, text=True, check=False
    ).stdout.strip()
    record(
        "PASS" if revision == commit and commit else "REVIEW",
        "running app was built from this checkout",
        "" if revision == commit else f"image says {revision}, checkout is {commit or 'unknown'}",
    )
    record("INFO", "app image", app["Image"])
    record("INFO", "database image", db["Image"])

    setup = docker(
        "exec",
        db["Id"],
        "psql",
        "-U",
        "householdhub",
        "-d",
        "householdhub",
        "-Atc",
        "SELECT count(*) FROM householdhub.users WHERE role='administrator'",
        allow_failure=True,
    )
    check(
        "first administrator exists, so setup is closed",
        setup.isdigit() and int(setup) > 0,
        "finish setup before opening the site to the internet",
    )

    app_networks, db_networks = app["NetworkSettings"]["Networks"], db["NetworkSettings"]["Networks"]
    check("database is on one network", len(db_networks) == 1, ", ".join(db_networks))
    backend = next(iter(db_networks))
    backend_info = json.loads(docker("network", "inspect", backend))[0]
    members = {m["Name"] for m in backend_info["Containers"].values()}
    check("database network has no route out", backend_info["Internal"])
    check(
        "database network holds only the app and database",
        members == {app["Name"].lstrip("/"), db["Name"].lstrip("/")},
        ", ".join(sorted(members)),
    )
    proxies = [name for name in app_networks if name != backend]
    for name in proxies:
        info = json.loads(docker("network", "inspect", name))[0]
        others = sorted(m["Name"] for m in info["Containers"].values() if m["Name"] != app["Name"].lstrip("/"))
        record(
            "INFO" if len(others) <= 1 else "REVIEW",
            f"containers beside the app on {name}",
            ", ".join(others) or "none. The reverse proxy should be here",
        )

    db_address, image = db_networks[backend]["IPAddress"], db["Config"]["Image"]
    must_open("app reaches the database", probe_from(app, "db", 5432))
    gateways = sorted(
        {n["Gateway"] for n in [*app_networks.values(), *db_networks.values()] if n.get("Gateway")}
        | {
            n["IPAM"]["Config"][0]["Gateway"]
            for n in [backend_info]
            if n["IPAM"]["Config"] and n["IPAM"]["Config"][0].get("Gateway")
        }
    )
    for name, info in (("app", app), ("database", db)):
        for gateway in gateways:
            answers = {port: probe_from(info, gateway, port) for port in HOST_PORTS}
            reached = [str(port) for port, result in answers.items() if result == "open"]
            # A development computer often runs SSH without a firewall for containers.
            record(
                "PASS" if not reached else "REVIEW" if development else "FAIL",
                f"{name} cannot reach server ports {', '.join(map(str, HOST_PORTS))} on {gateway}",
                f"open: {', '.join(reached)}" if reached else "",
            )
        if not development:
            must_block(f"{name} cannot reach a cloud metadata service", probe_from(info, "169.254.169.254", 80))
        for host, port in lan:
            must_block(f"{name} cannot reach {host}:{port} on the home network", probe_from(info, host, port))
    must_block("database cannot reach the internet", probe_from(db, "1.1.1.1", 443))
    record(
        "INFO",
        "app to the internet over HTTPS",
        f"{probe_from(app, '1.1.1.1', 443)}. Only push notifications need this",
    )
    if not lan:
        record(
            "REVIEW",
            "home network isolation was not tested",
            "run again with --lan ADDRESS:PORT for a device that is on, such as the router's web page",
        )
    for host, port in lan:
        # A device that is off would make the checks above pass for the wrong reason.
        try:
            socket.create_connection((host, port), 4).close()
        except OSError:
            record(
                "REVIEW",
                f"{host}:{port} does not answer this server either",
                "choose a device and port that are on, or the test proves nothing",
            )

    must_block("an unrelated container cannot reach the database", probe_beside("bridge", image, db_address, 5432))
    for name, network in app_networks.items():
        must_block(
            f"an unrelated container cannot reach the app on {name}",
            probe_beside("bridge", image, network["IPAddress"], 8080),
        )
    for name in proxies:
        must_block(f"a container on {name} cannot reach the database", probe_beside(name, image, db_address, 5432))
        must_open(
            f"a container on {name} reaches the app", probe_beside(name, image, app_networks[name]["IPAddress"], 8080)
        )


def fetch(connection: http.client.HTTPConnection, path: str) -> tuple[int, dict[str, str], str]:
    """Request a page and return its status, headers and start of its text."""
    connection.request("GET", path, headers={"User-Agent": "household-hub-check"})
    response = connection.getresponse()
    body = response.read(200_000).decode("utf-8", "replace")
    headers = {name.lower(): value for name, value in response.getheaders()}
    connection.close()
    return response.status, headers, body


def old_tls_accepted(host: str, version: ssl.TLSVersion) -> bool | None:
    """Say whether a server accepts an old TLS version, or None when this computer cannot test it."""
    try:
        context = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
        context.check_hostname = False
        context.verify_mode = ssl.CERT_NONE
        # Current systems refuse old versions themselves unless the security level is lowered for this test.
        context.set_ciphers("ALL:@SECLEVEL=0")
        with warnings.catch_warnings():
            warnings.simplefilter("ignore", DeprecationWarning)
            context.minimum_version = context.maximum_version = version
    except (ssl.SSLError, ValueError):
        return None
    try:
        with socket.create_connection((host, 443), 8) as raw, context.wrap_socket(raw, server_hostname=host):
            return True
    except OSError:
        return False


def check_public(host: str) -> None:
    """Check the public address from outside."""
    try:
        status, headers, _ = fetch(http.client.HTTPConnection(host, 80, timeout=8), "/login")
        location = headers.get("location", "")
        check(
            "HTTP redirects to HTTPS",
            status in (301, 302, 307, 308) and location.startswith(f"https://{host}"),
            f"HTTP {status} {location}",
        )
    except OSError:
        record("PASS", "HTTP is closed")
    context = ssl.create_default_context()
    try:
        with socket.create_connection((host, 443), 8) as raw, context.wrap_socket(raw, server_hostname=host) as secure:
            expires = dt.datetime.fromtimestamp(ssl.cert_time_to_seconds(secure.getpeercert()["notAfter"]), dt.UTC)
            days = (expires - dt.datetime.now(dt.UTC)).days
            check("certificate is valid and not about to expire", days >= 7, f"{days} days left")
            record("INFO", "encryption", f"{secure.version()}, certificate has {days} days left")
    except ssl.SSLCertVerificationError as error:
        record("FAIL", "certificate is valid", error.verify_message)
        return
    except OSError as error:
        record("FAIL", "HTTPS answers", str(error))
        return
    for name, version in (("1.0", ssl.TLSVersion.TLSv1), ("1.1", ssl.TLSVersion.TLSv1_1)):
        accepted = old_tls_accepted(host, version)
        if accepted is None:
            record("REVIEW", f"TLS {name} is refused", "this computer cannot test it. Use an online TLS checker")
        else:
            check(f"TLS {name} is refused", not accepted)

    def get(path: str) -> tuple[int, dict[str, str], str]:
        # The default context above checks the certificate and host name.
        # nosemgrep: python.lang.security.audit.httpsconnection-detected.httpsconnection-detected
        return fetch(http.client.HTTPSConnection(host, 443, timeout=8, context=context), path)

    status, headers, body = get("/login")
    check("the address shows Household Hub", status == 200 and "Household Hub" in body, f"HTTP {status}")
    policy = headers.get("content-security-policy", "")
    check(
        "security headers arrive",
        "default-src 'none'" in policy
        and headers.get("x-content-type-options") == "nosniff"
        and headers.get("x-frame-options") == "DENY",
        policy or "Content-Security-Policy is missing",
    )
    check(
        "browsers are told to use HTTPS only",
        "strict-transport-security" in headers,
        "missing, so the app may not know that visitors use HTTPS. Check TRUSTED_PROXY_IPS and X-Forwarded-Proto",
    )
    check(
        "app server version is hidden",
        "x-powered-by" not in headers and "kestrel" not in headers.get("server", "").lower(),
    )
    check(
        "first-time setup is closed",
        get("/setup")[0] == 404,
        "create the first administrator before opening the site to the internet",
    )
    for path in ("/dashboard", "/lists", "/pages", "/calendar", "/routines", "/account"):
        status, headers, _ = get(path)
        check(
            f"{path} asks for sign-in",
            status in (302, 303) and headers.get("location", "").endswith("/login"),
            f"HTTP {status}",
        )
    check("administrator pages are hidden", get("/admin/accounts")[0] == 404)
    for port in CLOSED_PORTS:
        try:
            socket.create_connection((host, port), 4).close()
            record("FAIL", f"port {port} is closed", "it answers from the internet")
        except OSError:
            record("PASS", f"port {port} is closed")


def public_host(value: str) -> str:
    """Read the site's address from the command line and return its host name."""
    parsed = urllib.parse.urlsplit(value if "://" in value else f"https://{value}")
    if parsed.scheme != "https" or not parsed.hostname or parsed.port not in (None, 443):
        raise argparse.ArgumentTypeError("use the site's https address, such as https://hub.example.com")
    return parsed.hostname


def main() -> int:
    """Run the checks named on the command line, and return 1 if any failed."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    inside = commands.add_parser("deployment", help="check the running containers and their network, on the server")
    inside.add_argument(
        "--lan",
        type=target,
        action="append",
        default=[],
        metavar="ADDRESS:PORT",
        help="a home network device that is on, such as the router's web page. Repeat for more",
    )
    outside = commands.add_parser("public", help="check the public address, from outside the home network")
    outside.add_argument("host", type=public_host, metavar="URL")
    inside.add_argument(
        "--development",
        action="store_true",
        help="for the development stack: allow its local port, skip the reverse proxy and metadata checks, "
        "and only report open server ports",
    )
    for command in (inside, outside):
        command.add_argument("--report", type=Path, help="also write the results to this Markdown file, as a record")
    args = parser.parse_args()
    if args.command == "deployment":
        check_deployment(args.lan, args.development)
    else:
        check_public(args.host)

    totals = {status: sum(1 for r in results if r[0] == status) for status in ("PASS", "FAIL", "REVIEW")}
    summary = f"{totals['PASS']} passed, {totals['FAIL']} failed, {totals['REVIEW']} to review by hand"
    print(f"\n{summary}")
    if args.report:
        now = dt.datetime.now().astimezone().strftime("%Y-%m-%d %H:%M %Z")
        rows = "\n".join(f"| {s} | {n.replace('|', '/')} | {d.replace('|', '/')} |" for s, n, d in results)
        args.report.parent.mkdir(parents=True, exist_ok=True)
        args.report.write_text(
            f"# Security check: {args.command}\n\n{now}. {summary}.\n\n"
            f"| Result | Check | Detail |\n|---|---|---|\n{rows}\n",
            encoding="utf-8",
        )
        print(f"Report written to {args.report}")
    return 1 if totals["FAIL"] else 0


if __name__ == "__main__":
    sys.exit(main())
