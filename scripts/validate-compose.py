#!/usr/bin/env python3
"""Check repository-verifiable container boundary settings in resolved Compose."""

import json
import subprocess
import sys


def main() -> int:
    """Check the resolved Compose settings, and return 1 if any check failed."""
    result = subprocess.run(
        ["docker", "compose", "-f", "compose.yaml", "config", "--format", "json"],
        check=True,
        capture_output=True,
        text=True,
    )
    config = json.loads(result.stdout)
    services = config["services"]
    app = services["app"]
    db = services["db"]
    dev_result = subprocess.run(
        ["docker", "compose", "-f", "compose.yaml", "-f", "compose.dev.yaml", "config", "--format", "json"],
        check=True,
        capture_output=True,
        text=True,
    )
    dev_services = json.loads(dev_result.stdout)["services"]
    dev_app_ports = dev_services["app"].get("ports", [])
    app_secrets = {secret if isinstance(secret, str) else secret.get("source") for secret in app.get("secrets", [])}
    checks = {
        "database is only on backend": set(db.get("networks", {})) == {"backend"},
        "app uses proxy and backend": set(app.get("networks", {})) == {"proxy", "backend"},
        "backend network is internal": config["networks"]["backend"].get("internal") is True,
        "database has no published ports": not db.get("ports"),
        "application has no published base ports": not app.get("ports"),
        "development app port binds only to loopback": bool(dev_app_ports)
        and all(port.get("host_ip") == "127.0.0.1" for port in dev_app_ports),
        "no service uses host networking": all(service.get("network_mode") != "host" for service in services.values()),
        "no service is privileged": all(service.get("privileged") is not True for service in services.values()),
        "app has no Docker socket mount": all(
            "/var/run/docker.sock" not in str(volume) for volume in app.get("volumes", [])
        ),
        "app filesystem is read-only": app.get("read_only") is True,
        "app drops all capabilities": "ALL" in app.get("cap_drop", []),
        "app prevents privilege escalation": "no-new-privileges:true" in app.get("security_opt", []),
        "database drops all capabilities except its start-up needs": "ALL" in db.get("cap_drop", [])
        and set(db.get("cap_add", [])) <= {"CHOWN", "DAC_OVERRIDE", "FOWNER", "SETGID", "SETUID"},
        "database prevents privilege escalation": "no-new-privileges:true" in db.get("security_opt", []),
        "every service limits its logs": all(
            "max-size" in service.get("logging", {}).get("options", {}) for service in services.values()
        ),
        "app has resource limits": bool(app.get("mem_limit")) and bool(app.get("cpus")) and bool(app.get("pids_limit")),
        "app receives only runtime DB secret": "db_app_password" in app_secrets and "db_password" not in app_secrets,
        "database is not attached to proxy network": "proxy" not in db.get("networks", {}),
        "database uses persistent named storage": any(
            volume.get("type") == "volume" and volume.get("target", "").startswith("/var/lib/postgresql")
            for volume in db.get("volumes", [])
        ),
    }
    checks["only the app mounts the page files volume"] = [
        name
        for name, service in services.items()
        if any(v.get("type") == "volume" and v.get("source") == "page_files" for v in service.get("volumes", []))
    ] == ["app"]
    dockerfile = open("Dockerfile", encoding="utf-8").read()
    checks["runtime image switches to non-root app user"] = "USER app" in dockerfile
    failed = [name for name, passed in checks.items() if not passed]
    for name, passed in checks.items():
        print(f"{'PASS' if passed else 'FAIL'}: {name}")
    if failed:
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
