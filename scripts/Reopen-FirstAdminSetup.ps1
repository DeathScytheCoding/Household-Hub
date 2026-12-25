$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$composeArgs = @('-f', (Join-Path $repoRoot 'compose.yaml'))
$databaseId = docker compose @composeArgs ps --status running -q db
if ($LASTEXITCODE -ne 0 -or -not $databaseId)
{
    throw 'Start the database service before beginning administrator recovery.'
}

Write-Warning 'This revokes administrator sessions and credentials, converts their accounts to locked standard accounts, and preserves household data.'
$confirmation = Read-Host 'Type RESET ADMIN to continue'
if ($confirmation -cne 'RESET ADMIN')
{
    throw 'Administrator recovery was cancelled.'
}

docker compose @composeArgs exec -T db psql --username householdhub --dbname householdhub --set=ON_ERROR_STOP=1 --command "BEGIN; DELETE FROM householdhub.sessions WHERE user_id IN (SELECT id FROM householdhub.users WHERE role='administrator'); UPDATE householdhub.users SET role='standard', email='recovered-' || id::text || '@invalid.example', email_normalized=upper('recovered-' || id::text || '@invalid.example'), password_hash='!disabled-' || id::text, password_changed_at=now() WHERE role='administrator'; COMMIT;"
if ($LASTEXITCODE -ne 0)
{
    throw 'Could not reopen first-administrator setup.'
}
# Recorded separately so that a database without the audit log can still be recovered.
docker compose @composeArgs exec -T db psql --username householdhub --dbname householdhub --set=ON_ERROR_STOP=1 --command "INSERT INTO householdhub.audit_events(event) VALUES('setup.reopened')"
if ($LASTEXITCODE -ne 0)
{
    Write-Warning 'Recovery succeeded, but it could not be added to the activity log. Run scripts/Initialize-AuthSchema.ps1 to install the log.'
}
Write-Host 'Administrator credentials and sessions were revoked. Open Household Hub, then run: docker compose logs app. The newest setup code in the log is needed to create the new administrator.'
