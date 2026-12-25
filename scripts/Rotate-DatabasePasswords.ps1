# Replaces both database passwords. The site is unavailable for about a minute. Household data and sign-ins are kept.
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$composeArgs = @('-f', (Join-Path $repoRoot 'compose.yaml'))
$databaseId = docker compose @composeArgs ps --status running -q db
if ($LASTEXITCODE -ne 0 -or -not $databaseId)
{
    throw 'Start the database service before replacing its passwords.'
}

# Start the app again with the same files, such as compose.push.yaml.
$appId = docker compose @composeArgs ps -aq app
if ($LASTEXITCODE -ne 0 -or -not $appId)
{
    throw 'The app container was not found. Start the app once before replacing the passwords.'
}
$appFiles = (docker inspect --format '{{index .Config.Labels "com.docker.compose.project.config_files"}}' $appId.Trim()) -split ','
$appArgs = foreach ($file in $appFiles)
{
    '-f'; $file
}

$names = @('db_password.txt', 'db_app_password.txt')
foreach ($name in $names)
{
    $path = Join-Path $repoRoot "secrets/$name"
    if (Test-Path -LiteralPath "$path.old")
    {
        throw "secrets/$name.old is left from an earlier attempt. Check which password works before removing it."
    }
}
docker compose @composeArgs stop app
if ($LASTEXITCODE -ne 0)
{
    throw 'Could not stop the app.'
}
foreach ($name in $names)
{
    $path = Join-Path $repoRoot "secrets/$name"
    Move-Item -LiteralPath $path -Destination "$path.old"
}
& (Join-Path $PSScriptRoot 'Initialize-LocalSecrets.ps1')

# A running container keeps the old files, so it has to be replaced before it can read the new ones.
docker compose @composeArgs up -d --no-build --force-recreate --wait db
if ($LASTEXITCODE -ne 0)
{
    throw 'The database did not start again. The previous passwords are in secrets/*.old.'
}
# The secret is read inside the container, so it is not passed in Docker CLI arguments.
$sql = "\getenv admin_password DB_ADMIN_PASSWORD`nALTER ROLE householdhub PASSWORD :'admin_password';`n"
$sql | docker compose @composeArgs exec -T db sh -eu -c 'export DB_ADMIN_PASSWORD="$(cat /run/secrets/db_password)"; psql --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" --set=ON_ERROR_STOP=1'
if ($LASTEXITCODE -ne 0)
{
    throw 'Could not change the administrator password. The previous passwords are in secrets/*.old.'
}
& (Join-Path $PSScriptRoot 'Initialize-DatabaseRoles.ps1')
docker compose @appArgs up -d --no-build --no-deps --force-recreate --wait app
if ($LASTEXITCODE -ne 0)
{
    throw 'The app did not start with the new password. The previous passwords are in secrets/*.old.'
}
foreach ($name in $names)
{
    Remove-Item -LiteralPath (Join-Path $repoRoot "secrets/$name.old")
}
Write-Host 'Both database passwords were replaced, and the app is running with the new one.'
