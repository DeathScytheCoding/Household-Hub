"""Check who can open every route, against the disposable CI stack.

Every route in the source must be listed in ACCESS, so a new one cannot be added without deciding who may use it.
The checks add three accounts and one member's private records, then confirm that nobody else can read or change them.
"""

import hashlib
import http.client
import re
import secrets
import subprocess
import sys
import time
import urllib.parse
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HOST, PORT = "127.0.0.1", 8081
ORIGIN = f"http://{HOST}:{PORT}"
COMPOSE = ["docker", "compose", "-f", str(ROOT / "compose.yaml"), "-f", str(ROOT / "compose.dev.yaml")]

# public   anyone, signed in or not. The value is the status an anonymous visitor gets once setup is done.
# member   any signed-in member, for their own new or listed records.
# private  a record that belongs to one member. Everyone else, administrators included, gets "not found".
# reminder opens the item for the member it belongs to. Everyone else goes to their own dashboard and learns nothing.
# admin    administrators. Everyone else gets "not found".
LIST = {"name": "Changed", "description": ""}
TASK = {"title": "Changed", "description": "", "priority": "2", "scheduleScope": "future"}
PAGE = {"title": "Changed", "category": "", "body": "Changed", "version": "1", "shared": "yes"}
EVENT = {
    "title": "Changed",
    "location": "",
    "notes": "",
    "startDate": "2030-01-07",
    "allDay": "yes",
    "recurrence": "daily",
    "version": "1",
    "shared": "yes",
}
ROUTINE = {"name": "Changed", "items": "Changed", "reset": "none"}
CONFIRM = {"confirm": "yes"}
ACCESS = {
    "GET /": ("public", 200),
    "GET /setup": ("public", 404),
    "POST /setup": ("public", 404),
    "GET /login": ("public", 200),
    "POST /login": ("public", 401),
    "POST /logout": ("public", 302),
    "GET /invite/claim": ("public", 200),
    "POST /invite/claim": ("public", 400),
    "GET /health/live": ("public", 200),
    "GET /health/ready": ("public", 200),
    "GET /sw.js": ("public", 200),
    "GET /app.css": ("public", 200),
    "GET /manifest.webmanifest": ("public", 200),
    "GET /icon.svg": ("public", 200),
    "GET /icon-192.png": ("public", 200),
    "GET /icon-512.png": ("public", 200),
    "GET /dashboard": ("member",),
    "GET /offline/pages": ("member",),
    "GET /account": ("member",),
    "POST /account/password": ("member",),
    "POST /account/revoke-sessions": ("member",),
    "GET /admin/accounts": ("admin",),
    "GET /admin/activity": ("admin",),
    "POST /admin/activity/retention": ("admin", {"days": "400"}),
    "GET /admin/ntfy": ("admin",),
    "POST /admin/ntfy": ("admin", {"address": "https://ntfy.example.test"}),
    "POST /admin/recovery-window": ("admin", {"days": "400"}),
    "POST /admin/invite": ("admin", {"email": "route-access@example.test"}),
    "POST /admin/invites/revoke": ("admin", {"hash": "0" * 64}),
    "POST /admin/remove": ("admin", {"id": "{owner}", "password": "x", **CONFIRM}),
    "POST /admin/restore": ("admin", {"id": "{owner}"}),
    "GET /lists": ("member",),
    "GET /lists/new": ("member",),
    "POST /lists": ("member",),
    "GET /lists/{id:guid}": ("private",),
    "POST /lists/{id:guid}/items": ("private", {"title": "Changed"}),
    "POST /lists/{id:guid}/items/{itemId:guid}/check": ("private",),
    "POST /lists/{id:guid}/items/{itemId:guid}/uncheck": ("private",),
    "POST /lists/{id:guid}/items/clear-checked": ("private",),
    "GET /lists/{id:guid}/tasks/new": ("private",),
    "POST /lists/{id:guid}/edit": ("private", LIST),
    "POST /lists/{id:guid}/delete": ("private", CONFIRM),
    "POST /lists/{id:guid}/tasks": ("private", TASK),
    "GET /lists/{listId:guid}/tasks/{taskId:guid}": ("private",),
    "POST /lists/{listId:guid}/tasks/{taskId:guid}/edit": ("private", TASK),
    "POST /lists/{listId:guid}/tasks/{taskId:guid}/complete": ("private",),
    "POST /lists/{listId:guid}/tasks/{taskId:guid}/reopen": ("private",),
    "POST /lists/{listId:guid}/tasks/{taskId:guid}/delete": ("private",),
    "POST /lists/{listId:guid}/tasks/{taskId:guid}/occurrences/{occurrenceId:guid}/complete": ("private",),
    "POST /lists/{listId:guid}/tasks/{taskId:guid}/occurrences/{occurrenceId:guid}/reopen": ("private",),
    "POST /lists/{listId:guid}/tasks/{taskId:guid}/pages": ("private", {"page": "{own_page}", "share": "yes"}),
    "POST /lists/{listId:guid}/tasks/{taskId:guid}/pages/remove": ("private", {"page": "{own_page}"}),
    "GET /pages": ("member",),
    "GET /pages/new": ("member",),
    "POST /pages": ("member",),
    "GET /pages/{id:guid}": ("private",),
    "GET /pages/{id:guid}/edit": ("private",),
    "POST /pages/{id:guid}/edit": ("private", PAGE),
    "POST /pages/{id:guid}/delete": ("private", CONFIRM),
    "POST /pages/{id:guid}/links": ("private", {"page": "{own_page}", "share": "yes"}),
    "POST /pages/{id:guid}/links/remove": ("private", {"page": "{own_page}"}),
    "POST /pages/{id:guid}/files": ("private", "upload"),
    "GET /pages/{id:guid}/files/{fileId:guid}": ("private",),
    "GET /pages/{id:guid}/files/{fileId:guid}/view": ("private",),
    "POST /pages/{id:guid}/files/{fileId:guid}/remove": ("private", CONFIRM),
    "GET /calendar": ("member",),
    "GET /calendar/upcoming": ("member",),
    "GET /calendar/new": ("member",),
    "POST /calendar": ("member",),
    "GET /calendar/{id:guid}": ("private",),
    "GET /calendar/{id:guid}/edit": ("private",),
    "POST /calendar/{id:guid}/edit": ("private", EVENT),
    "POST /calendar/{id:guid}/delete": ("private", CONFIRM),
    "POST /calendar/{id:guid}/skip": ("private", {"date": "2030-01-08"}),
    "POST /calendar/{id:guid}/unskip": ("private", {"date": "2030-01-09"}),
    "POST /calendar/{id:guid}/tasks": ("private", {"task": "{own_task}"}),
    "POST /calendar/{id:guid}/tasks/remove": ("private", {"task": "{own_task}"}),
    "GET /notifications": ("member",),
    "GET /notifications/all": ("member",),
    "POST /notifications/settings": ("member",),
    "POST /notifications/devices": ("member",),
    "POST /notifications/ntfy": ("member",),
    "GET /notifications/{id:guid}/open": ("reminder",),
    "POST /notifications/{id:guid}/dismiss": ("private",),
    "POST /notifications/devices/{id:guid}/remove": ("private",),
    "POST /notifications/devices/{id:guid}/test": ("private",),
    "GET /routines": ("member",),
    "GET /routines/new": ("member",),
    "POST /routines": ("member",),
    "GET /routines/{id:guid}": ("private",),
    "GET /routines/{id:guid}/edit": ("private",),
    "GET /routines/{id:guid}/history": ("private",),
    "POST /routines/{id:guid}/edit": ("private", ROUTINE),
    "POST /routines/{id:guid}/delete": ("private", CONFIRM),
    "POST /routines/{id:guid}/reset": ("private",),
    "POST /routines/{id:guid}/items": ("private", {"title": "Changed"}),
    "POST /routines/{id:guid}/items/{item:guid}": ("private", {"done": "yes"}),
}


def source_routes() -> set[str]:
    source = "\n".join(path.read_text(encoding="utf-8") for path in sorted((ROOT / "HouseholdHub").glob("*.cs")))
    routes, unreadable = set(), []
    for call in re.finditer(r'\.Map([A-Z]\w*)\((?:"([^"]*)")?', source):
        kind, address = call.groups()
        if kind in ("Get", "Post") and address:
            routes.add(f"{kind.upper()} {address}")
        # MapGroup("") adds no address, and MapSomethingPages is a method in this project that adds its own routes.
        elif (
            not (kind == "Group" and address == "")
            and f"static void Map{kind}(" not in source
            and kind not in ("ToIPv4",)
        ):
            unreadable.append(call.group(0))
    if unreadable:
        raise SystemExit(
            f"FAIL: write these routes as MapGet or MapPost with a plain address, so they can be checked: {unreadable}"
        )
    return routes


def psql(sql: str) -> str:
    return subprocess.run(
        [
            *COMPOSE,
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
        ],
        input=sql,
        check=True,
        capture_output=True,
        text=True,
    ).stdout.strip()


def request(
    method: str,
    path: str,
    person: dict | None = None,
    fields: dict | str | None = None,
    csrf: str | None = None,
    origin: str = ORIGIN,
):
    headers = {"Cookie": f"householdhub_session={person['token']}"} if person else {}
    body = None
    if method == "POST":
        headers["Origin"] = origin
        token = csrf if csrf is not None else person["csrf"] if person else "first-run-form-token-v1"
        if fields == "upload":
            headers["Content-Type"] = "multipart/form-data; boundary=x"
            body = (
                f'--x\r\nContent-Disposition: form-data; name="csrf"\r\n\r\n{token}\r\n--x\r\nContent-Disposition: form-data; name="file"; '
                'filename="a.pdf"\r\nContent-Type: application/pdf\r\n\r\n%PDF-1.4 test file\r\n--x--\r\n'
            )
        else:
            headers["Content-Type"] = "application/x-www-form-urlencoded"
            body = "&".join(
                f"{urllib.parse.quote(k)}={urllib.parse.quote(v)}" for k, v in {"csrf": token, **(fields or {})}.items()
            )
    for _ in range(3):
        connection = http.client.HTTPConnection(HOST, PORT, timeout=30)
        connection.request(method, path, body, headers)
        response = connection.getresponse()
        response.read()
        connection.close()
        if response.status != 429:
            return response.status, response.getheader("Location", "")
        # An earlier test used up this minute's requests.
        time.sleep(61)
    raise SystemExit(f"FAIL: {method} {path} stayed rate limited")


def new_person(role: str) -> dict:
    return {"id": str(uuid.uuid4()), "role": role, "token": secrets.token_hex(32), "csrf": secrets.token_hex(32)}


def new_records() -> dict:
    return {
        kind: str(uuid.uuid4())
        for kind in (
            "list",
            "task",
            "occurrence",
            "page",
            "file",
            "event",
            "routine",
            "item",
            "reminder",
            "device",
            "simple",
            "entry",
        )
    }


def seed(person: dict, records: dict) -> str:
    p, r = person["id"], records
    return f"""
        INSERT INTO householdhub.users(id,email,email_normalized,password_hash,role) VALUES ('{p}','route-{p}@example.test',upper('route-{p}@example.test'),'AA==','{person["role"]}');
        INSERT INTO householdhub.sessions(token_hash,user_id,csrf_token,expires_at) VALUES ('{hashlib.sha256(person["token"].encode()).hexdigest()}','{p}','{person["csrf"]}',now()+interval '1 hour');
        INSERT INTO householdhub.task_lists(id,owner_id,name) VALUES ('{r["list"]}','{p}','Private list');
        INSERT INTO householdhub.task_lists(id,owner_id,name,is_simple) VALUES ('{r["simple"]}','{p}','Private simple list',true);
        INSERT INTO householdhub.simple_list_items(id,list_id,title,checked_at) VALUES ('{r["entry"]}','{r["simple"]}','Private entry',now());
        INSERT INTO householdhub.tasks(id,list_id,title,due_at) VALUES ('{r["task"]}','{r["list"]}','Private task','2030-01-07');
        INSERT INTO householdhub.task_occurrences(id,task_id,schedule_version,sequence_no,scheduled_local_date,time_zone_id,due_at) VALUES ('{r["occurrence"]}','{r["task"]}',0,0,'2030-01-07','UTC','2030-01-07');
        INSERT INTO householdhub.knowledge_pages(id,owner_id,title,body) VALUES ('{r["page"]}','{p}','Private page','Private text');
        INSERT INTO householdhub.page_files(id,page_id,name,content_type,size) VALUES ('{r["file"]}','{r["page"]}','private.pdf','application/pdf',9);
        INSERT INTO householdhub.calendar_events(id,owner_id,title,start_date,end_date,time_zone_id,frequency) VALUES ('{r["event"]}','{p}','Private event','2030-01-07','2030-01-07','UTC','daily');
        INSERT INTO householdhub.calendar_event_skips(event_id,occurrence_date) VALUES ('{r["event"]}','2030-01-09');
        INSERT INTO householdhub.routines(id,owner_id,name) VALUES ('{r["routine"]}','{p}','Private routine');
        INSERT INTO householdhub.routine_items(id,routine_id,position,title) VALUES ('{r["item"]}','{r["routine"]}',1,'Private item');
        INSERT INTO householdhub.reminders(id,recipient_id,task_id,occurrence_id,item_date,remind_at,stale_at) VALUES ('{r["reminder"]}','{p}','{r["task"]}','{r["occurrence"]}','2030-01-07',now(),now()+interval '1 day');
        INSERT INTO householdhub.notification_devices(id,user_id,name,endpoint,p256dh,auth_secret,status) VALUES ('{r["device"]}','{p}','Private device','https://web.push.apple.com/{r["device"]}','x','x','expired');
    """


def snapshot(records: dict) -> str:
    """Everything stored about these records, to show that refused requests changed nothing."""
    r = records
    return psql(f"""
        SELECT l FROM householdhub.task_lists l WHERE id='{r["list"]}'; SELECT t FROM householdhub.tasks t WHERE list_id='{r["list"]}';
        SELECT o FROM householdhub.task_occurrences o WHERE task_id='{r["task"]}'; SELECT k FROM householdhub.task_page_links k WHERE task_id='{r["task"]}' OR page_id='{r["page"]}';
        SELECT p FROM householdhub.knowledge_pages p WHERE id='{r["page"]}'; SELECT k FROM householdhub.knowledge_page_links k WHERE '{r["page"]}' IN (source_page_id,target_page_id);
        SELECT f FROM householdhub.page_files f WHERE page_id='{r["page"]}'; SELECT e FROM householdhub.calendar_events e WHERE id='{r["event"]}';
        SELECT s FROM householdhub.calendar_event_skips s WHERE event_id='{r["event"]}'; SELECT k FROM householdhub.calendar_event_tasks k WHERE event_id='{r["event"]}' OR task_id='{r["task"]}';
        SELECT r FROM householdhub.routines r WHERE id='{r["routine"]}'; SELECT i FROM householdhub.routine_items i WHERE routine_id='{r["routine"]}' ORDER BY id;
        SELECT l FROM householdhub.task_lists l WHERE id='{r["simple"]}'; SELECT i FROM householdhub.simple_list_items i WHERE list_id='{r["simple"]}' ORDER BY id;
        SELECT m FROM householdhub.reminders m WHERE id='{r["reminder"]}'; SELECT d FROM householdhub.notification_devices d WHERE id='{r["device"]}';
    """)


def address(route: str, records: dict) -> str:
    """Fill a route's ids. The first one belongs to the section, such as a list for /lists."""
    path = route.split(" ")[1]
    section = {
        "lists": "list",
        "pages": "page",
        "calendar": "event",
        "routines": "routine",
        "notifications": "device" if "/devices/" in path else "reminder",
    }.get(path.split("/")[1], "")
    if "/items" in path and section == "list":
        section = "simple"
    names = {"taskId": "task", "occurrenceId": "occurrence", "fileId": "file", "item": "item", "itemId": "entry"}
    return re.sub(r"\{(\w+):guid\}", lambda m: records[names.get(m.group(1), section)], path)


def main() -> int:
    routes = source_routes()
    missing, stale = sorted(routes - ACCESS.keys()), sorted(ACCESS.keys() - routes)
    if missing or stale:
        print(
            f"FAIL: list who may open each route in {Path(__file__).name}.\n  Not listed: {missing}\n  No longer in the app: {stale}"
        )
        return 1

    owner, stranger, administrator = new_person("standard"), new_person("standard"), new_person("administrator")
    theirs, own, admins = new_records(), new_records(), new_records()
    psql("BEGIN;" + seed(owner, theirs) + seed(stranger, own) + seed(administrator, admins) + "COMMIT;")
    for records in (theirs, own, admins):
        subprocess.run(
            [
                *COMPOSE,
                "exec",
                "-T",
                "app",
                "sh",
                "-c",
                f"printf '%%PDF-1.4x' > /data/page-files/{records['file'].replace('-', '')}",
            ],
            check=True,
        )
    before = snapshot(theirs)
    failures, checks = [], 0

    def expect(label: str, actual, wanted):
        nonlocal checks
        checks += 1
        if actual != wanted:
            failures.append(f"{label}: expected {wanted}, got {actual}")

    def fill(fields, records):
        values = {"{owner}": owner["id"], "{own_page}": records["page"], "{own_task}": records["task"]}
        return {k: values.get(v, v) for k, v in fields.items()} if isinstance(fields, dict) else fields

    for route, (kind, *detail) in ACCESS.items():
        method = route.split(" ")[0]
        path = address(route, theirs)
        fields = detail[0] if detail and kind != "public" else None
        status, location = request(method, path, fields=fill(fields, own))
        if kind == "public":
            expect(f"{route} as a visitor", status, detail[0])
            continue
        if kind == "reminder":
            expect(f"{route} as a visitor", (status, location), (302, f"/login?reminder={theirs['reminder']}"))
            for label, person in (("another member", stranger), ("an administrator", administrator)):
                expect(f"{route} as {label}", request(method, path, person), (302, "/dashboard"))
            continue
        if kind == "admin":
            expect(f"{route} as a visitor", status, 404)
            expect(f"{route} as a standard member", request(method, path, stranger, fill(fields, own))[0], 404)
            if method == "GET":
                expect(f"{route} as an administrator", request(method, path, administrator)[0], 200)
        else:
            expect(f"{route} as a visitor", (status, location), (302, "/login"))
        if kind == "member" and method == "GET":
            expect(f"{route} as a member", request(method, path, stranger)[0], 200)
        if kind == "private":
            expect(f"{route} as another member", request(method, path, stranger, fill(fields, own))[0], 404)
            expect(f"{route} as an administrator", request(method, path, administrator, fill(fields, admins))[0], 404)
            # Another member's record must not open through an address that starts with a record of one's own.
            parent, *children = re.findall(r"\{(\w+):guid\}", route)
            if children:
                section = {"lists": "list", "pages": "page", "routines": "routine"}[path.split("/")[1]]
                if "/items" in path:
                    section = "simple"
                expect(
                    f"{route} inside another member's own record",
                    request(method, address(route, {**theirs, section: own[section]}), stranger, fill(fields, own))[0],
                    404,
                )
            # The owner can open it, so the refusals above are about access and not a broken address.
            if method == "GET":
                expect(f"{route} as its owner", request(method, path, owner)[0], 200)
        if method == "POST":
            person = administrator if kind == "admin" else owner
            expect(
                f"{route} without a valid form token",
                request(method, path, person, fill(fields, theirs), csrf="0" * 64)[0],
                400,
            )

    # A private record must not be reachable as the target of a link from one's own record either.
    for label, path, fields in (
        (
            "link another member's page to a page",
            f"/pages/{own['page']}/links",
            {"page": theirs["page"], "share": "yes"},
        ),
        (
            "link another member's page to a task",
            f"/lists/{own['list']}/tasks/{own['task']}/pages",
            {"page": theirs["page"], "share": "yes"},
        ),
        ("link another member's task to an event", f"/calendar/{own['event']}/tasks", {"task": theirs["task"]}),
    ):
        expect(label, request("POST", path, stranger, fields)[0], 404)
    for path in ("/logout", "/account/revoke-sessions", f"/pages/{theirs['page']}/files"):
        expect(
            f"POST {path} from another site", request("POST", path, owner, origin="https://attacker.example")[0], 403
        )
    expect("the member's private records are unchanged", snapshot(theirs) == before, True)
    expect(
        "a member opens their own reminder",
        request("GET", f"/notifications/{theirs['reminder']}/open", owner),
        (302, f"/lists/{theirs['list']}/tasks/{theirs['task']}"),
    )
    # A private record stays private when its owner's session ends.
    psql(f"UPDATE householdhub.sessions SET last_seen_at=now()-interval '31 minutes' WHERE user_id='{owner['id']}'")
    expect("an expired session", request("GET", f"/pages/{theirs['page']}", owner), (302, "/login"))

    if failures:
        print("FAIL:\n  " + "\n  ".join(failures))
        return 1
    print(
        f"PASS: {len(ACCESS)} routes refuse visitors, other members, and administrators as intended ({checks} checks)."
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
