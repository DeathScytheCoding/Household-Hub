$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$composeArgs = @('-f', (Join-Path $repoRoot 'compose.yaml'))
$databaseId = docker compose @composeArgs ps --status running -q db
if ($LASTEXITCODE -ne 0 -or -not $databaseId) {
    throw 'Start the database service before initializing/upgrading roles.'
}

$passwordPath = Join-Path $repoRoot 'secrets/db_app_password.txt'
if (-not (Test-Path -LiteralPath $passwordPath)) {
    throw 'Missing secrets/db_app_password.txt. Run scripts/Initialize-LocalSecrets.ps1 first.'
}

# The secret is read inside the container, so it is not passed in Docker CLI arguments.
docker compose @composeArgs exec -T db sh -eu -c 'export DB_APP_PASSWORD="$(cat /run/secrets/db_app_password)"; psql --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" --set=ON_ERROR_STOP=1 --file=/docker-entrypoint-initdb.d/10-create-runtime-role.sql.template'
if ($LASTEXITCODE -ne 0) {
    throw 'Database role initialization failed.'
}

Write-Host 'Runtime database role is initialized. Restart the app to use its restricted connection.'
