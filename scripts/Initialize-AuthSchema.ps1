$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$composeArgs = @('-f', (Join-Path $repoRoot 'compose.yaml'))
$databaseId = docker compose @composeArgs ps --status running -q db
if ($LASTEXITCODE -ne 0 -or -not $databaseId) { throw 'Start the database service before applying the authentication schema.' }
$migration = Join-Path $repoRoot 'scripts/migrations/001-authentication.sql'
$databaseId = $databaseId.Trim()
docker cp $migration "${databaseId}:/tmp/001-authentication.sql"
if ($LASTEXITCODE -ne 0) { throw 'Could not copy authentication schema migration into the database container.' }
docker exec $databaseId psql --username householdhub --dbname householdhub --set=ON_ERROR_STOP=1 --file=/tmp/001-authentication.sql
if ($LASTEXITCODE -ne 0) { throw 'Authentication schema migration failed.' }
Write-Host 'Authentication schema is initialized. First-run setup is available on the next app request.'
