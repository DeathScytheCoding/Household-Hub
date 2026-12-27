$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$composeArgs = @('-f', (Join-Path $repoRoot 'compose.yaml'))
$databaseId = docker compose @composeArgs ps --status running -q db
if ($LASTEXITCODE -ne 0 -or -not $databaseId)
{
    throw 'Start the database service before applying the authentication schema.'
}
$databaseId = $databaseId.Trim()
foreach ($name in @('001-authentication.sql', '002-household-accounts.sql', '003-household-tasks.sql', '004-task-recurrence.sql', '005-task-occurrence-events.sql', '007-knowledge-pages.sql', '008-page-files.sql', '009-audit-log.sql', '010-calendar-events.sql', '011-routines.sql', '012-reminders.sql', '013-ntfy.sql', '014-remembered-sessions.sql', '015-simple-lists.sql'))
{
    $migration = Join-Path $repoRoot "scripts/migrations/$name"
    docker cp $migration "${databaseId}:/tmp/$name"
    if ($LASTEXITCODE -ne 0)
    {
        throw "Could not copy migration $name into the database container."
    }
    docker exec $databaseId psql --username householdhub --dbname householdhub --set=ON_ERROR_STOP=1 --file="/tmp/$name"
    if ($LASTEXITCODE -ne 0)
    {
        throw "Migration $name failed."
    }
}
Write-Host 'Authentication, household account, task, recurrence, knowledge page, page file, audit log, calendar, routine, reminder, ntfy, and simple list schemas are initialized. The app detects changes on the next request.'
