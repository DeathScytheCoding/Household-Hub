$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$composeArgs = @('-f', (Join-Path $repoRoot 'compose.yaml'))
$databaseId = docker compose @composeArgs ps --status running -q db
if ($LASTEXITCODE -ne 0 -or -not $databaseId) { throw 'Start the database service before beginning administrator recovery.' }

Write-Warning 'This removes every administrator account and cascades deletion of their sessions. It does not delete standard accounts or household data.'
$confirmation = Read-Host 'Type RESET ADMIN to continue'
if ($confirmation -cne 'RESET ADMIN') { throw 'Administrator recovery was cancelled.' }

docker compose @composeArgs exec -T db psql --username householdhub --dbname householdhub --set=ON_ERROR_STOP=1 --command "DELETE FROM householdhub.users WHERE role='administrator'"
if ($LASTEXITCODE -ne 0) { throw 'Could not reopen first-administrator setup.' }
Write-Host 'Administrator accounts and their sessions were removed. Open Household Hub and create a new first administrator.'
