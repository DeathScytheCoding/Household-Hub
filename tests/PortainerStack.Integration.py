"""Start deploy/portainer.yaml from nothing, deploy it again, and check that passwords and data are kept.

Needs Docker and the household-hub:ci and household-hub-postgres:ci images. Uses a separate project and removes it.
"""

import base64
import json
import os
import re
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PROJECT = f"portainer-check-{uuid.uuid4().hex[:8]}"
PORT = "18081"
BASE = f"http://127.0.0.1:{PORT}"
VERSION = f"check-{uuid.uuid4().hex[:8]}"
IMAGES = {
    os.environ.get("APP_CHECK_IMAGE", "household-hub:ci"): f"ghcr.io/deathscythecoding/household-hub:{VERSION}",
    os.environ.get(
        "DATABASE_CHECK_IMAGE", "household-hub-postgres:ci"
    ): f"ghcr.io/deathscythecoding/household-hub-database:{VERSION}",
}
ENVIRONMENT = {**os.environ, "HUB_VERSION": VERSION, "PORT": PORT, "PUSH_CONTACT": "mailto:first@example.test"}
COMPOSE = ["docker", "compose", "-p", PROJECT, "-f", str(ROOT / "deploy/portainer.yaml")]


def compose(*arguments: str, check: bool = True, **environment: str) -> str:
    result = subprocess.run(
        COMPOSE + list(arguments), env={**ENVIRONMENT, **environment}, capture_output=True, text=True
    )
    if check and result.returncode:
        logs = "" if arguments[0] == "logs" else compose("logs", "--no-color", "--tail", "40", check=False)
        raise SystemExit(f"docker compose {' '.join(arguments)} failed:\n{result.stderr[-1500:]}\n{logs}")
    return result.stdout


def expect(name: str, passed: bool) -> None:
    print(f"{'PASS' if passed else 'FAIL'}: {name}", flush=True)
    if not passed:
        raise SystemExit(f"Failed: {name}\n{compose('logs', '--no-color', '--tail', '40', check=False)}")


def deploy(**environment: str) -> None:
    compose("up", "-d", "--pull", "never", **environment)
    for _ in range(60):
        try:
            with urllib.request.urlopen(f"{BASE}/health/ready", timeout=3) as response:
                if response.status == 200:
                    return
        except OSError:
            pass
        time.sleep(1)
    expect("the app becomes ready", False)


def secrets() -> dict[str, str]:
    script = 'cd /secrets; for f in database/* app/*; do printf \'%s \' "$f"; base64 -w0 "$f"; echo; done'
    output = compose(
        "run", "--rm", "--pull", "never", "--no-deps", "-T", "--entrypoint", "sh", "prepare-secrets", "-c", script
    )
    return dict(line.split(" ", 1) for line in output.splitlines())


def database(sql: str) -> str:
    return compose(
        "exec",
        "-T",
        "db",
        "psql",
        "-qAt",
        "-v",
        "ON_ERROR_STOP=1",
        "-U",
        "householdhub",
        "-d",
        "householdhub",
        "-c",
        sql,
    ).strip()


try:
    for source, target in IMAGES.items():
        subprocess.run(["docker", "tag", source, target], check=True)

    config = json.loads(compose("config", "--format", "json"))
    services = config["services"]
    mounts = {name: {v["source"] for v in s.get("volumes", [])} for name, s in services.items()}
    expect(
        "only the app publishes a port, on this computer unless BIND_IP is set",
        [n for n, s in services.items() if s.get("ports")] == ["app"]
        and services["app"]["ports"][0]["host_ip"] == "127.0.0.1",
    )
    expect(
        "the database network has no way out",
        config["networks"]["backend"].get("internal") is True and set(services["db"]["networks"]) == {"backend"},
    )
    expect("the app cannot reach the database administrator's password", "database_secrets" not in mounts["app"])
    expect(
        "only the app and the set-up step can reach the push key",
        [n for n, m in mounts.items() if "app_secrets" in m] == ["app", "prepare-secrets"],
    )
    expect(
        "every service drops capabilities, blocks new privileges, and limits memory and logs",
        all(
            s.get("cap_drop") == ["ALL"]
            and "no-new-privileges:true" in s["security_opt"]
            and s.get("mem_limit")
            and s["logging"]["options"].get("max-size")
            for s in services.values()
        ),
    )

    deploy()
    first = secrets()
    expect(
        "the first start creates two passwords and a push key",
        set(first) == {"database/db_password", "database/db_app_password", "app/db_app_password", "app/push_key"},
    )
    expect("the app reads the push key", "push key could not be read" not in compose("logs", "app"))
    expect(
        "the app does not run as a database administrator",
        database("SELECT rolsuper OR rolcreatedb OR rolcreaterole FROM pg_roles WHERE rolname='householdhub_app'")
        == "f",
    )

    urllib.request.urlopen(BASE, timeout=5).read()
    code = re.findall(r"Setup code: (\S+)", compose("logs", "--no-color", "app"))[-1]
    form = urllib.parse.urlencode(
        {
            "csrf": "first-run-form-token-v1",
            "code": code,
            "email": "admin@example.test",
            "password": "a long check passphrase",
        }
    )
    request = urllib.request.Request(f"{BASE}/setup", form.encode(), {"Origin": BASE})
    try:
        urllib.request.urlopen(request, timeout=10).read()
    except urllib.error.HTTPError as error:
        # The secure session cookie is not kept over plain HTTP, so the page after setup may refuse us.
        print(f"Setup ended with status {error.code}.")
    users = "SELECT count(*) FROM householdhub.users WHERE email='admin@example.test'"
    expect("the setup code from the log creates the administrator", database(users) == "1")

    compose("down")
    deploy(PUSH_CONTACT="mailto:second@example.test")
    second = secrets()
    expect("deploying again keeps the passwords", all(first[n] == second[n] for n in first if n != "app/push_key"))
    old_key, new_key = (base64.b64decode(v["app/push_key"]).decode().splitlines() for v in (first, second))
    expect(
        "a new contact address keeps the push key",
        old_key[1] == new_key[1] and new_key[0] == "mailto:second@example.test",
    )
    expect("deploying again keeps the household's data", database(users) == "1")

    # Portainer updates a running stack in place.
    deploy(PUSH_CONTACT="")
    expect(
        "updating a running stack runs the database update again",
        compose("logs", "--no-color", "update-database").count("The database is up to date.") >= 2,
    )
finally:
    compose("down", "-v", "--remove-orphans", check=False)
    subprocess.run(["docker", "rmi", *IMAGES.values()], check=False, capture_output=True)
