$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$headersFile = Join-Path ([System.IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
$bodyFile = Join-Path ([System.IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))

try {
    $composeArgs = @('-f', (Join-Path $root 'compose.yaml'), '-f', (Join-Path $root 'compose.dev.yaml'))
    $appId = docker compose @composeArgs ps --status running -q app
    if ($LASTEXITCODE -ne 0 -or -not $appId) { throw 'Start the Compose app before running this integration test.' }

    $health = docker inspect --format '{{.State.Health.Status}}' $appId
    if ($LASTEXITCODE -ne 0 -or $health -ne 'healthy') { throw "Compose app is not healthy: $health" }

    $readyBody = curl.exe -fsS http://127.0.0.1:8081/health/ready
    if ($LASTEXITCODE -ne 0 -or $readyBody -notmatch '"database":"connected"') { throw "Readiness failed: $readyBody" }

    curl.exe -fsS -D $headersFile -o $bodyFile http://127.0.0.1:8081/
    if ($LASTEXITCODE -ne 0) { throw 'Home page request failed.' }
    $headers = Get-Content $headersFile -Raw
    $html = Get-Content $bodyFile -Raw
    $cspMatch = [regex]::Match($headers, "style-src 'nonce-([^']+)'")
    if (-not $cspMatch.Success) { throw 'CSP header lacks a style nonce.' }
    $nonce = [regex]::Escape($cspMatch.Groups[1].Value)
    if ($html -notmatch "<style nonce=`"$nonce`">") { throw 'Inline stylesheet nonce does not match the CSP nonce.' }

    $liveBody = curl.exe -fsS http://127.0.0.1:8081/health/live
    if ($LASTEXITCODE -ne 0 -or $liveBody -notmatch '"status":"ok"') { throw "Liveness failed: $liveBody" }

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
    Remove-Item $headersFile, $bodyFile -Force -ErrorAction SilentlyContinue
}
