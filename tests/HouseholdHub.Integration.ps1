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
    if ($contentSecurityPolicy -notmatch "style-src 'self' 'nonce-[^']+'") { throw 'CSP must allow the same-origin stylesheet and preserve its nonce source.' }
    if ($homeResponse.Content -notmatch "<link rel='stylesheet' href='/app.css'>") { throw 'Page did not reference the app stylesheet.' }
    $appCss = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/app.css'
    if ($appCss.StatusCode -ne 200 -or $appCss.Content -notmatch '\.sidebar') { throw 'Public app stylesheet was missing or incomplete.' }

    $formHeaders = @{ Origin = 'http://127.0.0.1:8081' }
    $httpHandler = [System.Net.Http.HttpClientHandler]::new()
    $httpHandler.AllowAutoRedirect = $false
    $httpHandler.UseCookies = $false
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
        $authStage = 'admin account management authorization'
        $adminPage = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie="householdhub_session=$sessionToken" }
        if ($adminPage.StatusCode -ne 200 -or $adminPage.Content -notmatch 'Pending invitations') { throw 'Administrator account management page failed.' }
        $inviteCsrf = [regex]::Match($adminPage.Content, "action='/admin/invite'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $inviteCsrf.Success) { throw 'Invitation form CSRF token was missing.' }
        $authStage = 'single use invitation creation'
        $inviteResponse = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$inviteCsrf.Groups[1].Value; email='member@example.test' }
        $inviteMatch = [regex]::Match($inviteResponse.Content, '<code>([0-9a-f]{64})</code>')
        if ($inviteResponse.StatusCode -ne 200 -or -not $inviteMatch.Success -or $inviteResponse.Content -match '/invite/claim\?code=') { throw 'Invitation was not issued safely.' }
        $inviteCode = $inviteMatch.Groups[1].Value
        $authStage = 'invitation claim'
        $claim = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/invite/claim' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; code=$inviteCode; password='a-member-secure-passphrase-with-15-chars' }
        $claimCookie = [regex]::Match([string]$claim.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if ($claim.StatusCode -ne 302 -or -not $claimCookie.Success) { throw "Invitation claim did not issue a fresh session (HTTP $($claim.StatusCode))." }
        $claimAgain = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/invite/claim' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; code=$inviteCode; password='a-member-secure-passphrase-with-15-chars' }
        if ($claimAgain.StatusCode -ne 400) { throw 'Invitation code was reusable.' }
        $duplicateMember = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$inviteCsrf.Groups[1].Value; email='member@example.test' }
        if ($duplicateMember.StatusCode -ne 409) { throw 'An active account received another invitation.' }
        $invalidInviteCsrf = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf='invalid'; email='csrf@example.test' }
        if ($invalidInviteCsrf.StatusCode -ne 400) { throw 'Invalid administrator CSRF token was accepted.' }
        $authStage = 'revoked and expired invitations'
        foreach ($kind in @('revoked', 'expired')) {
            $testInvite = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$inviteCsrf.Groups[1].Value; email="$kind@example.test" }
            $testCode = [regex]::Match($testInvite.Content, '<code>([0-9a-f]{64})</code>')
            if ($testInvite.StatusCode -ne 200 -or -not $testCode.Success) { throw "Could not issue $kind invitation." }
            $codeHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($testCode.Groups[1].Value))).ToLowerInvariant()
            if ($kind -eq 'revoked') {
                $revoke = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invites/revoke' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$inviteCsrf.Groups[1].Value; hash=$codeHash }
                if ($revoke.StatusCode -ne 302) { throw 'Invitation revocation failed.' }
            } else {
                $expire = docker exec $dbId psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -c "UPDATE householdhub.invitations SET expires_at=now()-interval '1 second' WHERE token_hash='$codeHash'"
                if ($LASTEXITCODE -ne 0 -or $expire -notmatch 'UPDATE 1') { throw 'Could not expire test invitation.' }
            }
            $rejected = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/invite/claim' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; code=$testCode.Groups[1].Value; password='a-member-secure-passphrase-with-15-chars' }
            if ($rejected.StatusCode -ne 400) { throw "$kind invitation was accepted." }
        }
        $authStage = 'concurrent invitation claim'
        $parallelInvite = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$inviteCsrf.Groups[1].Value; email='concurrent@example.test' }
        $parallelCode = [regex]::Match($parallelInvite.Content, '<code>([0-9a-f]{64})</code>')
        if ($parallelInvite.StatusCode -ne 200 -or -not $parallelCode.Success) { throw 'Could not prepare concurrent invitation claim.' }
        $parallelRequests = @()
        $parallelTasks = @()
        try {
            foreach ($attempt in 1..2) {
                $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, 'http://127.0.0.1:8081/invite/claim')
                [void]$request.Headers.TryAddWithoutValidation('Origin', 'http://127.0.0.1:8081')
                $claimFields = [System.Collections.Generic.Dictionary[string,string]]::new()
                $claimFields.Add('csrf', 'first-run-form-token-v1')
                $claimFields.Add('code', $parallelCode.Groups[1].Value)
                $claimFields.Add('password', 'a-concurrent-secure-passphrase-for-test')
                $request.Content = [System.Net.Http.FormUrlEncodedContent]::new($claimFields)
                $parallelRequests += $request
                $parallelTasks += $script:AuthHttpClient.SendAsync($request)
            }
            $parallelResponses = @($parallelTasks | ForEach-Object { $_.GetAwaiter().GetResult() })
            $codes = @($parallelResponses | ForEach-Object { [int]$_.StatusCode } | Sort-Object)
            if ($codes.Count -ne 2 -or $codes[0] -ne 302 -or $codes[1] -ne 400) { throw "Concurrent claims returned $($codes -join ', ') instead of one success and one rejection." }
        } finally {
            foreach ($response in $parallelResponses) { $response.Dispose() }
            foreach ($request in $parallelRequests) { $request.Dispose() }
        }
        $authStage = 'member login'
        $memberLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; email='member@example.test'; password='a-member-secure-passphrase-with-15-chars' }
        $memberCookie = [regex]::Match([string]$memberLogin.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if ($memberLogin.StatusCode -ne 302 -or -not $memberCookie.Success) { throw 'Invited member could not sign in.' }
        $memberToken = $memberCookie.Groups[1].Value
        $standardDenied = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie="householdhub_session=$memberToken" } -SkipHttpErrorCheck
        if ($standardDenied.StatusCode -ne 404) { throw 'Standard user could access administrator account management.' }
        $standardInviteDenied = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie="householdhub_session=$memberToken" }) -Fields @{ csrf=$inviteCsrf.Groups[1].Value; email='forbidden@example.test' }
        if ($standardInviteDenied.StatusCode -ne 404) { throw 'Standard user could issue an invitation.' }
        $authStage = 'member removal and restore'
        $adminPage = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie="householdhub_session=$sessionToken" }
        $adminCsrf = [regex]::Match($adminPage.Content, "action='/admin/remove'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $window = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/recovery-window' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$adminCsrf.Groups[1].Value; days='1' }
        if ($window.StatusCode -ne 302) { throw 'Recovery window could not be configured.' }
        $memberId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.users WHERE email_normalized='MEMBER@EXAMPLE.TEST'"
        if (-not $adminCsrf.Success -or $LASTEXITCODE -ne 0 -or -not $memberId) { throw 'Could not prepare the member removal check.' }
        $adminId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.users WHERE email_normalized='ADMIN@EXAMPLE.TEST'"
        $lastAdminRemoval = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/remove' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$adminCsrf.Groups[1].Value; id=$adminId.Trim(); password='a-secure-test-passphrase-with-15-chars'; confirm='yes' }
        if ($lastAdminRemoval.StatusCode -ne 400) { throw 'The last active administrator could be removed.' }
        $removed = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/remove' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$adminCsrf.Groups[1].Value; id=$memberId.Trim(); password='a-secure-test-passphrase-with-15-chars'; confirm='yes' }
        if ($removed.StatusCode -ne 302) { throw 'Administrator could not remove the invited member.' }
        $duplicateRecoverable = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$inviteCsrf.Groups[1].Value; email='member@example.test' }
        if ($duplicateRecoverable.StatusCode -ne 409) { throw 'Recoverable account received another invitation.' }
        $removedLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; email='member@example.test'; password='a-member-secure-passphrase-with-15-chars' }
        if ($removedLogin.StatusCode -ne 401) { throw 'Removed member could still log in.' }
        $retentionDays = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT (purge_after::date-removed_at::date) FROM householdhub.users WHERE id='$($memberId.Trim())'"
        if ($LASTEXITCODE -ne 0 -or $retentionDays.Trim() -ne '1') { throw 'Configured recovery window was not applied to removal.' }
        $revokedMember = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie="householdhub_session=$memberToken" }
        if ($revokedMember.Content -notmatch 'Sign in') { throw 'Removed member session remained active.' }
        $adminPage = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie="householdhub_session=$sessionToken" }
        if ($adminPage.Content -notmatch 'removed [0-9]{4}-[0-9]{2}-[0-9]{2} [0-9:]{8}Z; recovery until [0-9]{4}-') { throw 'Administrator view omitted removal or recovery dates.' }
        $restoreCsrf = [regex]::Match($adminPage.Content, "action='/admin/restore'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $restored = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/restore' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$restoreCsrf.Groups[1].Value; id=$memberId.Trim() }
        if (-not $restoreCsrf.Success -or $restored.StatusCode -ne 302) { throw 'Member could not be restored during the recovery window.' }
        $memberRelogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf='first-run-form-token-v1'; email='member@example.test'; password='a-member-secure-passphrase-with-15-chars' }
        if ($memberRelogin.StatusCode -ne 302) { throw 'Restored member could not authenticate with a new session.' }
        $previousSession = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie="householdhub_session=$memberToken" }
        if ($previousSession.Content -notmatch 'Sign in') { throw 'Restore revived a removed member session.' }
        $authStage = 'expired account purge'
        $removedAgain = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/remove' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$adminCsrf.Groups[1].Value; id=$memberId.Trim(); password='a-secure-test-passphrase-with-15-chars'; confirm='yes' }
        if ($removedAgain.StatusCode -ne 302) { throw 'Could not prepare expired account purge.' }
        $expireAccount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -c "UPDATE householdhub.users SET purge_after=now()-interval '1 second' WHERE id='$($memberId.Trim())'"
        if ($LASTEXITCODE -ne 0 -or $expireAccount -notmatch 'UPDATE 1') { throw 'Could not expire removed test account.' }
        $adminPageAfterPurge = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie="householdhub_session=$sessionToken" }
        $remaining = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.users WHERE id='$($memberId.Trim())'"
        if ($adminPageAfterPurge.StatusCode -ne 200 -or $LASTEXITCODE -ne 0 -or $remaining.Trim() -ne '0') { throw 'Expired removed account was not purged.' }
        $lateRestore = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/restore' -Headers ($formHeaders + @{ Cookie="householdhub_session=$sessionToken" }) -Fields @{ csrf=$restoreCsrf.Groups[1].Value; id=$memberId.Trim() }
        if ($lateRestore.StatusCode -ne 400) { throw 'Expired account could still be restored.' }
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
        $authStage = 'revoke all own sessions'
        $selfTokenMatch = [regex]::Match([string]$newLogin.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if (-not $selfTokenMatch.Success) { throw 'Could not prepare self-revocation check.' }
        $selfToken = $selfTokenMatch.Groups[1].Value
        $selfAccount = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie="householdhub_session=$selfToken" }
        $selfCsrf = [regex]::Match($selfAccount.Content, "action='/account/revoke-sessions'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $selfCsrf.Success) { throw 'Sign out all devices form was missing.' }
        $revokeAll = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/account/revoke-sessions' -Headers ($formHeaders + @{ Cookie="householdhub_session=$selfToken" }) -Fields @{ csrf=$selfCsrf.Groups[1].Value }
        if ($revokeAll.StatusCode -ne 302) { throw 'Could not revoke all own sessions.' }
        foreach ($token in @($selfToken, $rotatedToken)) {
            $revokedAccount = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie="householdhub_session=$token" }
            if ($revokedAccount.Content -notmatch 'Sign in') { throw 'Sign out all devices left a session active.' }
        }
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
