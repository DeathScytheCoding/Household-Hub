$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

try {
    $composeArgs = @('-f', (Join-Path $root 'compose.yaml'), '-f', (Join-Path $root 'compose.dev.yaml'))
    $appId = docker compose @composeArgs ps --status running -q app
    if ($LASTEXITCODE -ne 0 -or -not $appId) { throw 'Start the Compose app before running this integration test.' }

    $health = docker inspect --format '{{.State.Health.Status}}' $appId
    if ($LASTEXITCODE -ne 0 -or $health -ne 'healthy') { throw "Compose app is not healthy: $health" }

    $appUserId = docker exec $appId id -u
    if ($LASTEXITCODE -ne 0 -or $appUserId -eq '0') { throw 'Application container is running as root.' }

    $dbId = docker compose @composeArgs ps --status running -q db
    $dbNetworks = (docker inspect --format '{{json .NetworkSettings.Networks}}' $dbId | ConvertFrom-Json).PSObject.Properties.Name
    if ($LASTEXITCODE -ne 0 -or @($dbNetworks | Where-Object { $_ -match 'proxy' }).Count -gt 0) { throw 'Database is attached to the proxy network.' }
    $dbPorts = docker inspect --format '{{json .NetworkSettings.Ports}}' $dbId | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $dbPorts.'5432/tcp') { throw 'Database has a published host port.' }

    $runtimeRole = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT rolsuper::text || ':' || rolcreatedb::text || ':' || rolcreaterole::text FROM pg_roles WHERE rolname = 'householdhub_app'"
    if ($LASTEXITCODE -ne 0 -or $runtimeRole.Trim() -ne 'false:false:false') { throw "Runtime DB role is missing or overprivileged: $runtimeRole" }
    $runtimeCanCreate = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT has_schema_privilege('householdhub_app', 'householdhub', 'CREATE')"
    if ($LASTEXITCODE -ne 0 -or $runtimeCanCreate.Trim() -ne 'f') { throw 'Runtime DB role can create schema objects.' }

    $readyResponse = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/health/ready'
    if ($readyResponse.StatusCode -ne 200 -or $readyResponse.Content -notmatch '"database":"connected"') {
        throw "Readiness failed: $($readyResponse.Content)"
    }

    $homeResponse = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/'
    if ($homeResponse.StatusCode -ne 200) { throw 'Home page request failed.' }
    $contentSecurityPolicy = $homeResponse.Headers['Content-Security-Policy']
    $cspMatch = [regex]::Match($contentSecurityPolicy, "style-src 'nonce-([^']+)'")
    if (-not $cspMatch.Success) { throw 'CSP header lacks a style nonce.' }
    $nonce = [regex]::Escape($cspMatch.Groups[1].Value)
    if ($homeResponse.Content -notmatch "<style nonce=`"$nonce`">") { throw 'Inline stylesheet nonce does not match the CSP nonce.' }

    $liveResponse = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/health/live'
    if ($liveResponse.StatusCode -ne 200 -or $liveResponse.Content -notmatch '"status":"ok"') {
        throw "Liveness failed: $($liveResponse.Content)"
    }

    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $startupOutput = docker run --rm --network none -e ASPNETCORE_ENVIRONMENT=Production -e 'ConnectionStrings__Default=Host=localhost;Database=test;Username=test' --entrypoint dotnet household-hub-app HouseholdHub.dll 2>&1 | Out-String
    $startupExitCode = $LASTEXITCODE
    $ErrorActionPreference = $previousErrorAction
    if ($startupExitCode -eq 0 -or $startupOutput -notmatch 'DB_PASSWORD_FILE') {
        throw 'Production startup did not fail with a clear missing-secret error.'
    }

    Write-Output 'PASS: app and database health, readiness, per-response CSP nonce, and fail-closed production startup.'
}
finally {
    # HTTP responses are kept in memory; no temporary files need cleanup.
}
