"""Upgrade a disposable database to the reminder schema, then check scheduling and delivery against it.

Needs Docker, the .NET SDK, and the household-hub-postgres:ci image.
"""

import os
import subprocess
import time
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
MIGRATIONS = sorted((ROOT / "scripts/migrations").glob("*.sql"))
IMAGE = os.environ.get("REMINDER_CHECKS_IMAGE", "household-hub-postgres:ci")
name = f"reminder-checks-{uuid.uuid4().hex[:8]}"

# A task from before the upgrade: shown on the dashboard, overdue, and repeating daily.
LEGACY = """
INSERT INTO householdhub.users(id,email,email_normalized,password_hash,role) VALUES('00000000-0000-0000-0000-000000000001','old@example.test','OLD@EXAMPLE.TEST','x','administrator');
INSERT INTO householdhub.task_lists(id,owner_id,name,is_shared) VALUES('00000000-0000-0000-0000-000000000002','00000000-0000-0000-0000-000000000001','Old list',true);
INSERT INTO householdhub.tasks(id,list_id,title,notifications_enabled) VALUES('00000000-0000-0000-0000-000000000003','00000000-0000-0000-0000-000000000002','Old task',true);
INSERT INTO householdhub.task_occurrences(id,task_id,sequence_no,scheduled_local_date,scheduled_local_time,time_zone_id,due_at)
SELECT gen_random_uuid(),'00000000-0000-0000-0000-000000000003',5+n,(at AT TIME ZONE 'UTC')::date,(at AT TIME ZONE 'UTC')::time,'UTC',at FROM (SELECT n,date_trunc('minute',now())+n*interval '1 day'+interval '1 hour' AS at FROM generate_series(-5,0) n) dates;
"""


def psql(sql: str) -> None:
    subprocess.run(
        ["docker", "exec", "-i", name, "psql", "-qU", "householdhub", "-d", "householdhub", "-v", "ON_ERROR_STOP=1"],
        input=sql,
        text=True,
        check=True,
        stdout=subprocess.DEVNULL,
    )


subprocess.run(
    [
        "docker",
        "run",
        "-d",
        "--rm",
        "--name",
        name,
        "-p",
        "127.0.0.1::5432",
        "-e",
        "POSTGRES_USER=householdhub",
        "-e",
        "POSTGRES_DB=householdhub",
        "-e",
        "POSTGRES_PASSWORD=checks",
        IMAGE,
    ],
    check=True,
    stdout=subprocess.DEVNULL,
)
try:
    # The image restarts the server once while it initializes, so wait for the one that listens on the network.
    for _ in range(60):
        if (
            subprocess.run(["docker", "exec", name, "pg_isready", "-qh", "127.0.0.1", "-U", "householdhub"]).returncode
            == 0
        ):
            break
        time.sleep(1)
    else:
        raise SystemExit("The database did not start.")
    roles = (ROOT / "scripts/postgres-init/10-create-runtime-role.sql").read_text(encoding="utf-8")
    psql("\\setenv DB_APP_PASSWORD checks\n" + roles)
    reminders = next(m for m in MIGRATIONS if m.name.startswith("012-"))
    for migration in MIGRATIONS:
        if migration < reminders:
            psql(migration.read_text(encoding="utf-8"))
    psql(LEGACY)
    for migration in [m for m in MIGRATIONS if m >= reminders] + MIGRATIONS:
        psql(migration.read_text(encoding="utf-8"))
    port = (
        subprocess.run(["docker", "port", name, "5432/tcp"], check=True, capture_output=True, text=True)
        .stdout.split(":")[-1]
        .strip()
    )
    connection = f"Host=127.0.0.1;Port={port};Database=householdhub;Password=checks;Search Path=householdhub;Username="
    subprocess.run(
        [
            "dotnet",
            "run",
            "--project",
            str(ROOT / "tests/reminder-checks/ReminderChecks.csproj"),
            "--configuration",
            "Release",
            "--",
            "--upgraded",
        ],
        env={
            **os.environ,
            "REMINDER_CHECKS_OWNER_DB": connection + "householdhub",
            "REMINDER_CHECKS_APP_DB": connection + "householdhub_app",
        },
        check=True,
    )
finally:
    subprocess.run(["docker", "rm", "-f", name], check=False, stdout=subprocess.DEVNULL)
