"""Scan the disposable CI stack with OWASP ZAP, signed in as an administrator with one of everything.

The default scan opens every page it can find and inspects the responses. Add --attack to also send attack requests,
which changes and deletes data and takes up to 40 minutes.
"""

import importlib.util
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ZAP = "ghcr.io/zaproxy/zaproxy@sha256:d0fa70b1d435b883ed66ab97f8b50a5406dc75e9fbaeef80a8884293c8f9437c"
SPEC = importlib.util.spec_from_file_location("route_access", ROOT / "tests" / "RouteAccess.Integration.py")
route_access = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(route_access)


def main() -> int:
    attack = "--attack" in sys.argv[1:]
    person, records = route_access.new_person("administrator"), route_access.new_records()
    route_access.psql("BEGIN;" + route_access.seed(person, records) + "COMMIT;")
    if route_access.request("GET", "/dashboard", person)[0] != 200:
        raise SystemExit("FAIL: could not sign in for the page scan")

    work = ROOT / "page-scan"
    work.mkdir(exist_ok=True)
    # ZAP runs as its own user inside its container.
    work.chmod(0o777)
    shutil.copy(ROOT / "tests" / "page-scan-rules.tsv", work / "rules.tsv")
    cookie = {
        "description": "session",
        "enabled": "true",
        "matchtype": "REQ_HEADER",
        "matchstr": "Cookie",
        "regex": "false",
        "replacement": f"householdhub_session={person['token']}",
    }
    options = " ".join(f"-config replacer.full_list(0).{name}={value}" for name, value in cookie.items())
    limits = ["-m", "3", "-T", "40"] if attack else ["-m", "3"]
    if attack:
        # These would end the scan's own session, and everything after them would be tested signed out.
        for number, path in enumerate(("logout", "account/revoke-sessions", "account/password")):
            options += f" -config globalexcludeurl.url_list.url({number}).regex=^{route_access.ORIGIN}/{path}.*$ -config globalexcludeurl.url_list.url({number}).enabled=true"
    else:
        # Sending forms would sign the scan out or delete the pages it is meant to read.
        # ZAP's automation mode ignores this setting, so --autooff turns that mode off.
        options += " -config spider.postform=false"
        limits.append("--autooff")
    result = subprocess.run(
        [
            "docker",
            "run",
            "--rm",
            "--network",
            "host",
            "-v",
            f"{work}:/zap/wrk:rw",
            ZAP,
            "zap-full-scan.py" if attack else "zap-baseline.py",
            "-t",
            f"{route_access.ORIGIN}/dashboard",
            "-c",
            "rules.tsv",
            "-r",
            "report.html",
            "-J",
            "report.json",
            *limits,
            "-z",
            options,
        ],
        check=False,
    )
    # An attack scan may delete the page, so there only the session has to survive.
    if route_access.request("GET", "/dashboard" if attack else f"/pages/{records['page']}", person)[0] != 200:
        raise SystemExit("FAIL: the scan was signed out part of the way, so it did not see every page")
    # ZAP exits with 1 for failures and 2 for warnings. Both need a fix or a reviewed entry in the rules file.
    print(
        "PASS: page scan"
        if result.returncode == 0
        else "FAIL: the page scan reported findings that are not in tests/page-scan-rules.tsv"
    )
    return result.returncode


if __name__ == "__main__":
    sys.exit(main())
