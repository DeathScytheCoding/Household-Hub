# Running the tests

CI runs everything here on each pull request, unless the same content has already passed (D-041).
`.github/workflows/security.yml` is the full list, in order.

## Before a push

`sh scripts/ci/check.sh` runs what needs no containers ([CI.md](CI.md)).

## Without containers

```
dotnet run --project tests/HouseholdHub.AuthorizationChecks.csproj -c Release
dotnet test tests/recurrence-checks/HouseholdHub.RecurrenceChecks.csproj -c Release
python -m unittest discover -s tests -p "test_*.py"
```

## With containers

These need Docker, PowerShell 7 and a new, empty database. Never run them against an installation that is in use.

```
pwsh -File scripts/Initialize-LocalSecrets.ps1
pwsh -File scripts/New-PushKey.ps1 -Contact mailto:test@example.test
python scripts/validate-compose.py
docker compose -f compose.yaml -f compose.dev.yaml -f compose.push.yaml up --build -d --wait
pwsh -File tests/HouseholdHub.Integration.ps1
python tests/RouteAccess.Integration.py
python scripts/security_check.py deployment --development
python tests/BackupRestore.Integration.py
```

- Run `RouteAccess.Integration.py` after `HouseholdHub.Integration.ps1`. It may wait a minute for the app's rate limits.
- `BackupRestore.Integration.py` needs `age`.
- `Reminders.Integration.py` and `PortainerStack.Integration.py` start their own containers. They need the database image tagged
  `household-hub-postgres:ci`, and the second one also needs the app image tagged `household-hub:ci`.
- `PageScan.Integration.py` runs OWASP ZAP against the running stack.
