$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

function Invoke-HouseholdForm {
    param([string]$Uri, [hashtable]$Headers, [hashtable]$Fields)
    $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, $Uri)
    foreach ($header in $Headers.GetEnumerator()) { [void]$request.Headers.TryAddWithoutValidation($header.Key, [string]$header.Value) }
    $encodedFields = foreach ($field in $Fields.GetEnumerator()) {
        [Uri]::EscapeDataString([string]$field.Key) + '=' + [Uri]::EscapeDataString([string]$field.Value)
    }
    $request.Content = [System.Net.Http.StringContent]::new(($encodedFields -join '&'), [System.Text.Encoding]::UTF8, 'application/x-www-form-urlencoded')
    $response = $script:AuthHttpClient.SendAsync($request).GetAwaiter().GetResult()
    try {
        $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $responseHeaders = @{}
        foreach ($header in $response.Headers) { $responseHeaders[$header.Key] = @($header.Value) -join ', ' }
        [pscustomobject]@{ StatusCode = [int]$response.StatusCode; Content = $body; Headers = $responseHeaders }
    } finally {
        $response.Dispose()
        $request.Dispose()
    }
}

try {
    $composeArgs = @('-f', (Join-Path $root 'compose.yaml'), '-f', (Join-Path $root 'compose.dev.yaml'))
    $appId = docker compose @composeArgs ps --status running -q app
    if ($LASTEXITCODE -ne 0 -or -not $appId) { throw 'Start the Compose app before running this integration test.' }

    $health = docker inspect --format '{{.State.Health.Status}}' $appId
    if ($LASTEXITCODE -ne 0 -or $health -ne 'healthy') { throw "Compose app is not healthy: $health" }

    $appUserId = docker exec $appId id -u
    if ($LASTEXITCODE -ne 0 -or $appUserId -eq '0') { throw 'Application container is running as root.' }

    $initialHome = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/'
    if ($initialHome.StatusCode -ne 200 -or $initialHome.Content -notmatch 'Create the first administrator') {
        throw 'Fresh PostgreSQL initialization did not enable first-administrator setup.'
    }

    # Reapplying the migration confirms it remains safe for existing volumes too.
    & (Join-Path $root 'scripts/Initialize-AuthSchema.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Authentication schema setup failed.' }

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
    if ($homeResponse.Headers['Referrer-Policy'] -ne 'same-origin') { throw 'Form submissions need a same-origin referrer policy.' }
    $contentSecurityPolicy = $homeResponse.Headers['Content-Security-Policy']
    $cspMatch = [regex]::Match($contentSecurityPolicy, "style-src 'nonce-([^']+)'")
    if (-not $cspMatch.Success) { throw 'CSP header lacks a style nonce.' }
    $styleMatch = [regex]::Match($homeResponse.Content, '<style nonce=["'']([^"'']+)["'']>')
    if (-not $styleMatch.Success -or $styleMatch.Groups[1].Value -ne $cspMatch.Groups[1].Value) { throw 'Inline stylesheet nonce does not match the CSP nonce.' }

    $formHeaders = @{ Origin = 'http://127.0.0.1:8081' }
    $httpHandler = [System.Net.Http.HttpClientHandler]::new()
    $httpHandler.AllowAutoRedirect = $false
    $script:AuthHttpClient = [System.Net.Http.HttpClient]::new($httpHandler)
    $authStage = 'cross-origin rejection'
    try {
        $crossOrigin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/setup' -Headers @{ Origin='https://attacker.example' } -Fields @{ csrf='first-run-form-token-v1'; email='admin@example.test'; password='a-secure-test-passphrase-with-15-chars' }
        if ($crossOrigin.StatusCode -ne 403) { throw 'Cross-origin state-changing request was not rejected.' }
        $authStage = 'invalid setup CSRF rejection'
        $invalidCsrf = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/setup' -Headers $formHeaders -Fields @{ csrf='invalid'; email='admin@example.test'; password='a-secure-test-passphrase-with-15-chars' }
        if ($invalidCsrf.StatusCode -ne 400) { throw 'Invalid setup CSRF token was not rejected.' }
        $authStage = 'first administrator setup'
        $setupResponse = Invoke-HouseholdForm -Uri 'http://localhost:8081/setup' -Headers @{ Origin = 'http://localhost:8081' } -Fields @{ csrf='first-run-form-token-v1'; email='admin@example.test'; password='a-secure-test-passphrase-with-15-chars' }
        if ($setupResponse.StatusCode -ne 302) { throw "First-run setup did not create administrator (HTTP $($setupResponse.StatusCode))." }
        $sessionCookie = [string]$setupResponse.Headers['Set-Cookie']
        $sessionCookieMatch = [regex]::Match($sessionCookie, 'householdhub_session=([0-9a-f]{64})')
        if (-not $sessionCookieMatch.Success -or $sessionCookie -notmatch 'httponly' -or $sessionCookie -notmatch 'secure' -or $sessionCookie -notmatch 'samesite=strict') { throw 'Session cookie is missing required security attributes.' }
        $sessionToken = $sessionCookieMatch.Groups[1].Value
        $authStage = 'authenticated account page'
        $account = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie="householdhub_session=$sessionToken" }
        if ($account.StatusCode -ne 200 -or $account.Content -notmatch 'administrator access') { throw 'Authenticated administrator account page failed.' }
        $csrfMatch = [regex]::Match($account.Content, "action='/logout'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $csrfMatch.Success) { throw 'Account page did not include a session-bound CSRF token.' }
        $authStage = 'logout'
        $logout = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/logout' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$csrfMatch.Groups[1].Value }
        if ($logout.StatusCode -ne 302) { throw "Logout failed (HTTP $($logout.StatusCode))." }
        $authStage = 'successful login'
        $login = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; email='admin@example.test'; password='a-secure-test-passphrase-with-15-chars' }
        $loginCookieMatch = [regex]::Match([string]$login.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if ($login.StatusCode -ne 302 -or -not $loginCookieMatch.Success) { throw 'Valid login failed to issue a fresh session.' }
        $loginToken = $loginCookieMatch.Groups[1].Value
        if ($loginToken -eq $sessionToken) { throw 'Session identifier was not rotated on login.' }
        $authStage = 'generic failed login'
        $badLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; email='missing@example.test'; password='bad-password' }
        if ($badLogin.StatusCode -ne 401 -or $badLogin.Content -notmatch 'Sign in failed' -or $badLogin.Content -match 'missing@example') { throw 'Login failure was not generic.' }
        $authStage = 'password change and session revocation'
        $accountAfterLogin = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie="householdhub_session=$loginToken" }
        $passwordCsrf = [regex]::Match($accountAfterLogin.Content, "action='/account/password'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $passwordCsrf.Success) { throw 'Password-change form did not include a session-bound CSRF token.' }
        $changePassword = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/account/password' -Headers ($formHeaders + @{ Cookie="householdhub_session=$loginToken" }) -Fields @{ csrf=$passwordCsrf.Groups[1].Value; currentPassword='a-secure-test-passphrase-with-15-chars'; newPassword='a-different-secure-passphrase-for-this-test' }
        $rotatedCookieMatch = [regex]::Match([string]$changePassword.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if ($changePassword.StatusCode -ne 302 -or -not $rotatedCookieMatch.Success) { throw 'Password change failed to rotate the current session.' }
        $rotatedToken = $rotatedCookieMatch.Groups[1].Value
        if ($rotatedToken -eq $loginToken) { throw 'Password change did not rotate the current session.' }
        $authStage = 'old session revocation'
        $oldSession = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie="householdhub_session=$loginToken" }
        if ($oldSession.Content -notmatch 'Sign in') { throw 'Password change did not revoke the prior session.' }
        $newLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; email='admin@example.test'; password='a-different-secure-passphrase-for-this-test' }
        if ($newLogin.StatusCode -ne 302) { throw 'Changed password cannot be used to authenticate.' }
        foreach ($expiry in @('absolute', 'idle')) {
            $authStage = "$expiry session expiry"
            $expiryLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; email='admin@example.test'; password='a-different-secure-passphrase-for-this-test' }
            $expiryCookieMatch = [regex]::Match([string]$expiryLogin.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
            if ($expiryLogin.StatusCode -ne 302 -or -not $expiryCookieMatch.Success) { throw "Could not create a session for $expiry expiry test." }
            $expiryHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($expiryCookieMatch.Groups[1].Value))).ToLowerInvariant()
            if ($expiry -eq 'absolute') { $expirySql = "UPDATE householdhub.sessions SET expires_at=now()-interval '1 second' WHERE token_hash='$expiryHash'" }
            else { $expirySql = "UPDATE householdhub.sessions SET last_seen_at=now()-interval '31 minutes' WHERE token_hash='$expiryHash'" }
            $expiryUpdate = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -c $expirySql
            if ($LASTEXITCODE -ne 0 -or $expiryUpdate -notmatch 'UPDATE 1') { throw "Could not prepare the $expiry expiry test." }
            $expiredAccount = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie="householdhub_session=$($expiryCookieMatch.Groups[1].Value)" }
            if ($expiredAccount.Content -notmatch 'Sign in') { throw "Session was not rejected after $expiry expiry." }
        }
        $again = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/setup' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; email='second@example.test'; password='another-secure-test-passphrase' }
        if ($again.StatusCode -ne 404) { throw 'First-run setup remained available after administrator creation.' }
    } catch { throw "Authentication integration failed during ${authStage}: $($_.Exception.ToString())" }

    $liveResponse = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/health/live'
    if ($liveResponse.StatusCode -ne 200 -or $liveResponse.Content -notmatch '"status":"ok"') {
        throw "Liveness failed: $($liveResponse.Content)"
    }

    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $proxyStartupOutput = docker run --rm --network none -e ASPNETCORE_ENVIRONMENT=Production -e 'ConnectionStrings__Default=Host=localhost;Database=test;Username=test' --entrypoint dotnet household-hub-app HouseholdHub.dll 2>&1 | Out-String
    $proxyStartupExitCode = $LASTEXITCODE
    if ($proxyStartupExitCode -eq 0 -or $proxyStartupOutput -notmatch 'TRUSTED_PROXY_IPS') {
        $ErrorActionPreference = $previousErrorAction
        throw 'Production startup did not fail when trusted proxy addresses are missing.'
    }
    $startupOutput = docker run --rm --network none -e ASPNETCORE_ENVIRONMENT=Production -e RequireTrustedProxy=false -e 'ConnectionStrings__Default=Host=localhost;Database=test;Username=test' --entrypoint dotnet household-hub-app HouseholdHub.dll 2>&1 | Out-String
    $startupExitCode = $LASTEXITCODE
    $ErrorActionPreference = $previousErrorAction
    if ($startupExitCode -eq 0 -or $startupOutput -notmatch 'DB_PASSWORD_FILE') {
        throw 'Production startup did not fail with a clear missing-secret error.'
    }

    Write-Output 'PASS: app and database health, readiness, per-response CSP nonce, and fail-closed production startup.'
}
finally {
    # HTTP responses are kept in memory; no temporary files need cleanup.
    if ($script:AuthHttpClient) { $script:AuthHttpClient.Dispose() }
}
