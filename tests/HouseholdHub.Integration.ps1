$ErrorActionPreference = 'Stop'
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

function Invoke-HouseholdForm
{
    param([string]$Uri, [hashtable]$Headers, [hashtable]$Fields)
    $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, $Uri)
    foreach ($header in $Headers.GetEnumerator())
    {
        [void]$request.Headers.TryAddWithoutValidation($header.Key, [string]$header.Value)
    }
    $encodedFields = foreach ($field in $Fields.GetEnumerator())
    {
        [Uri]::EscapeDataString([string]$field.Key) + '=' + [Uri]::EscapeDataString([string]$field.Value)
    }
    $request.Content = [System.Net.Http.StringContent]::new(($encodedFields -join '&'), [System.Text.Encoding]::UTF8, 'application/x-www-form-urlencoded')
    $response = $script:AuthHttpClient.SendAsync($request).GetAwaiter().GetResult()
    try
    {
        $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $responseHeaders = @{}
        foreach ($header in $response.Headers)
        {
            $responseHeaders[$header.Key] = @($header.Value) -join ', '
        }
        [pscustomobject]@{ StatusCode = [int]$response.StatusCode; Content = $body; Headers = $responseHeaders }
    }
    finally
    {
        $response.Dispose()
        $request.Dispose()
    }
}

try
{
    $composeArgs = @('-f', (Join-Path $root 'compose.yaml'), '-f', (Join-Path $root 'compose.dev.yaml'))
    $appId = docker compose @composeArgs ps --status running -q app
    if ($LASTEXITCODE -ne 0 -or -not $appId)
    {
        throw 'Start the Compose app before running this integration test.'
    }

    $health = docker inspect --format '{{.State.Health.Status}}' $appId
    if ($LASTEXITCODE -ne 0 -or $health -ne 'healthy')
    {
        throw "Compose app is not healthy: $health"
    }

    $appUserId = docker exec $appId id -u
    if ($LASTEXITCODE -ne 0 -or $appUserId -eq '0')
    {
        throw 'Application container is running as root.'
    }

    $initialHome = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/'
    if ($initialHome.StatusCode -ne 200 -or $initialHome.Content -notmatch 'Create the first administrator')
    {
        throw 'Fresh PostgreSQL initialization did not enable first-administrator setup.'
    }

    # Reapplying the migration confirms it remains safe for existing volumes too.
    & (Join-Path $root 'scripts/Initialize-AuthSchema.ps1')
    if ($LASTEXITCODE -ne 0)
    {
        throw 'Authentication schema setup failed.'
    }

    $dbId = docker compose @composeArgs ps --status running -q db
    $dbNetworks = (docker inspect --format '{{json .NetworkSettings.Networks}}' $dbId | ConvertFrom-Json).PSObject.Properties.Name
    if ($LASTEXITCODE -ne 0 -or @($dbNetworks | Where-Object { $_ -match 'proxy' }).Count -gt 0)
    {
        throw 'Database is attached to the proxy network.'
    }
    $dbPorts = docker inspect --format '{{json .NetworkSettings.Ports}}' $dbId | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $dbPorts.'5432/tcp')
    {
        throw 'Database has a published host port.'
    }

    $runtimeRole = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT rolsuper::text || ':' || rolcreatedb::text || ':' || rolcreaterole::text FROM pg_roles WHERE rolname = 'householdhub_app'"
    if ($LASTEXITCODE -ne 0 -or $runtimeRole.Trim() -ne 'false:false:false')
    {
        throw "Runtime DB role is missing or overprivileged: $runtimeRole"
    }
    $runtimeCanCreate = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT has_schema_privilege('householdhub_app', 'householdhub', 'CREATE')"
    if ($LASTEXITCODE -ne 0 -or $runtimeCanCreate.Trim() -ne 'f')
    {
        throw 'Runtime DB role can create schema objects.'
    }

    $readyResponse = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/health/ready'
    if ($readyResponse.StatusCode -ne 200 -or $readyResponse.Content -notmatch '"database":"connected"')
    {
        throw "Readiness failed: $($readyResponse.Content)"
    }

    $homeResponse = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/'
    if ($homeResponse.StatusCode -ne 200)
    {
        throw 'Home page request failed.'
    }
    if ($homeResponse.Headers['Referrer-Policy'] -ne 'same-origin')
    {
        throw 'Form submissions need a same-origin referrer policy.'
    }
    $contentSecurityPolicy = $homeResponse.Headers['Content-Security-Policy']
    if ($contentSecurityPolicy -notmatch "style-src 'self' 'nonce-[^']+'")
    {
        throw 'CSP must allow the same-origin stylesheet and preserve its nonce source.'
    }
    if ($homeResponse.Content -notmatch "<link rel='stylesheet' href='(/app\.css\?v=[0-9a-f]{16})'>")
    {
        throw 'Page did not reference the app stylesheet by its fingerprint.'
    }
    $appCss = Invoke-WebRequest -Uri "http://127.0.0.1:8081$($Matches[1])"
    if ($appCss.StatusCode -ne 200 -or $appCss.Content -notmatch '\.sidebar')
    {
        throw 'Public app stylesheet was missing or incomplete.'
    }
    if ("$($appCss.Headers['Cache-Control'])" -notmatch 'immutable')
    {
        throw 'The fingerprinted stylesheet may be kept for good.'
    }
    $oldCss = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/app.css'
    if ("$($oldCss.Headers['Cache-Control'])" -ne 'no-cache')
    {
        throw 'A browser must ask again for the stylesheet address that has no fingerprint.'
    }

    $formHeaders = @{ Origin = 'http://127.0.0.1:8081' }
    $httpHandler = [System.Net.Http.HttpClientHandler]::new()
    $httpHandler.AllowAutoRedirect = $false
    $httpHandler.UseCookies = $false
    $script:AuthHttpClient = [System.Net.Http.HttpClient]::new($httpHandler)
    $authStage = 'cross-origin rejection'
    try
    {
        $crossOrigin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/setup' -Headers @{ Origin = 'https://attacker.example' } -Fields @{ csrf = 'first-run-form-token-v1'; email = 'admin@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        if ($crossOrigin.StatusCode -ne 403)
        {
            throw 'Cross-origin state-changing request was not rejected.'
        }
        $authStage = 'invalid setup CSRF rejection'
        $invalidCsrf = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/setup' -Headers $formHeaders -Fields @{ csrf = 'invalid'; email = 'admin@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        if ($invalidCsrf.StatusCode -ne 400)
        {
            throw 'Invalid setup CSRF token was not rejected.'
        }
        $authStage = 'setup code'
        $setupLog = docker logs $appId 2>&1 | Out-String
        $setupCodes = [regex]::Matches($setupLog, 'Setup code: ([0-9A-F]{5}(?:-[0-9A-F]{5}){3})')
        if ($initialHome.Content -notmatch "name='code'" -or $initialHome.Content -match 'Setup code: ' -or $setupCodes.Count -lt 1)
        {
            throw 'The setup code was not in the server log, or the page showed it.'
        }
        $setupCode = $setupCodes[$setupCodes.Count - 1].Groups[1].Value
        foreach ($wrongCode in @('', '00000-00000-00000-00000'))
        {
            $withoutCode = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/setup' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; code = $wrongCode; email = 'admin@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
            if ($withoutCode.StatusCode -ne 400 -or $withoutCode.Headers['Set-Cookie'] -or $withoutCode.Content -notmatch 'setup code was not accepted')
            {
                throw 'Setup accepted a wrong setup code.'
            }
        }
        $authStage = 'first administrator setup'
        $setupResponse = Invoke-HouseholdForm -Uri 'http://localhost:8081/setup' -Headers @{ Origin = 'http://localhost:8081' } -Fields @{ csrf = 'first-run-form-token-v1'; code = $setupCode; email = 'admin@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        if ($setupResponse.StatusCode -ne 302)
        {
            throw "First-run setup did not create administrator (HTTP $($setupResponse.StatusCode))."
        }
        $sessionCookie = [string]$setupResponse.Headers['Set-Cookie']
        $sessionCookieMatch = [regex]::Match($sessionCookie, 'householdhub_session=([0-9a-f]{64})')
        if (-not $sessionCookieMatch.Success -or $sessionCookie -notmatch 'httponly' -or $sessionCookie -notmatch 'secure' -or $sessionCookie -notmatch 'samesite=strict')
        {
            throw 'Session cookie is missing required security attributes.'
        }
        $sessionToken = $sessionCookieMatch.Groups[1].Value
        $authStage = 'authenticated account page'
        $account = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($account.StatusCode -ne 200 -or $account.Content -notmatch 'administrator access')
        {
            throw 'Authenticated administrator account page failed.'
        }
        $authStage = 'admin account management authorization'
        $adminPage = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($adminPage.StatusCode -ne 200 -or $adminPage.Content -notmatch 'Pending invitations')
        {
            throw 'Administrator account management page failed.'
        }
        $inviteCsrf = [regex]::Match($adminPage.Content, "action='/admin/invite'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $inviteCsrf.Success)
        {
            throw 'Invitation form CSRF token was missing.'
        }
        $authStage = 'single use invitation creation'
        $unconfirmedInvite = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $inviteCsrf.Groups[1].Value; email = 'member@example.test'; password = 'not-the-administrator-password' }
        if ($unconfirmedInvite.StatusCode -ne 400 -or $unconfirmedInvite.Content -match '<code>')
        {
            throw 'An invitation was created without the administrator password.'
        }
        $inviteResponse = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $inviteCsrf.Groups[1].Value; email = 'member@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        $inviteMatch = [regex]::Match($inviteResponse.Content, '<code>([0-9a-f]{64})</code>')
        if ($inviteResponse.StatusCode -ne 200 -or -not $inviteMatch.Success -or $inviteResponse.Content -match '/invite/claim\?code=')
        {
            throw 'Invitation was not issued safely.'
        }
        $inviteCode = $inviteMatch.Groups[1].Value
        $authStage = 'invitation claim'
        $claim = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/invite/claim' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; code = $inviteCode; password = 'a-member-secure-passphrase-with-15-chars' }
        $claimCookie = [regex]::Match([string]$claim.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if ($claim.StatusCode -ne 302 -or -not $claimCookie.Success)
        {
            throw "Invitation claim did not issue a fresh session (HTTP $($claim.StatusCode))."
        }
        $claimAgain = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/invite/claim' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; code = $inviteCode; password = 'a-member-secure-passphrase-with-15-chars' }
        if ($claimAgain.StatusCode -ne 400)
        {
            throw 'Invitation code was reusable.'
        }
        $duplicateMember = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $inviteCsrf.Groups[1].Value; email = 'member@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        if ($duplicateMember.StatusCode -ne 409)
        {
            throw 'An active account received another invitation.'
        }
        $invalidInviteCsrf = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = 'invalid'; email = 'csrf@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        if ($invalidInviteCsrf.StatusCode -ne 400)
        {
            throw 'Invalid administrator CSRF token was accepted.'
        }
        $authStage = 'revoked and expired invitations'
        foreach ($kind in @('revoked', 'expired'))
        {
            $testInvite = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $inviteCsrf.Groups[1].Value; email = "$kind@example.test"; password = 'a-secure-test-passphrase-with-15-chars' }
            $testCode = [regex]::Match($testInvite.Content, '<code>([0-9a-f]{64})</code>')
            if ($testInvite.StatusCode -ne 200 -or -not $testCode.Success)
            {
                throw "Could not issue $kind invitation."
            }
            $codeHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($testCode.Groups[1].Value))).ToLowerInvariant()
            if ($kind -eq 'revoked')
            {
                $revoke = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invites/revoke' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $inviteCsrf.Groups[1].Value; hash = $codeHash }
                if ($revoke.StatusCode -ne 302)
                {
                    throw 'Invitation revocation failed.'
                }
            }
            else
            {
                $expire = docker exec $dbId psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -c "UPDATE householdhub.invitations SET expires_at=now()-interval '1 second' WHERE token_hash='$codeHash'"
                if ($LASTEXITCODE -ne 0 -or $expire -notmatch 'UPDATE 1')
                {
                    throw 'Could not expire test invitation.'
                }
            }
            $rejected = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/invite/claim' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; code = $testCode.Groups[1].Value; password = 'a-member-secure-passphrase-with-15-chars' }
            if ($rejected.StatusCode -ne 400)
            {
                throw "$kind invitation was accepted."
            }
        }
        $authStage = 'concurrent invitation claim'
        $parallelInvite = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $inviteCsrf.Groups[1].Value; email = 'concurrent@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        $parallelCode = [regex]::Match($parallelInvite.Content, '<code>([0-9a-f]{64})</code>')
        if ($parallelInvite.StatusCode -ne 200 -or -not $parallelCode.Success)
        {
            throw 'Could not prepare concurrent invitation claim.'
        }
        $parallelRequests = @()
        $parallelTasks = @()
        try
        {
            foreach ($attempt in 1..2)
            {
                $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, 'http://127.0.0.1:8081/invite/claim')
                [void]$request.Headers.TryAddWithoutValidation('Origin', 'http://127.0.0.1:8081')
                $claimFields = [System.Collections.Generic.Dictionary[string, string]]::new()
                $claimFields.Add('csrf', 'first-run-form-token-v1')
                $claimFields.Add('code', $parallelCode.Groups[1].Value)
                $claimFields.Add('password', 'a-concurrent-secure-passphrase-for-test')
                $request.Content = [System.Net.Http.FormUrlEncodedContent]::new($claimFields)
                $parallelRequests += $request
                $parallelTasks += $script:AuthHttpClient.SendAsync($request)
            }
            $parallelResponses = @($parallelTasks | ForEach-Object { $_.GetAwaiter().GetResult() })
            $codes = @($parallelResponses | ForEach-Object { [int]$_.StatusCode } | Sort-Object)
            if ($codes.Count -ne 2 -or $codes[0] -ne 302 -or $codes[1] -ne 400)
            {
                throw "Concurrent claims returned $($codes -join ', ') instead of one success and one rejection."
            }
        }
        finally
        {
            foreach ($response in $parallelResponses)
            {
                $response.Dispose()
            }
            foreach ($request in $parallelRequests)
            {
                $request.Dispose()
            }
        }
        $authStage = 'member login'
        $memberLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; email = 'member@example.test'; password = 'a-member-secure-passphrase-with-15-chars' }
        $memberCookie = [regex]::Match([string]$memberLogin.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if ($memberLogin.StatusCode -ne 302 -or -not $memberCookie.Success)
        {
            throw 'Invited member could not sign in.'
        }
        $memberToken = $memberCookie.Groups[1].Value
        $authStage = 'household task lists and dashboard'
        $adminLists = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/lists' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($adminLists.StatusCode -ne 200 -or $adminLists.Content -notmatch "aria-label='Main navigation'.*Lists")
        {
            throw 'Authenticated list route or navigation failed.'
        }
        $createForm = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/lists/new' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $newListCsrf = [regex]::Match($createForm.Content, "action='/lists'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $newListCsrf.Success)
        {
            throw 'List form omitted CSRF token.'
        }
        $listCreated = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/lists' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $newListCsrf.Groups[1].Value; name = 'Private admin list'; description = 'Private notes'; shared = 'no' }
        if ($listCreated.StatusCode -ne 302)
        {
            throw 'Could not create a personal list.'
        }
        $privateListId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.task_lists WHERE name='Private admin list'"
        if ($LASTEXITCODE -ne 0 -or -not $privateListId)
        {
            throw 'Personal list was not stored.'
        }
        $sharedCreated = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/lists' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $newListCsrf.Groups[1].Value; name = 'Shared chores'; description = 'Household tasks'; shared = 'yes' }
        if ($sharedCreated.StatusCode -ne 302)
        {
            throw 'Could not create a shared list.'
        }
        $sharedListId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.task_lists WHERE name='Shared chores'"
        $sharedDetail = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $taskCsrf = [regex]::Match($sharedDetail.Content, "action='/lists/$($sharedListId.Trim())/tasks'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $taskCsrf.Success)
        {
            throw 'Task form omitted CSRF token.'
        }
        $invalidRecurrence = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $taskCsrf.Groups[1].Value; title = 'Invalid recurring task'; recurrence = 'weekly'; interval = '1'; priority = '2' }
        if ($invalidRecurrence.StatusCode -ne 400)
        {
            throw 'A recurring task without an anchor date was accepted.'
        }
        $memberIdForTask = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.users WHERE email_normalized='MEMBER@EXAMPLE.TEST'"
        $todayLocal = (docker compose @composeArgs exec -T -e TZ=America/Indianapolis app date +%F).Trim()
        if ($LASTEXITCODE -ne 0 -or $todayLocal -notmatch '^\d{4}-\d{2}-\d{2}$')
        {
            throw 'Could not determine the household date.'
        }
        $taskCreate = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $taskCsrf.Groups[1].Value; title = 'Take out bins'; description = 'Weekly household task'; dueDate = $todayLocal; dueTime = '09:00'; recurrence = 'weekly'; interval = '1'; scheduleScope = 'occurrence'; priority = '1'; notifications = 'yes'; assignee = $memberIdForTask.Trim() }
        if ($taskCreate.StatusCode -ne 302)
        {
            throw 'Could not create shared task.'
        }
        $taskId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.tasks WHERE title='Take out bins'"
        $scheduleCount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_recurrences WHERE task_id='$($taskId.Trim())' AND frequency='weekly'"
        $occurrenceCount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_occurrences WHERE task_id='$($taskId.Trim())' AND schedule_version=1"
        if ($scheduleCount.Trim() -ne '1' -or [int]$occurrenceCount.Trim() -lt 1)
        {
            throw 'Recurring rule or initial occurrence was not stored.'
        }
        $sharedDetail = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $dashboardTasks = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/dashboard' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($dashboardTasks.Content -notmatch 'Take out bins' -or $dashboardTasks.Content -notmatch 'Tasks due')
        {
            throw 'Dashboard omitted a due notification-enabled task.'
        }
        # A due task shows without a reminder, and one with only a date says so instead of naming midnight.
        $quietTask = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $taskCsrf.Groups[1].Value; title = 'Water plants today'; dueDate = $todayLocal; priority = '2' }
        $quietDue = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/dashboard' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $quietCard = [regex]::Match($quietDue.Content, "<li class='task-row[^>]*>(?:(?!</li>).)*Water plants today(?:(?!</li>).)*</li>").Value
        if ($quietTask.StatusCode -ne 302 -or $quietCard -notmatch 'Due today' -or $quietCard -match '12:00 AM|overdue|missed')
        {
            throw "A task due today without a reminder or a time was missing or shown wrongly: $quietCard"
        }
        $editTaskCsrf = [regex]::Match($sharedDetail.Content, "action='/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/edit'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $editTaskCsrf.Success)
        {
            throw 'Task edit form was missing.'
        }
        $editTask = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/edit" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $editTaskCsrf.Groups[1].Value; title = 'Take out bins'; description = 'Weekly household task edited'; dueDate = $todayLocal; dueTime = '09:00'; recurrence = 'weekly'; interval = '1'; scheduleScope = 'occurrence'; priority = '1'; notifications = 'yes'; assignee = $memberIdForTask.Trim() }
        if ($editTask.StatusCode -ne 302)
        {
            throw 'Task could not be edited.'
        }
        $oneTimeTaskCreate = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $taskCsrf.Groups[1].Value; title = 'Feed the cat'; description = 'One-time task'; priority = '2'; notifications = 'yes' }
        if ($oneTimeTaskCreate.StatusCode -ne 302)
        {
            throw 'Could not create a one-time shared task.'
        }
        $oneTimeTaskId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.tasks WHERE title='Feed the cat'"
        $ownerCanReadShared = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($ownerCanReadShared.StatusCode -ne 200 -or $ownerCanReadShared.Content -notmatch 'Take out bins')
        {
            throw 'Other active household member could not read shared list/task.'
        }
        $occurrencePage = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($occurrencePage.Content -notmatch 'Every week' -or $occurrencePage.Content -notmatch 'Occurrence history')
        {
            throw 'Recurring task details omitted the schedule or history.'
        }
        $occurrenceCsrf = [regex]::Match($occurrencePage.Content, "occurrences/[0-9a-f-]+/complete'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $occurrenceId = [regex]::Match($occurrencePage.Content, 'occurrences/([0-9a-f-]+)/complete').Groups[1].Value
        if (-not $occurrenceCsrf.Success -or -not $occurrenceId)
        {
            throw 'Pending occurrence omitted its completion action.'
        }
        $occurrenceUri = "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/occurrences/$occurrenceId/complete"
        $occurrenceDone = Invoke-HouseholdForm -Uri $occurrenceUri -Headers ($formHeaders + @{ Cookie = "householdhub_session=$memberToken" }) -Fields @{ csrf = $occurrenceCsrf.Groups[1].Value }
        $occurrenceRetry = Invoke-HouseholdForm -Uri $occurrenceUri -Headers ($formHeaders + @{ Cookie = "householdhub_session=$memberToken" }) -Fields @{ csrf = $occurrenceCsrf.Groups[1].Value }
        if ($occurrenceDone.StatusCode -ne 302 -or $occurrenceDone.Headers.Location -ne "/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())" -or $occurrenceRetry.StatusCode -ne 404)
        {
            throw 'Occurrence completion retry was not idempotent.'
        }
        $detailAfterOccurrence = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($detailAfterOccurrence.Content -notmatch 'Completed .* by member@example.test')
        {
            throw 'Occurrence history omitted its actor.'
        }
        $earlyAnchorDate = ([DateOnly]::ParseExact($todayLocal, 'yyyy-MM-dd').AddDays(1)).ToString('yyyy-MM-dd')
        $earlyEditPage = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $earlyEditCsrf = [regex]::Match($earlyEditPage.Content, "action='/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/edit'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $earlyEdit = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/edit" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $earlyEditCsrf.Groups[1].Value; title = 'Take out bins'; description = 'Edited recurrence'; dueDate = $earlyAnchorDate; dueTime = '09:00'; recurrence = 'weekly'; interval = '1'; scheduleScope = 'future'; priority = '1'; notifications = 'yes'; assignee = $memberIdForTask.Trim() }
        $earlyPage = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $earlyCsrf = [regex]::Match($earlyPage.Content, "occurrences/[0-9a-f-]+/complete'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $earlyOccurrenceId = [regex]::Match($earlyPage.Content, 'occurrences/([0-9a-f-]+)/complete').Groups[1].Value
        if ($earlyEdit.StatusCode -ne 302 -or -not $earlyCsrf.Success -or -not $earlyOccurrenceId)
        {
            throw 'Could not prepare early completion for the next recurrence.'
        }
        $earlyComplete = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/occurrences/$earlyOccurrenceId/complete" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$memberToken" }) -Fields @{ csrf = $earlyCsrf.Groups[1].Value; returnTo = '/dashboard' }
        $earlyNextSequence = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_occurrences WHERE task_id='$($taskId.Trim())' AND schedule_version=2 AND sequence_no=1 AND state='pending'"
        if ($earlyComplete.StatusCode -ne 302 -or $earlyComplete.Headers.Location -ne '/dashboard' -or $earlyNextSequence.Trim() -ne '1')
        {
            throw 'Early completion did not advance to the next fixed calendar occurrence.'
        }
        $scheduleEditPage = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $scheduleEditCsrf = [regex]::Match($scheduleEditPage.Content, "action='/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/edit'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $catchupDate = ([DateOnly]::ParseExact($todayLocal, 'yyyy-MM-dd').AddDays(-300)).ToString('yyyy-MM-dd')
        $scheduleEdit = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/edit" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $scheduleEditCsrf.Groups[1].Value; title = 'Take out bins'; description = 'Edited recurrence'; dueDate = $catchupDate; dueTime = '09:00'; recurrence = 'custom-days'; interval = '1'; scheduleScope = 'future'; priority = '1'; notifications = 'yes'; assignee = $memberIdForTask.Trim() }
        $editedVersionHistory = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_occurrences WHERE task_id='$($taskId.Trim())' AND schedule_version=1 AND state='completed'"
        $editedScheduleVersion = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT schedule_version FROM householdhub.task_recurrences WHERE task_id='$($taskId.Trim())' AND frequency='custom-days' AND interval_count=1"
        $earlyVersionHistory = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_occurrences WHERE task_id='$($taskId.Trim())' AND schedule_version=2 AND state='completed'"
        if ($scheduleEdit.StatusCode -ne 302 -or $editedVersionHistory.Trim() -ne '1' -or $earlyVersionHistory.Trim() -ne '1' -or $editedScheduleVersion.Trim() -ne '3')
        {
            throw 'Schedule edits did not preserve completed history and create a new recurrence version.'
        }
        $null = docker compose @composeArgs restart app
        if ($LASTEXITCODE -ne 0)
        {
            throw 'Could not restart the app for recurrence catch-up verification.'
        }
        $restartReady = $false
        for ($attempt = 0; $attempt -lt 30; $attempt++)
        {
            $health = docker inspect --format '{{.State.Health.Status}}' $appId; if ($health -eq 'healthy')
            {
                $restartReady = $true; break
            }; Start-Sleep -Seconds 1
        }
        if (-not $restartReady)
        {
            throw 'App did not become healthy after its recurrence scheduler restart.'
        }
        $generationUri = "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())"
        $generationCookie = "householdhub_session=$sessionToken"
        $generationJobs = @()
        for ($worker = 0; $worker -lt 3; $worker++)
        {
            $generationJobs += Start-Job -ScriptBlock { $r = Invoke-WebRequest -Uri $using:generationUri -Headers @{ Cookie = $using:generationCookie }; [int]$r.StatusCode }
        }
        $generationJobs | Wait-Job | Out-Null
        $generationStatuses = @($generationJobs | Receive-Job)
        $generationJobs | Remove-Job
        if ($generationStatuses.Count -ne 3 -or @($generationStatuses | Where-Object { $_ -ne 200 }).Count -gt 0)
        {
            throw 'Concurrent generation requests did not all complete.'
        }
        for ($pass = 0; $pass -lt 4; $pass++)
        {
            $null = Invoke-WebRequest -Uri $generationUri -Headers @{ Cookie = $generationCookie }
            $catchupCount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_occurrences WHERE task_id='$($taskId.Trim())' AND schedule_version=3"
            if ([int]$catchupCount.Trim() -ge 301)
            {
                break
            }
        }
        $catchupCount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_occurrences WHERE task_id='$($taskId.Trim())' AND schedule_version=3"
        $duplicateSequences = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*)-count(DISTINCT sequence_no) FROM householdhub.task_occurrences WHERE task_id='$($taskId.Trim())' AND schedule_version=3"
        if ([int]$catchupCount.Trim() -lt 301 -or $duplicateSequences.Trim() -ne '0')
        {
            throw 'Restart catch-up or concurrent generation did not produce a complete unique occurrence sequence.'
        }
        $stopPage = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $stopCsrf = [regex]::Match($stopPage.Content, "action='/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/edit'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $stopped = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($taskId.Trim())/edit" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $stopCsrf.Groups[1].Value; title = 'Take out bins'; description = 'Edited recurrence'; dueDate = ''; dueTime = ''; recurrence = 'none'; interval = '1'; scheduleScope = 'future'; priority = '1'; notifications = 'yes'; assignee = $memberIdForTask.Trim() }
        $stoppedScheduleCount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_recurrences WHERE task_id='$($taskId.Trim())' AND NOT enabled"
        $stoppedPendingCount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_occurrences WHERE task_id='$($taskId.Trim())' AND state='pending' AND due_at<=now()"
        $stoppedHistoryCount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_occurrences WHERE task_id='$($taskId.Trim())' AND state='completed'"
        if ($stopped.StatusCode -ne 302 -or $stoppedScheduleCount.Trim() -ne '1' -or [int]$stoppedHistoryCount.Trim() -lt 1 -or [int]$stoppedPendingCount.Trim() -lt 1)
        {
            throw 'Stopping recurrence removed completed history or an overdue occurrence, or left the schedule active.'
        }
        $privateDetailDenied = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($privateListId.Trim())/tasks/$($taskId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" } -SkipHttpErrorCheck
        if ($privateDetailDenied.StatusCode -ne 404)
        {
            throw 'Task detail exposed data across personal-list authorization.'
        }
        $ownerCannotReadPrivate = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($privateListId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" } -SkipHttpErrorCheck
        if ($ownerCannotReadPrivate.StatusCode -ne 404)
        {
            throw "Member accessed another user's personal list."
        }
        $memberListPage = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/lists/new' -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $memberListCsrf = [regex]::Match($memberListPage.Content, "action='/lists'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $memberListCsrf.Success)
        {
            throw 'Member list form omitted CSRF token.'
        }
        $memberPrivateCreate = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/lists' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$memberToken" }) -Fields @{ csrf = $memberListCsrf.Groups[1].Value; name = 'Member private list'; description = 'Recovery test'; shared = 'no' }
        if ($memberPrivateCreate.StatusCode -ne 302)
        {
            throw 'Member could not create personal list.'
        }
        $memberPrivateListId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.task_lists WHERE name='Member private list'"
        $memberSharedCreate = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/lists' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$memberToken" }) -Fields @{ csrf = $memberListCsrf.Groups[1].Value; name = 'Member shared list'; description = ''; shared = 'yes' }
        if ($memberSharedCreate.StatusCode -ne 302)
        {
            throw 'A shared list with an optional blank description could not be created.'
        }
        $memberSharedListId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.task_lists WHERE name='Member shared list'"
        $memberSharedPage = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($memberSharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $memberTaskCsrf = [regex]::Match($memberSharedPage.Content, "action='/lists/$($memberSharedListId.Trim())/tasks'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $blankTask = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($memberSharedListId.Trim())/tasks" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$memberToken" }) -Fields @{ csrf = $memberTaskCsrf.Groups[1].Value; title = 'Blank description task'; description = ''; priority = '2' }
        if ($blankTask.StatusCode -ne 302)
        {
            throw 'A task with an optional blank description could not be created.'
        }
        $completeCsrf = [regex]::Match($ownerCanReadShared.Content, "action='/lists/$($sharedListId.Trim())/tasks/$($oneTimeTaskId.Trim())/complete'.*?name='csrf' value='([0-9a-f]{64})'")
        if (-not $completeCsrf.Success)
        {
            throw 'Task completion form omitted CSRF token.'
        }
        $completed = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($oneTimeTaskId.Trim())/complete" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$memberToken" }) -Fields @{ csrf = $completeCsrf.Groups[1].Value }
        if ($completed.StatusCode -ne 302)
        {
            throw 'Shared task could not be completed by a household member.'
        }
        $historyCount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_completions WHERE task_id='$($oneTimeTaskId.Trim())' AND reopened_at IS NULL"
        $oneTimeDetail = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($oneTimeTaskId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($oneTimeDetail.Content -notmatch 'Completion history' -or $oneTimeDetail.Content -notmatch 'member@example.test')
        {
            throw 'One-time task details omitted completion history or its actor.'
        }
        $dashboardAfterComplete = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/dashboard' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($historyCount.Trim() -ne '1' -or $dashboardAfterComplete.Content -notmatch 'Take out bins' -or $dashboardAfterComplete.Content -match 'Feed the cat')
        {
            throw 'Completion history or dashboard filtering failed: stopped overdue occurrences must remain due, while the completed one-time task must be hidden.'
        }
        if ($dashboardAfterComplete.Content -notmatch 'Missed \d+ times . \d+ days ago' -or $dashboardAfterComplete.Content -match 'missed occurrence|\(s\)')
        {
            throw 'A missed task was worded wrongly.'
        }
        $reopenPage = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $reopenCsrf = [regex]::Match($reopenPage.Content, "action='/lists/$($sharedListId.Trim())/tasks/$($oneTimeTaskId.Trim())/reopen'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $reopenCsrf.Success)
        {
            throw 'Completed task omitted the reopen action.'
        }
        $reopened = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/tasks/$($oneTimeTaskId.Trim())/reopen" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$memberToken" }) -Fields @{ csrf = $reopenCsrf.Groups[1].Value }
        $historyTotal = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_completions WHERE task_id='$($oneTimeTaskId.Trim())'"
        if ($reopened.StatusCode -ne 302 -or $historyTotal.Trim() -ne '1')
        {
            throw "Reopening task failed (HTTP $($reopened.StatusCode), history rows $($historyTotal.Trim()))."
        }
        $authStage = 'simple lists'
        $adminCookie = @{ Cookie = "householdhub_session=$sessionToken" }
        $memberCookie = @{ Cookie = "householdhub_session=$memberToken" }
        $adminHeaders = $formHeaders + $adminCookie
        $simpleCreated = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/lists' -Headers $adminHeaders -Fields @{ csrf = $newListCsrf.Groups[1].Value; name = 'Groceries'; description = ''; shared = 'yes'; kind = 'simple' }
        $simpleListId = (docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.task_lists WHERE name='Groceries' AND is_simple").Trim()
        $simpleUri = "http://127.0.0.1:8081/lists/$simpleListId"
        $simplePage = Invoke-WebRequest -Uri $simpleUri -Headers $adminCookie
        if ($simpleCreated.StatusCode -ne 302 -or $simplePage.Content -notmatch "id='add-item'" -or $simplePage.Content -match 'Add task')
        {
            throw 'A simple list was not created with its add line.'
        }
        $simpleCsrf = [regex]::Match($simplePage.Content, "name='csrf' value='([0-9a-f]{64})'").Groups[1].Value
        foreach ($title in 'Milk', 'Eggs')
        {
            $added = Invoke-HouseholdForm -Uri "$simpleUri/items" -Headers $adminHeaders -Fields @{ csrf = $simpleCsrf; title = $title }
            if ($added.StatusCode -ne 302)
            {
                throw 'An item could not be added to a simple list.'
            }
        }
        $milkId = (docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.simple_list_items WHERE title='Milk'").Trim()
        $checked = Invoke-HouseholdForm -Uri "$simpleUri/items/$milkId/check" -Headers $adminHeaders -Fields @{ csrf = $simpleCsrf }
        $simplePage = Invoke-WebRequest -Uri $simpleUri -Headers $memberCookie
        if ($checked.StatusCode -ne 302 -or $simplePage.Content -notmatch 'Checked \(1\)' -or $simplePage.Content.IndexOf('Eggs') -gt $simplePage.Content.IndexOf('Milk'))
        {
            throw 'A checked item did not move below the unchecked items.'
        }
        $putBack = Invoke-HouseholdForm -Uri "$simpleUri/items/$milkId/uncheck" -Headers $adminHeaders -Fields @{ csrf = $simpleCsrf }
        $simplePage = Invoke-WebRequest -Uri $simpleUri -Headers $adminCookie
        if ($putBack.StatusCode -ne 302 -or $simplePage.Content -match 'Checked \(')
        {
            throw 'A checked item could not be put back.'
        }
        $null = Invoke-HouseholdForm -Uri "$simpleUri/items/$milkId/check" -Headers $adminHeaders -Fields @{ csrf = $simpleCsrf }
        $cleared = Invoke-HouseholdForm -Uri "$simpleUri/items/clear-checked" -Headers $adminHeaders -Fields @{ csrf = $simpleCsrf }
        $titles = (docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT string_agg(title, ',') FROM householdhub.simple_list_items WHERE list_id='$simpleListId'").Trim()
        if ($cleared.StatusCode -ne 302 -or $titles -ne 'Eggs')
        {
            throw 'Clearing checked items removed the wrong items.'
        }
        $blankItem = Invoke-HouseholdForm -Uri "$simpleUri/items" -Headers $adminHeaders -Fields @{ csrf = $simpleCsrf; title = '   ' }
        $taskOnSimple = Invoke-HouseholdForm -Uri "$simpleUri/tasks" -Headers $adminHeaders -Fields @{ csrf = $simpleCsrf; title = 'Not a task'; priority = '2' }
        $itemOnTaskList = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())/items" -Headers $adminHeaders -Fields @{ csrf = $simpleCsrf; title = 'Not an item' }
        if ($blankItem.StatusCode -ne 400 -or $taskOnSimple.StatusCode -ne 404 -or $itemOnTaskList.StatusCode -ne 404)
        {
            throw 'A blank item, or a task or item on the wrong kind of list, was accepted.'
        }
        $dashboard = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/dashboard' -Headers $adminCookie
        if ($dashboard.Content -match 'Eggs' -or $dashboard.Content -match "/lists/$simpleListId")
        {
            throw 'A simple list showed on the dashboard.'
        }
        $authStage = 'offline copy contents'
        $memberCopy = (Invoke-WebRequest -Uri 'http://127.0.0.1:8081/offline/pages' -Headers $memberCookie).Content | ConvertFrom-Json
        $adminCopy = (Invoke-WebRequest -Uri 'http://127.0.0.1:8081/offline/pages' -Headers $adminCookie).Content | ConvertFrom-Json
        $adminOnly = "/lists/$($privateListId.Trim())"
        if ($adminCopy.pages -notcontains $adminOnly -or $memberCopy.pages -contains $adminOnly -or $memberCopy.pages -notcontains "/lists/$simpleListId")
        {
            throw 'The offline page list did not match what the member can see.'
        }
        $anonymousCopy = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/offline/pages' -MaximumRedirection 0 -SkipHttpErrorCheck -ErrorAction SilentlyContinue
        if ($anonymousCopy.StatusCode -ne 302)
        {
            throw 'The offline page list was served without signing in.'
        }
        $authStage = 'knowledge pages and task links'
        $base = 'http://127.0.0.1:8081'
        $adminHeaders = $formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }
        $memberHeaders = $formHeaders + @{ Cookie = "householdhub_session=$memberToken" }
        $adminPageForm = Invoke-WebRequest -Uri "$base/pages/new" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $adminPageCsrf = [regex]::Match($adminPageForm.Content, "action='/pages'><input type='hidden' name='csrf' value='([0-9a-f]{64})'").Groups[1].Value
        $memberPageForm = Invoke-WebRequest -Uri "$base/pages/new" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $memberPageCsrf = [regex]::Match($memberPageForm.Content, "action='/pages'><input type='hidden' name='csrf' value='([0-9a-f]{64})'").Groups[1].Value
        if (-not $adminPageCsrf -or -not $memberPageCsrf)
        {
            throw 'Page editor omitted its CSRF token.'
        }
        function New-TestPage([hashtable]$Headers, [string]$Csrf, [string]$Title, [string]$Body, [string]$Shared)
        {
            $created = Invoke-HouseholdForm -Uri "$base/pages" -Headers $Headers -Fields @{ csrf = $Csrf; title = $Title; category = 'Appliances'; body = $Body; shared = $Shared }
            if ($created.StatusCode -ne 302 -or $created.Headers['Location'] -notmatch '^/pages/([0-9a-f-]{36})$')
            {
                throw "Could not create page '$Title' (HTTP $($created.StatusCode))."
            }
            $Matches[1]
        }
        $adminPrivatePage = New-TestPage $adminHeaders $adminPageCsrf 'Safe combination' 'Secret 42 zebra' 'no'
        # A page larger than the app-wide 16 KB request limit must save.
        $sharedPage = New-TestPage $adminHeaders $adminPageCsrf 'Furnace filter' ("# Steps`n`n1. Switch **off**`n<script>alert(1)</script>`n" + ('Long text. ' * 4000)) 'yes'
        $anonymousPage = Invoke-HouseholdForm -Uri "$base/pages" -Headers $formHeaders -Fields @{ csrf = $adminPageCsrf; title = 'Anonymous'; body = '' }
        if ($anonymousPage.StatusCode -ne 302 -or $anonymousPage.Headers['Location'] -ne '/login')
        {
            throw 'An anonymous request reached page creation.'
        }
        $badPageCsrf = Invoke-HouseholdForm -Uri "$base/pages" -Headers $adminHeaders -Fields @{ csrf = 'invalid'; title = 'Bad'; body = '' }
        $longPage = Invoke-HouseholdForm -Uri "$base/pages" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; title = 'Too long'; body = ('x' * 50001) }
        if ($badPageCsrf.StatusCode -ne 400 -or $longPage.StatusCode -ne 400 -or $longPage.Content -notmatch 'Shorten the page text')
        {
            throw 'Page creation accepted an invalid token or an oversized page.'
        }
        $sharedPageView = Invoke-WebRequest -Uri "$base/pages/$sharedPage" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($sharedPageView.Content -notmatch '<h2>Steps</h2>' -or $sharedPageView.Content -notmatch '<strong>off</strong>' -or $sharedPageView.Content -match '<script>alert')
        {
            throw 'Shared page formatting was missing or unsafe.'
        }
        foreach ($path in @("/pages/$adminPrivatePage", "/pages/$adminPrivatePage/edit"))
        {
            $deniedPage = Invoke-WebRequest -Uri "$base$path" -Headers @{ Cookie = "householdhub_session=$memberToken" } -SkipHttpErrorCheck
            if ($deniedPage.StatusCode -ne 404)
            {
                throw "Member opened another member's personal page at $path."
            }
        }
        $deniedEdit = Invoke-HouseholdForm -Uri "$base/pages/$adminPrivatePage/edit" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; version = '1'; title = 'Taken'; body = '' }
        $deniedDelete = Invoke-HouseholdForm -Uri "$base/pages/$adminPrivatePage/delete" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; confirm = 'yes' }
        if ($deniedEdit.StatusCode -ne 404 -or $deniedDelete.StatusCode -ne 404)
        {
            throw "Member changed another member's personal page."
        }
        $memberSearch = Invoke-WebRequest -Uri "$base/pages?q=zebra" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $adminSearch = Invoke-WebRequest -Uri "$base/pages?q=ZEBRA+safe&category=appliances" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $literalSearch = Invoke-WebRequest -Uri "$base/pages?q=%25" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($memberSearch.Content -match 'Safe combination' -or $adminSearch.Content -notmatch 'Safe combination' -or $adminSearch.Content -match 'Furnace filter' -or $literalSearch.Content -notmatch 'No matching pages')
        {
            throw 'Page search exposed a personal page or returned the wrong matches.'
        }
        # A member can edit a shared page but cannot make it personal. A stale edit must not replace a newer one.
        $memberEdit = Invoke-HouseholdForm -Uri "$base/pages/$sharedPage/edit" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; version = '1'; title = 'Furnace filter'; category = 'Appliances'; body = 'Member edit' }
        $staleEdit = Invoke-HouseholdForm -Uri "$base/pages/$sharedPage/edit" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; version = '1'; title = 'Furnace filter'; category = 'Appliances'; body = 'Stale admin edit'; shared = 'yes' }
        $pageAfterEdits = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT is_shared::text || ':' || version || ':' || body FROM householdhub.knowledge_pages WHERE id='$sharedPage'"
        if ($memberEdit.StatusCode -ne 302 -or $staleEdit.StatusCode -ne 409 -or $staleEdit.Content -notmatch 'Stale admin edit' -or $pageAfterEdits.Trim() -ne 'true:2:Member edit')
        {
            throw "Shared page editing lost an edit or changed visibility: $pageAfterEdits"
        }
        # Linking a personal page from a shared task warns first and changes nothing until the owner agrees.
        $taskPagesUri = "$base/lists/$($sharedListId.Trim())/tasks/$($oneTimeTaskId.Trim())/pages"
        $linkWarning = Invoke-HouseholdForm -Uri $taskPagesUri -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; page = $adminPrivatePage }
        $linksAfterWarning = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT (SELECT count(*) FROM householdhub.task_page_links) || ':' || (SELECT is_shared::text FROM householdhub.knowledge_pages WHERE id='$adminPrivatePage')"
        if ($linkWarning.StatusCode -ne 409 -or $linkWarning.Content -notmatch 'is private' -or $linksAfterWarning.Trim() -ne '0:false')
        {
            throw 'A shared task linked a personal page without a warning.'
        }
        $foreignLink = Invoke-HouseholdForm -Uri $taskPagesUri -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; page = $adminPrivatePage; share = 'yes' }
        if ($foreignLink.StatusCode -ne 404)
        {
            throw "Member linked or shared another member's personal page."
        }
        $sharedLink = Invoke-HouseholdForm -Uri $taskPagesUri -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; page = $sharedPage }
        $confirmedLink = Invoke-HouseholdForm -Uri $taskPagesUri -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; page = $adminPrivatePage; share = 'yes' }
        $taskUri = "$base/lists/$($sharedListId.Trim())/tasks/$($oneTimeTaskId.Trim())"
        $memberTaskView = Invoke-WebRequest -Uri $taskUri -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($sharedLink.StatusCode -ne 302 -or $confirmedLink.StatusCode -ne 302 -or $memberTaskView.Content -notmatch "<a href='/pages/$sharedPage'>Furnace filter</a>" -or $memberTaskView.Content -notmatch "<a href='/pages/$adminPrivatePage'>Safe combination</a>")
        {
            throw 'Linked pages were missing from the shared task.'
        }
        # Making a linked page personal again hides its title from everyone else and labels it for the owner.
        $unshare = Invoke-HouseholdForm -Uri "$base/pages/$adminPrivatePage/edit" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; version = '2'; title = 'Safe combination'; category = 'Appliances'; body = 'Secret 42 zebra' }
        $memberTaskView = Invoke-WebRequest -Uri $taskUri -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $adminTaskView = Invoke-WebRequest -Uri $taskUri -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($unshare.StatusCode -ne 302 -or $memberTaskView.Content -match 'Safe combination' -or $adminTaskView.Content -notmatch 'Private page. Other members cannot see this link.')
        {
            throw 'A page made personal was still exposed through a shared task.'
        }
        $unlink = Invoke-HouseholdForm -Uri "$taskPagesUri/remove" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; page = $adminPrivatePage }
        if ($unlink.StatusCode -ne 302)
        {
            throw 'A page link could not be removed from a task.'
        }
        # Links between pages follow the same rule, and backlinks show only what the reader can open.
        $pageLinkWarning = Invoke-HouseholdForm -Uri "$base/pages/$sharedPage/links" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; page = $adminPrivatePage }
        $pageLink = Invoke-HouseholdForm -Uri "$base/pages/$adminPrivatePage/links" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; page = $sharedPage }
        # Every part of the path above a page is a link, and a page below the first level always has a way back.
        $trailView = Invoke-WebRequest -Uri "$base/pages/$sharedPage" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $trailEdit = Invoke-WebRequest -Uri "$base/pages/$sharedPage/edit" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($trailView.Content -notmatch "<a href='/dashboard'>Home</a>.*<a href='/pages'>Pages</a>.*aria-current='page'>Furnace filter<" -or $trailView.Content -notmatch "class='back-button wide-only' href='/pages'" -or $trailEdit.Content -notmatch "class='back-button' href='/pages/$sharedPage'")
        {
            throw 'A page was missing its breadcrumbs or back button.'
        }
        $selfLink = Invoke-HouseholdForm -Uri "$base/pages/$sharedPage/links" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; page = $sharedPage }
        $adminBacklinks = Invoke-WebRequest -Uri "$base/pages/$sharedPage" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $memberBacklinks = Invoke-WebRequest -Uri "$base/pages/$sharedPage" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($pageLinkWarning.StatusCode -ne 409 -or $pageLink.StatusCode -ne 302 -or $pageLink.Headers['Location'] -ne "/pages/$adminPrivatePage/edit#links" -or $selfLink.StatusCode -ne 404 -or $adminBacklinks.Content -notmatch 'Safe combination' -or $memberBacklinks.Content -match 'Safe combination' -or $memberBacklinks.Content -notmatch 'Feed the cat')
        {
            throw 'Page links or backlinks did not follow page visibility.'
        }
        $authStage = 'page images and files'
        function Send-PageFile([string]$Page, [hashtable]$Headers, [string]$Csrf, [string]$Name, [byte[]]$Bytes)
        {
            $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, "$base/pages/$Page/files")
            foreach ($header in $Headers.GetEnumerator())
            {
                [void]$request.Headers.TryAddWithoutValidation($header.Key, [string]$header.Value)
            }
            $multipart = [System.Net.Http.MultipartFormDataContent]::new()
            $multipart.Add([System.Net.Http.StringContent]::new($Csrf), 'csrf')
            $multipart.Add([System.Net.Http.ByteArrayContent]::new($Bytes), 'file', $Name)
            $request.Content = $multipart
            $response = $script:AuthHttpClient.SendAsync($request).GetAwaiter().GetResult()
            try
            {
                [pscustomobject]@{ StatusCode = [int]$response.StatusCode; Content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() }
            }
            finally
            {
                $response.Dispose(); $request.Dispose()
            }
        }
        function Get-PageFileId([string]$Name)
        {
            $id = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.page_files WHERE name='$Name'"
            if ($LASTEXITCODE -ne 0 -or -not $id)
            {
                throw "Uploaded file '$Name' was not recorded."
            }
            $id.Trim()
        }
        function Test-StoredFile([string]$Id)
        {
            docker exec $appId test -f "/data/page-files/$($Id.Replace('-', ''))"
            $LASTEXITCODE -eq 0
        }
        $png = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==')
        $pdf = [System.Text.Encoding]::ASCII.GetBytes("%PDF-1.4`n%%EOF")
        # A page without files stays clean, and the form waits in a closed dialog.
        $withoutFiles = Invoke-WebRequest -Uri "$base/pages/$sharedPage" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $editing = Invoke-WebRequest -Uri "$base/pages/$sharedPage/edit" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $withForm = Invoke-WebRequest -Uri "$base/pages/$sharedPage/edit?add=file" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($withoutFiles.Content -match 'Images and files|Add images|Link a page|No other pages|Related pages|Delete this page' -or $editing.Content -notmatch 'Add images' -or $editing.Content -notmatch "id=.links.>.h2>Related pages" -or $editing.Content -notmatch 'Delete this page' -or $editing.Content -notmatch "<dialog id='add-file' aria-labelledby='add-file-title'>" -or $withForm.Content -notmatch "aria-labelledby='add-file-title' open>")
        {
            throw 'The page was not clean, or editing it lacked files, links or deletion.'
        }
        $sharedPng = Send-PageFile $sharedPage $memberHeaders $memberPageCsrf 'panel.png' $png
        $privatePdf = Send-PageFile $adminPrivatePage $adminHeaders $adminPageCsrf 'safe.html' $pdf
        if ($sharedPng.StatusCode -ne 302 -or $privatePdf.StatusCode -ne 302)
        {
            throw "File uploads failed (image $($sharedPng.StatusCode), PDF $($privatePdf.StatusCode))."
        }
        $sharedPngId = Get-PageFileId 'panel.png'
        $privatePdfId = Get-PageFileId 'safe.html.pdf'
        $largest = [byte[]]::new(10MB); $pdf.CopyTo($largest, 0)
        $tooLarge = [byte[]]::new(10MB + 1); $pdf.CopyTo($tooLarge, 0)
        $largestUpload = Send-PageFile $sharedPage $adminHeaders $adminPageCsrf 'largest.pdf' $largest
        $tooLargeUpload = Send-PageFile $sharedPage $adminHeaders $adminPageCsrf 'toolarge.pdf' $tooLarge
        $disguised = Send-PageFile $sharedPage $adminHeaders $adminPageCsrf 'script.png' ([System.Text.Encoding]::ASCII.GetBytes('<svg onload=alert(1)>'))
        $emptyUpload = Send-PageFile $sharedPage $adminHeaders $adminPageCsrf 'empty.pdf' ([byte[]]::new(0))
        $forgedUpload = Send-PageFile $sharedPage $adminHeaders ('0' * 64) 'forged.png' $png
        $deniedUpload = Send-PageFile $adminPrivatePage $memberHeaders $memberPageCsrf 'denied.png' $png
        $uploadCodes = @($largestUpload, $tooLargeUpload, $disguised, $emptyUpload, $forgedUpload, $deniedUpload).StatusCode -join ','
        if ($disguised.Content -notmatch "aria-labelledby='add-file-title' open>.*role='alert'>Choose a JPEG")
        {
            throw 'A refused file did not open the dialog with the reason.'
        }
        if ($uploadCodes -ne '302,413,415,400,400,404')
        {
            throw "File upload limits returned $uploadCodes."
        }
        $memberImage = Invoke-WebRequest -Uri "$base/pages/$sharedPage/files/$sharedPngId" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ("$($memberImage.Headers['Cache-Control'])" -ne 'no-store')
        {
            throw 'A browser was allowed to keep a private page file.'
        }
        $adminPdf = Invoke-WebRequest -Uri "$base/pages/$adminPrivatePage/files/$privatePdfId" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $memberPdf = Invoke-WebRequest -Uri "$base/pages/$adminPrivatePage/files/$privatePdfId" -Headers @{ Cookie = "householdhub_session=$memberToken" } -SkipHttpErrorCheck
        # Naming a readable page must not open a file that belongs to another page.
        $crossPage = Invoke-WebRequest -Uri "$base/pages/$sharedPage/files/$privatePdfId" -Headers @{ Cookie = "householdhub_session=$memberToken" } -SkipHttpErrorCheck
        $anonymousImage = Invoke-WebRequest -Uri "$base/pages/$sharedPage/files/$sharedPngId"
        if ([string]$memberImage.Headers['Content-Type'] -ne 'image/png' -or [string]$memberImage.Headers['X-Content-Type-Options'] -ne 'nosniff' -or [Convert]::ToBase64String($memberImage.Content) -ne [Convert]::ToBase64String($png))
        {
            throw 'An uploaded image was not returned intact.'
        }
        if ([string]$adminPdf.Headers['Content-Type'] -ne 'application/pdf' -or [string]$adminPdf.Headers['Content-Disposition'] -notmatch '^attachment')
        {
            throw 'A PDF was not served as a download.'
        }
        if ($memberPdf.StatusCode -ne 404 -or $crossPage.StatusCode -ne 404 -or [string]$anonymousImage.Content -notmatch 'Sign in')
        {
            throw 'A page file was available to someone who cannot open its page.'
        }
        # An installed app has no back button, so images open on a page that has one and never replace the app.
        $filesList = Invoke-WebRequest -Uri "$base/pages/$sharedPage" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        $imageView = Invoke-WebRequest -Uri "$base/pages/$sharedPage/files/$sharedPngId/view" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($filesList.Content -match "href='/pages/$sharedPage/files/$sharedPngId'" -or $filesList.Content -notmatch "href='/pages/$sharedPage/files/$sharedPngId/view'>panel.png")
        {
            throw 'An image still opens without a way back.'
        }
        if ($imageView.Content -notmatch "class='back-button' href='/pages/$sharedPage'" -or $imageView.Content -notmatch "<img src='/pages/$sharedPage/files/$sharedPngId' alt='panel.png'>")
        {
            throw 'The image view was missing its image or its back button.'
        }
        # A photo holds its location in EXIF. The stored copy must not, but it must still be turned upright.
        $jpegStart = [Convert]::FromHexString('FFD8'); $jpegPicture = [Convert]::FromHexString('FFDA00021234FFD9')
        $exif = [Convert]::FromHexString('4578696600004D4D002A00000008000101120003000000010006000000000000')
        $gps = [System.Text.Encoding]::ASCII.GetBytes('GPS 39.7684N 86.1581W')
        $photo = [byte[]]($jpegStart + @(0xFF, 0xE1, 0, ($exif.Length + $gps.Length + 2)) + $exif + $gps + $jpegPicture + $gps)
        $cleanPhoto = [byte[]]($jpegStart + @(0xFF, 0xE1, 0, ($exif.Length + 2)) + $exif + $jpegPicture)
        $photoUpload = Send-PageFile $sharedPage $memberHeaders $memberPageCsrf 'photo.jpg' $photo
        $damagedUpload = Send-PageFile $sharedPage $memberHeaders $memberPageCsrf 'damaged.jpg' ([byte[]]$photo[0..40])
        if ($photoUpload.StatusCode -ne 302 -or $damagedUpload.StatusCode -ne 400 -or $damagedUpload.Content -notmatch 'looks damaged')
        {
            throw "Photo uploads returned $($photoUpload.StatusCode) and $($damagedUpload.StatusCode)."
        }
        $storedPhoto = Invoke-WebRequest -Uri "$base/pages/$sharedPage/files/$(Get-PageFileId 'photo.jpg')" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ([Convert]::ToHexString($storedPhoto.Content) -ne [Convert]::ToHexString($cleanPhoto))
        {
            throw 'An uploaded photo kept its location or lost its orientation.'
        }
        $placed = Invoke-HouseholdForm -Uri "$base/pages/$sharedPage/edit" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; version = '2'; title = 'Furnace filter'; category = 'Appliances'; body = "![Panel](file:$sharedPngId)" }
        $placedView = Invoke-WebRequest -Uri "$base/pages/$sharedPage" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($placed.StatusCode -ne 302 -or $placedView.Content -notmatch "<img src='/pages/$sharedPage/files/$sharedPngId' alt='Panel'")
        {
            throw "An image was not shown in the page text (HTTP $($placed.StatusCode))."
        }
        # Rows without contents fill the household's space so the next upload is refused.
        $fill = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -Atc "INSERT INTO householdhub.page_files(id,page_id,name,content_type,size) SELECT gen_random_uuid(),'$sharedPage','filler','image/png',10485760 FROM generate_series(1,203)"
        $fullUpload = Send-PageFile $sharedPage $adminHeaders $adminPageCsrf 'full.pdf' $largest
        $smallUpload = Send-PageFile $sharedPage $adminHeaders $adminPageCsrf 'small.png' $png
        $unfill = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -Atc "DELETE FROM householdhub.page_files WHERE name='filler'"
        if ($fill -notmatch 'INSERT 0 203' -or $unfill -notmatch 'DELETE 203' -or $fullUpload.StatusCode -ne 507 -or $smallUpload.StatusCode -ne 302)
        {
            throw "The household file limit was not applied (large $($fullUpload.StatusCode), small $($smallUpload.StatusCode))."
        }
        $largestId = Get-PageFileId 'largest.pdf'
        $deniedRemove = Invoke-HouseholdForm -Uri "$base/pages/$adminPrivatePage/files/$privatePdfId/remove" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; confirm = 'yes' }
        $wasStored = (Test-StoredFile $largestId) -and (Test-StoredFile $privatePdfId)
        # A backup holds this lock. Removing a file then must keep its contents until a later cleanup.
        $smallId = Get-PageFileId 'small.png'
        docker compose @composeArgs exec -d db psql -U householdhub -d householdhub -c 'SELECT pg_advisory_lock(728104238), pg_sleep(5)'
        $lockSql = "SELECT count(*) FROM pg_locks WHERE locktype='advisory' AND objid=728104238 AND mode='ExclusiveLock' AND granted"
        for ($try = 0; $try -lt 20 -and (docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc $lockSql).Trim() -ne '1'; $try++)
        {
            Start-Sleep -Milliseconds 100
        }
        $removedDuringBackup = Invoke-HouseholdForm -Uri "$base/pages/$sharedPage/files/$smallId/remove" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; confirm = 'yes' }
        if ($removedDuringBackup.StatusCode -ne 302 -or -not (Test-StoredFile $smallId))
        {
            throw 'A file removed during a backup did not keep its contents.'
        }
        for ($try = 0; $try -lt 40 -and (docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc $lockSql).Trim() -ne '0'; $try++)
        {
            Start-Sleep -Milliseconds 250
        }
        $removedFile = Invoke-HouseholdForm -Uri "$base/pages/$sharedPage/files/$largestId/remove" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; confirm = 'yes' }
        if ($deniedRemove.StatusCode -ne 404 -or $removedFile.StatusCode -ne 302 -or -not $wasStored -or (Test-StoredFile $largestId) -or (Test-StoredFile $smallId) -or -not (Test-StoredFile $privatePdfId))
        {
            throw 'Removing a file did not follow page access or left its contents behind.'
        }
        $leftovers = docker exec $appId sh -c 'ls /data/page-files/incoming | wc -l'
        if ($leftovers.Trim() -ne '0')
        {
            throw 'Refused uploads left partial files behind.'
        }
        $unconfirmedDelete = Invoke-HouseholdForm -Uri "$base/pages/$adminPrivatePage/delete" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf }
        $confirmedDelete = Invoke-HouseholdForm -Uri "$base/pages/$adminPrivatePage/delete" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; confirm = 'yes' }
        if ($unconfirmedDelete.StatusCode -ne 400 -or $confirmedDelete.StatusCode -ne 302)
        {
            throw 'Page deletion did not require confirmation or failed.'
        }
        if (Test-StoredFile $privatePdfId)
        {
            throw 'Deleting a page left its file contents behind.'
        }
        $memberPersonalPage = New-TestPage $memberHeaders $memberPageCsrf 'Member personal page' 'Recovery test' 'no'
        $memberUpload = Send-PageFile $memberPersonalPage $memberHeaders $memberPageCsrf 'member.png' $png
        if ($memberUpload.StatusCode -ne 302)
        {
            throw 'A member could not add a file to a personal page.'
        }
        $memberFileId = Get-PageFileId 'member.png'
        $memberSharedPageId = New-TestPage $memberHeaders $memberPageCsrf 'Member shared page' 'Kept after removal' 'yes'
        $authStage = 'shared calendar'
        $householdNow = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTimeOffset]::UtcNow, 'America/Indiana/Indianapolis')
        $todayIso = $householdNow.ToString('yyyy-MM-dd'); $soonIso = $householdNow.AddDays(3).ToString('yyyy-MM-dd')
        function New-TestEvent([hashtable]$Headers, [string]$Csrf, [hashtable]$Fields)
        {
            $created = Invoke-HouseholdForm -Uri "$base/calendar" -Headers $Headers -Fields (@{ csrf = $Csrf } + $Fields)
            if ($created.StatusCode -ne 302 -or [string]$created.Headers['Location'] -notmatch '/calendar/([0-9a-f-]{36})$')
            {
                throw "Could not create the event '$($Fields.title)' (HTTP $($created.StatusCode))."
            }
            $Matches[1]
        }
        function Get-Page([hashtable]$Headers, [string]$Path)
        {
            Invoke-WebRequest -Uri "$base$Path" -Headers $Headers -SkipHttpErrorCheck
        }
        $emptyDashboard = Get-Page $adminHeaders '/dashboard'
        if ($emptyDashboard.Content -match '<h2>Calendar</h2>')
        {
            throw 'Dashboard showed an empty calendar section.'
        }
        # The dashboard leads with what needs doing and ways to add something, without a promotional card.
        if ($emptyDashboard.Content -match "class='welcome'" -or $emptyDashboard.Content -notmatch "class='quick-add'.*\+ Task.*href='/calendar/new\?date=.*href='/pages/new'>\+ Page<.*href='/routines/new'")
        {
            throw 'The dashboard kept its promotional card or lacked the quick add buttons.'
        }
        $sharedEvent = New-TestEvent $adminHeaders $adminPageCsrf @{ title = 'Dentist <b>visit</b>'; startDate = $todayIso; startTime = '09:00'; endTime = '10:30'; location = 'Main St'; notes = "Bring card`nPark behind"; shared = 'yes' }
        $privateEvent = New-TestEvent $adminHeaders $adminPageCsrf @{ title = 'Admin surprise plan'; startDate = $todayIso; allDay = 'yes' }
        $weeklyEvent = New-TestEvent $adminHeaders $adminPageCsrf @{ title = 'Bin day'; startDate = '2026-01-05'; allDay = 'yes'; recurrence = 'weekly'; shared = 'yes' }
        $soonEvent = New-TestEvent $adminHeaders $adminPageCsrf @{ title = 'Visit from Sam'; startDate = $soonIso; startTime = '18:00'; shared = 'yes' }
        foreach ($path in @('/dashboard', '/calendar', '/calendar/upcoming'))
        {
            $memberView = Get-Page $memberHeaders $path; $adminView = Get-Page $adminHeaders $path
            if ($memberView.StatusCode -ne 200 -or $memberView.Content -notmatch 'Dentist &lt;b&gt;visit' -or $memberView.Content -match 'Admin surprise plan')
            {
                throw "Member calendar visibility failed on $path."
            }
            if ($adminView.Content -notmatch 'Admin surprise plan')
            {
                throw "Personal event was missing on $path."
            }
        }
        if ((Get-Page $memberHeaders '/dashboard').Content -notmatch 'Coming up.*Visit from Sam')
        {
            throw 'Dashboard omitted an upcoming event.'
        }
        $february = Get-Page $memberHeaders '/calendar?month=2026-02'
        if ([regex]::Matches($february.Content, "class='chip shared' href='/calendar/$weeklyEvent\?date=2026-02-(02|09|16|23)'").Count -ne 4)
        {
            throw 'Weekly event dates were wrong in the month view.'
        }
        foreach ($path in @('/calendar?month=0000-99&day=x', '/calendar?month=2199-12', '/calendar?month=2000-01', '/calendar?month=2026-01&day=2199-12-31', '/calendar/upcoming?from=2199-12-31', '/calendar/new?date=nonsense'))
        {
            if ((Get-Page $adminHeaders $path).StatusCode -ne 200)
            {
                throw "Calendar failed for $path."
            }
        }
        $eventView = Get-Page $memberHeaders "/calendar/$sharedEvent"
        if ($eventView.Content -notmatch '9:00 AM to 10:30 AM' -or $eventView.Content -notmatch 'Main St')
        {
            throw 'Event details were incomplete.'
        }
        foreach ($path in @("/calendar/$privateEvent", "/calendar/$privateEvent/edit"))
        {
            if ((Get-Page $memberHeaders $path).StatusCode -ne 404)
            {
                throw 'A member could open a personal event.'
            }
        }
        foreach ($attempt in @(@('edit', @{ version = '1'; title = 'Taken'; startDate = $todayIso; allDay = 'yes' }), @('delete', @{ confirm = 'yes' }), @('skip', @{ date = $todayIso })))
        {
            $denied = Invoke-HouseholdForm -Uri "$base/calendar/$privateEvent/$($attempt[0])" -Headers $memberHeaders -Fields (@{ csrf = $memberPageCsrf } + $attempt[1])
            if ($denied.StatusCode -ne 404)
            {
                throw "A member could $($attempt[0]) a personal event."
            }
        }
        if ((Invoke-HouseholdForm -Uri "$base/calendar" -Headers $adminHeaders -Fields @{ csrf = 'invalid'; title = 'Bad'; startDate = $todayIso; allDay = 'yes' }).StatusCode -ne 400)
        {
            throw 'Event creation accepted an invalid CSRF token.'
        }
        foreach ($bad in @(@{ title = 'Kept title'; startDate = $todayIso }, @{ title = 'Kept title'; startDate = $todayIso; startTime = '10:00'; endTime = '09:00' }, @{ title = 'Kept title'; startDate = '1999-01-01'; allDay = 'yes' }, @{ title = 'Kept title'; startDate = $todayIso; allDay = 'yes'; recurrence = 'hourly' }))
        {
            $rejected = Invoke-HouseholdForm -Uri "$base/calendar" -Headers $adminHeaders -Fields (@{ csrf = $adminPageCsrf } + $bad)
            if ($rejected.StatusCode -ne 400 -or $rejected.Content -notmatch 'form-problem' -or $rejected.Content -notmatch 'Kept title')
            {
                throw 'An invalid event was accepted or its form was lost.'
            }
        }
        # A member may edit a shared event but cannot make it personal. A stale save is held.
        $longNotes = [string]::new([char]0x20AC, 4000)
        $memberEdit = Invoke-HouseholdForm -Uri "$base/calendar/$sharedEvent/edit" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; version = '1'; title = 'Dentist moved'; startDate = $todayIso; startTime = '11:00'; notes = $longNotes }
        $staleEdit = Invoke-HouseholdForm -Uri "$base/calendar/$sharedEvent/edit" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; version = '1'; title = 'Stale title'; startDate = $todayIso; startTime = '12:00'; shared = 'yes' }
        $afterEdit = Get-Page $memberHeaders "/calendar/$sharedEvent"
        if ($memberEdit.StatusCode -ne 302 -or $staleEdit.StatusCode -ne 409 -or $staleEdit.Content -notmatch 'Stale title' -or $afterEdit.Content -notmatch 'Dentist moved' -or $afterEdit.Content -notmatch 'Shared with household')
        {
            throw 'Shared event editing or stale-save protection failed.'
        }
        # One date of a repeating event can be removed and put back. Unscheduled dates are refused.
        $skipHeaders = @{ Headers = $memberHeaders }
        if ((Invoke-HouseholdForm -Uri "$base/calendar/$weeklyEvent/skip" @skipHeaders -Fields @{ csrf = $memberPageCsrf; date = '2026-02-10' }).StatusCode -ne 404)
        {
            throw 'An unscheduled date was removed.'
        }
        if ((Invoke-HouseholdForm -Uri "$base/calendar/$weeklyEvent/skip" @skipHeaders -Fields @{ csrf = $memberPageCsrf; date = '2026-02-09' }).StatusCode -ne 302)
        {
            throw 'A repeating event date could not be removed.'
        }
        $february = Get-Page $memberHeaders '/calendar?month=2026-02'
        if ($february.Content -match "$weeklyEvent\?date=2026-02-09" -or $february.Content -notmatch "$weeklyEvent\?date=2026-02-16")
        {
            throw 'Removing one date changed the wrong dates.'
        }
        if ((Invoke-HouseholdForm -Uri "$base/calendar/$weeklyEvent/unskip" @skipHeaders -Fields @{ csrf = $memberPageCsrf; date = '2026-02-09' }).StatusCode -ne 302 -or (Get-Page $memberHeaders '/calendar?month=2026-02').Content -notmatch "$weeklyEvent\?date=2026-02-09")
        {
            throw 'A removed date could not be put back.'
        }
        # Changing the schedule clears removed dates; changing only the title keeps them.
        $null = Invoke-HouseholdForm -Uri "$base/calendar/$weeklyEvent/skip" @skipHeaders -Fields @{ csrf = $memberPageCsrf; date = '2026-02-09' }
        $renameWeekly = Invoke-HouseholdForm -Uri "$base/calendar/$weeklyEvent/edit" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; version = '1'; title = 'Bins out'; startDate = '2026-01-05'; allDay = 'yes'; recurrence = 'weekly'; shared = 'yes' }
        $keptSkip = (Get-Page $adminHeaders "/calendar/$weeklyEvent").Content -match 'Removed dates'
        $moveWeekly = Invoke-HouseholdForm -Uri "$base/calendar/$weeklyEvent/edit" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; version = '2'; title = 'Bins out'; startDate = '2026-01-06'; allDay = 'yes'; recurrence = 'weekly'; shared = 'yes' }
        if ($renameWeekly.StatusCode -ne 302 -or -not $keptSkip -or $moveWeekly.StatusCode -ne 302 -or (Get-Page $adminHeaders "/calendar/$weeklyEvent").Content -match 'Removed dates')
        {
            throw 'Removed dates were not kept or cleared as expected.'
        }
        # Task links follow the visibility of both sides.
        $linkTasks = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "WITH l AS (INSERT INTO householdhub.task_lists(id,owner_id,name,is_shared) SELECT gen_random_uuid(),id,'Calendar links '||s,s FROM householdhub.users,(VALUES(true),(false)) v(s) WHERE email_normalized='ADMIN@EXAMPLE.TEST' RETURNING id,is_shared), t AS (INSERT INTO householdhub.tasks(id,list_id,title) SELECT gen_random_uuid(),id,CASE WHEN is_shared THEN 'Shared linked task' ELSE 'Private linked task' END FROM l RETURNING id,list_id,title) SELECT id||'|'||list_id FROM t ORDER BY title DESC"
        $sharedTask, $sharedTaskList = $linkTasks[0].Trim().Split('|'); $privateTask = $linkTasks[1].Trim().Split('|')[0]
        foreach ($task in @($sharedTask, $privateTask))
        {
            if ((Invoke-HouseholdForm -Uri "$base/calendar/$sharedEvent/tasks" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; task = $task }).StatusCode -ne 302)
            {
                throw 'A task could not be linked to an event.'
            }
        }
        $memberLinkPrivate = Invoke-HouseholdForm -Uri "$base/calendar/$sharedEvent/tasks" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; task = $privateTask }
        $null = Invoke-HouseholdForm -Uri "$base/calendar/$privateEvent/tasks" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; task = $sharedTask }
        $memberEvent = Get-Page $memberHeaders "/calendar/$sharedEvent"; $adminEvent = Get-Page $adminHeaders "/calendar/$sharedEvent"
        if ($memberLinkPrivate.StatusCode -ne 404 -or $memberEvent.Content -notmatch 'Shared linked task' -or $memberEvent.Content -match 'Private linked task' -or $adminEvent.Content -notmatch 'Private linked task</a>.*Other members cannot see this link')
        {
            throw 'Event task links exposed a personal task or omitted a shared one.'
        }
        $memberTask = Get-Page $memberHeaders "/lists/$sharedTaskList/tasks/$sharedTask"
        if ($memberTask.Content -notmatch 'Dentist moved' -or $memberTask.Content -match 'Admin surprise plan')
        {
            throw 'Task details exposed a personal event or omitted a shared one.'
        }
        if ((Invoke-HouseholdForm -Uri "$base/calendar/$sharedEvent/tasks/remove" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; task = $sharedTask }).StatusCode -ne 302)
        {
            throw 'A task link could not be removed.'
        }
        $unconfirmed = Invoke-HouseholdForm -Uri "$base/calendar/$soonEvent/delete" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf }
        $confirmed = Invoke-HouseholdForm -Uri "$base/calendar/$soonEvent/delete" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; confirm = 'yes' }
        if ($unconfirmed.StatusCode -ne 400 -or $confirmed.StatusCode -ne 302 -or (Get-Page $adminHeaders "/calendar/$soonEvent").StatusCode -ne 404)
        {
            throw 'Event deletion did not require confirmation or failed.'
        }
        $memberPersonalEvent = New-TestEvent $memberHeaders $memberPageCsrf @{ title = 'Member personal event'; startDate = $todayIso; allDay = 'yes' }
        $memberSharedEvent = New-TestEvent $memberHeaders $memberPageCsrf @{ title = 'Member shared event'; startDate = $todayIso; allDay = 'yes'; shared = 'yes' }
        $noCsrf = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/lists' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = 'invalid'; name = 'Should not persist'; description = ''; shared = 'yes' }
        if ($noCsrf.StatusCode -ne 400)
        {
            throw 'List mutation accepted an invalid CSRF token.'
        }
        $standardDenied = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie = "householdhub_session=$memberToken" } -SkipHttpErrorCheck
        if ($standardDenied.StatusCode -ne 404)
        {
            throw 'Standard user could access administrator account management.'
        }
        $standardInviteDenied = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$memberToken" }) -Fields @{ csrf = $inviteCsrf.Groups[1].Value; email = 'forbidden@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        if ($standardInviteDenied.StatusCode -ne 404)
        {
            throw 'Standard user could issue an invitation.'
        }
        $authStage = 'routines'
        function Invoke-TestSql([string]$Sql)
        {
            $result = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -Atc $Sql
            if ($LASTEXITCODE -ne 0)
            {
                throw "Database check failed: $Sql"
            }
            (@($result) -join "`n").Trim()
        }
        $routineFields = @{ csrf = $memberPageCsrf; name = 'Morning <b>routine</b>'; items = "Make bed`r`n`r`nFeed cat`r`nStretch"; reset = 'daily'; time = '04:00'; dashboard = 'yes'; history = 'yes' }
        $routineCreated = Invoke-HouseholdForm -Uri "$base/routines" -Headers $memberHeaders -Fields $routineFields
        $routineMatch = [regex]::Match([string]$routineCreated.Headers['Location'], '^/routines/([0-9a-f-]{36})$')
        if ($routineCreated.StatusCode -ne 302 -or -not $routineMatch.Success)
        {
            throw "Routine creation failed (HTTP $($routineCreated.StatusCode))."
        }
        $routineId = $routineMatch.Groups[1].Value
        $routineView = Invoke-WebRequest -Uri "$base/routines/$routineId" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($routineView.Content -notmatch '0 of 3 done' -or $routineView.Content -notmatch 'Resets every day at 4:00 AM' -or $routineView.Content -match '<b>routine' -or $routineView.Content -match 'Reset checklist')
        {
            throw 'A new routine was not shown correctly.'
        }
        # Routines are never shared, so another member, even an administrator, must not reach any part of one.
        $itemIds = (Invoke-TestSql "SELECT id FROM householdhub.routine_items WHERE routine_id='$routineId' ORDER BY position") -split "`n"
        $adminRoutineReads = foreach ($path in @('', '/edit', '/history'))
        {
            (Invoke-WebRequest -Uri "$base/routines/$routineId$path" -Headers @{ Cookie = "householdhub_session=$sessionToken" } -SkipHttpErrorCheck).StatusCode
        }
        $adminRoutineWrites = @(
            (Invoke-HouseholdForm -Uri "$base/routines/$routineId/items/$($itemIds[0])" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; done = 'yes' }).StatusCode
            (Invoke-HouseholdForm -Uri "$base/routines/$routineId/items" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; title = 'Intruder' }).StatusCode
            (Invoke-HouseholdForm -Uri "$base/routines/$routineId/reset" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf }).StatusCode
            (Invoke-HouseholdForm -Uri "$base/routines/$routineId/edit" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; name = 'Taken'; items = 'Taken'; reset = 'none' }).StatusCode
            (Invoke-HouseholdForm -Uri "$base/routines/$routineId/delete" -Headers $adminHeaders -Fields @{ csrf = $adminPageCsrf; confirm = 'yes' }).StatusCode
        )
        if ((@($adminRoutineReads) + $adminRoutineWrites | Where-Object { $_ -ne 404 }).Count -gt 0)
        {
            throw "Another member could reach a routine: $adminRoutineReads $adminRoutineWrites"
        }
        $adminRoutineList = Invoke-WebRequest -Uri "$base/routines" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $adminDashboard = Invoke-WebRequest -Uri "$base/dashboard" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $anonymousRoutine = Invoke-WebRequest -Uri "$base/routines/$routineId"
        if ($adminRoutineList.Content -match $routineId -or $adminDashboard.Content -match '<h2>Routines</h2>' -or $anonymousRoutine.Content -notmatch 'Sign in')
        {
            throw 'A routine was visible to someone else, or an empty dashboard section was shown.'
        }
        $routineBad = @(
            (Invoke-HouseholdForm -Uri "$base/routines" -Headers $memberHeaders -Fields @{ csrf = 'invalid'; name = 'Forged'; items = 'One'; reset = 'none' }).StatusCode
            (Invoke-HouseholdForm -Uri "$base/routines" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; name = 'Too many'; items = ((1..101) -join "`n"); reset = 'none' }).StatusCode
            (Invoke-HouseholdForm -Uri "$base/routines" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; name = 'No interval'; items = 'One'; reset = 'custom-days'; interval = '0'; firstDate = '2026-12-24'; time = '04:00' }).StatusCode
            (Invoke-HouseholdForm -Uri "$base/routines/$routineId/items/$($itemIds[0])" -Headers $memberHeaders -Fields @{ csrf = 'invalid'; done = 'yes' }).StatusCode
            (Invoke-HouseholdForm -Uri "$base/routines/$routineId/reset" -Headers $memberHeaders -Fields @{ csrf = 'invalid' }).StatusCode
            (Invoke-HouseholdForm -Uri "$base/routines/$routineId/delete" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf }).StatusCode
        )
        if (($routineBad | Where-Object { $_ -ne 400 }).Count -gt 0)
        {
            throw "Invalid routine requests returned $routineBad."
        }
        # Repeating a check must not clear it. The last item is checked, cleared, and stays clear.
        foreach ($tap in @(@(0, 'yes'), @(0, 'yes'), @(1, 'yes'), @(2, 'yes'), @(2, 'no')))
        {
            $tapped = Invoke-HouseholdForm -Uri "$base/routines/$routineId/items/$($itemIds[$tap[0]])" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; done = $tap[1] }
            if ($tapped.StatusCode -ne 302)
            {
                throw "Checking a routine item failed (HTTP $($tapped.StatusCode))."
            }
        }
        $memberDashboard = Invoke-WebRequest -Uri "$base/dashboard" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($memberDashboard.Content -notmatch '2 of 3 done' -or $memberDashboard.Content -notmatch 'Next: Stretch')
        {
            throw 'The dashboard did not show routine progress.'
        }
        # Editing keeps the check marks of unchanged lines, including ones that move.
        $routineEdit = Invoke-HouseholdForm -Uri "$base/routines/$routineId/edit" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; name = 'Morning'; items = "Feed cat`nDrink water`nMake bed"; reset = 'daily'; time = '04:00'; dashboard = 'yes'; history = 'yes' }
        $itemState = Invoke-TestSql "SELECT string_agg(title || ':' || (checked_at IS NOT NULL)::text, ',' ORDER BY position) FROM householdhub.routine_items WHERE routine_id='$routineId'"
        if ($routineEdit.StatusCode -ne 302 -or $itemState -ne 'Feed cat:true,Drink water:false,Make bed:true')
        {
            throw "Editing a routine lost its order or check marks: $itemState"
        }
        $routineReset = Invoke-HouseholdForm -Uri "$base/routines/$routineId/reset" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf }
        $secondReset = Invoke-HouseholdForm -Uri "$base/routines/$routineId/reset" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf }
        $afterReset = Invoke-TestSql "SELECT (SELECT count(*) FROM householdhub.routine_items WHERE routine_id='$routineId' AND checked_at IS NOT NULL) || ':' || (SELECT string_agg(scheduled::text, ',') FROM householdhub.routine_runs WHERE routine_id='$routineId')"
        if ($routineReset.StatusCode -ne 302 -or $secondReset.StatusCode -ne 302 -or $afterReset -ne '0:false')
        {
            throw "Resetting a routine did not clear it and record it once: $afterReset"
        }
        # A schedule missed for several days records the checklist once, at the first missed time.
        $bedId = Invoke-TestSql "SELECT id FROM householdhub.routine_items WHERE routine_id='$routineId' AND title='Make bed'"
        [void](Invoke-HouseholdForm -Uri "$base/routines/$routineId/items/$bedId" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; done = 'yes' })
        [void](Invoke-TestSql "UPDATE householdhub.routines SET next_reset_at=next_reset_at-interval '4 days' WHERE id='$routineId'")
        $dueReads = 1..4 | ForEach-Object -Parallel { (Invoke-WebRequest -Uri "$using:base/routines/$using:routineId" -Headers @{ Cookie = "householdhub_session=$using:memberToken" }).Content }
        $scheduledRun = Invoke-TestSql "SELECT (SELECT count(*) FROM householdhub.routine_runs WHERE routine_id=r.id AND scheduled) || ':' || (r.next_reset_at>now() AND r.next_reset_at<=now()+interval '25 hours')::text || ':' || (SELECT max(reset_at)<now()-interval '2 days' FROM householdhub.routine_runs WHERE routine_id=r.id AND scheduled)::text FROM householdhub.routines r WHERE r.id='$routineId'"
        if (@($dueReads | Where-Object { $_ -notmatch '0 of 3 done' }).Count -gt 0 -or $scheduledRun -ne '1:true:true')
        {
            throw "A missed scheduled reset was not applied once: $scheduledRun"
        }
        $routineHistory = Invoke-WebRequest -Uri "$base/routines/$routineId/history" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($routineHistory.Content -notmatch '1 of 3 done' -or $routineHistory.Content -notmatch '2 of 3 done' -or $routineHistory.Content -notmatch 'Reset on schedule' -or $routineHistory.Content -notmatch 'Reset by you')
        {
            throw 'Routine history was incomplete.'
        }
        # Turning history off stops new entries and keeps the old ones. Off the dashboard, the routine is not listed there.
        [void](Invoke-HouseholdForm -Uri "$base/routines/$routineId/edit" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; name = 'Morning'; items = 'Make bed'; reset = 'none' })
        [void](Invoke-HouseholdForm -Uri "$base/routines/$routineId/items/$bedId" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; done = 'yes' })
        [void](Invoke-HouseholdForm -Uri "$base/routines/$routineId/reset" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf })
        $runsAfterOff = Invoke-TestSql "SELECT (SELECT count(*) FROM householdhub.routine_runs WHERE routine_id='$routineId') || ':' || (SELECT count(*) FROM householdhub.routine_items WHERE routine_id='$routineId' AND checked_at IS NOT NULL) || ':' || (SELECT next_reset_at IS NULL FROM householdhub.routines WHERE id='$routineId')::text"
        $quietDashboard = Invoke-WebRequest -Uri "$base/dashboard" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($runsAfterOff -ne '2:0:true' -or $quietDashboard.Content -match '<h2>Routines</h2>')
        {
            throw "Routine options were not applied: $runsAfterOff"
        }
        $historyRights = Invoke-TestSql "SELECT string_agg(has_table_privilege('householdhub_app', 'householdhub.' || t, p)::text, ',') FROM unnest(ARRAY['routine_runs','routine_run_items']) t, unnest(ARRAY['UPDATE','DELETE','TRUNCATE']) p"
        if ($historyRights -match 'true')
        {
            throw 'The app role can change or delete routine history.'
        }
        $spareRoutine = Invoke-HouseholdForm -Uri "$base/routines" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; name = 'Spare'; items = 'One'; reset = 'weekly'; day = '1'; time = '05:30'; history = 'yes' }
        $spareAdd = Invoke-HouseholdForm -Uri "$base$($spareRoutine.Headers['Location'])/items" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; title = 'Two' }
        $spareView = Invoke-WebRequest -Uri "$base$($spareRoutine.Headers['Location'])" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        # The editor must show the saved interval, or saving another change would alter the schedule.
        [void](Invoke-HouseholdForm -Uri "$base$($spareRoutine.Headers['Location'])/edit" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; name = 'Spare'; items = 'One'; reset = 'custom-months'; interval = '1'; firstDate = '2026-01-31'; time = '05:30' })
        $spareEditor = Invoke-WebRequest -Uri "$base$($spareRoutine.Headers['Location'])/edit" -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($spareEditor.Content -notmatch "name='interval'[^>]* value='1'" -or $spareEditor.Content -notmatch "value='custom-months' selected" -or $spareEditor.Content -notmatch "value='2026-01-31'")
        {
            throw 'The routine editor did not show the saved schedule.'
        }
        $spareDelete = Invoke-HouseholdForm -Uri "$base$($spareRoutine.Headers['Location'])/delete" -Headers $memberHeaders -Fields @{ csrf = $memberPageCsrf; confirm = 'yes' }
        if ($spareAdd.StatusCode -ne 302 -or $spareView.Content -notmatch 'every Monday at 5:30 AM' -or $spareView.Content -notmatch '0 of 2 done' -or $spareDelete.StatusCode -ne 302)
        {
            throw 'A weekly routine could not be created, extended, or deleted.'
        }
        $authStage = 'member removal and restore'
        $adminPage = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $adminCsrf = [regex]::Match($adminPage.Content, "action='/admin/remove'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $window = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/recovery-window' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $adminCsrf.Groups[1].Value; days = '1' }
        if ($window.StatusCode -ne 302)
        {
            throw 'Recovery window could not be configured.'
        }
        $memberId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.users WHERE email_normalized='MEMBER@EXAMPLE.TEST'"
        if (-not $adminCsrf.Success -or $LASTEXITCODE -ne 0 -or -not $memberId)
        {
            throw 'Could not prepare the member removal check.'
        }
        $adminId = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.users WHERE email_normalized='ADMIN@EXAMPLE.TEST'"
        $lastAdminRemoval = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/remove' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $adminCsrf.Groups[1].Value; id = $adminId.Trim(); password = 'a-secure-test-passphrase-with-15-chars'; confirm = 'yes' }
        if ($lastAdminRemoval.StatusCode -ne 400)
        {
            throw 'The last active administrator could be removed.'
        }
        $removed = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/remove' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $adminCsrf.Groups[1].Value; id = $memberId.Trim(); password = 'a-secure-test-passphrase-with-15-chars'; confirm = 'yes' }
        if ($removed.StatusCode -ne 302)
        {
            throw 'Administrator could not remove the invited member.'
        }
        $privateDuringRecovery = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_lists WHERE id='$($memberPrivateListId.Trim())'"
        $sharedDuringRecovery = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_lists WHERE id='$($sharedListId.Trim())'"
        $memberSharedDuringRecovery = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($sharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" } -SkipHttpErrorCheck
        $memberPrivateDuringRecovery = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($memberPrivateListId.Trim())" -Headers @{ Cookie = "householdhub_session=$memberToken" } -SkipHttpErrorCheck
        if ($privateDuringRecovery.Trim() -ne '1' -or $sharedDuringRecovery.Trim() -ne '1' -or $memberSharedDuringRecovery.Content -notmatch 'Sign in' -or $memberPrivateDuringRecovery.Content -notmatch 'Sign in' -or $memberSharedDuringRecovery.Content -match 'Take out bins' -or $memberPrivateDuringRecovery.Content -match 'Member private list')
        {
            throw 'Account recovery did not hide personal content or preserve shared content.'
        }
        $personalPageDuringRecovery = Invoke-WebRequest -Uri "$base/pages/$memberPersonalPage" -Headers @{ Cookie = "householdhub_session=$sessionToken" } -SkipHttpErrorCheck
        $sharedPageDuringRecovery = Invoke-WebRequest -Uri "$base/pages/$memberSharedPageId" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($personalPageDuringRecovery.StatusCode -ne 404 -or $sharedPageDuringRecovery.Content -notmatch 'Kept after removal')
        {
            throw 'Account recovery did not hide a personal page or keep a shared page.'
        }
        if ((Get-Page $adminHeaders "/calendar/$memberPersonalEvent").StatusCode -ne 404 -or (Get-Page $adminHeaders "/calendar/$memberSharedEvent").Content -notmatch 'Member shared event')
        {
            throw 'Account recovery did not hide a personal event or keep a shared event.'
        }
        $retainedSharedPage = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($memberSharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $retainedEditCsrf = [regex]::Match($retainedSharedPage.Content, "action='/lists/$($memberSharedListId.Trim())/edit'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $retainedEdit = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($memberSharedListId.Trim())/edit" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $retainedEditCsrf.Groups[1].Value; name = 'Member shared list renamed'; description = '' }
        if (-not $retainedEditCsrf.Success -or $retainedEdit.StatusCode -ne 302)
        {
            throw 'An active member could not edit a shared list after its owner was removed.'
        }
        $duplicateRecoverable = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $inviteCsrf.Groups[1].Value; email = 'member@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        if ($duplicateRecoverable.StatusCode -ne 409)
        {
            throw 'Recoverable account received another invitation.'
        }
        $removedLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; email = 'member@example.test'; password = 'a-member-secure-passphrase-with-15-chars' }
        if ($removedLogin.StatusCode -ne 401)
        {
            throw 'Removed member could still log in.'
        }
        $retentionDays = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT (purge_after::date-removed_at::date) FROM householdhub.users WHERE id='$($memberId.Trim())'"
        if ($LASTEXITCODE -ne 0 -or $retentionDays.Trim() -ne '1')
        {
            throw 'Configured recovery window was not applied to removal.'
        }
        $revokedMember = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($revokedMember.Content -notmatch 'Sign in')
        {
            throw 'Removed member session remained active.'
        }
        $adminPage = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($adminPage.Content -notmatch 'removed [0-9]{4}-[0-9]{2}-[0-9]{2} [0-9:]{8}Z; recovery until [0-9]{4}-')
        {
            throw 'Administrator view omitted removal or recovery dates.'
        }
        $restoreCsrf = [regex]::Match($adminPage.Content, "action='/admin/restore'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        $restored = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/restore' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $restoreCsrf.Groups[1].Value; id = $memberId.Trim(); password = 'a-secure-test-passphrase-with-15-chars' }
        if (-not $restoreCsrf.Success -or $restored.StatusCode -ne 302)
        {
            throw 'Member could not be restored during the recovery window.'
        }
        $restoredLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; email = 'member@example.test'; password = 'a-member-secure-passphrase-with-15-chars' }
        $restoredCookie = [regex]::Match([string]$restoredLogin.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if ($restoredLogin.StatusCode -ne 302 -or -not $restoredCookie.Success)
        {
            throw 'Restored member could not establish a new session.'
        }
        $restoredPrivate = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($memberPrivateListId.Trim())" -Headers @{ Cookie = "householdhub_session=$($restoredCookie.Groups[1].Value)" }
        if ($restoredPrivate.Content -notmatch 'Member private list')
        {
            throw 'Restoring the account did not restore access to personal content.'
        }
        $restoredRoutine = Invoke-WebRequest -Uri "$base/routines/$routineId/history" -Headers @{ Cookie = "householdhub_session=$($restoredCookie.Groups[1].Value)" }
        if ($restoredRoutine.Content -notmatch '1 of 3 done')
        {
            throw 'Restoring the account did not restore its routine history.'
        }
        $restoredPage = Invoke-WebRequest -Uri "$base/pages/$memberPersonalPage" -Headers @{ Cookie = "householdhub_session=$($restoredCookie.Groups[1].Value)" }
        if ($restoredPage.Content -notmatch 'Recovery test')
        {
            throw 'Restoring the account did not restore its personal page.'
        }
        $memberRelogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; email = 'member@example.test'; password = 'a-member-secure-passphrase-with-15-chars' }
        if ($memberRelogin.StatusCode -ne 302)
        {
            throw 'Restored member could not authenticate with a new session.'
        }
        $previousSession = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$memberToken" }
        if ($previousSession.Content -notmatch 'Sign in')
        {
            throw 'Restore revived a removed member session.'
        }
        $authStage = 'expired account purge'
        $removedAgain = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/remove' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $adminCsrf.Groups[1].Value; id = $memberId.Trim(); password = 'a-secure-test-passphrase-with-15-chars'; confirm = 'yes' }
        if ($removedAgain.StatusCode -ne 302)
        {
            throw 'Could not prepare expired account purge.'
        }
        $expireAccount = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -c "UPDATE householdhub.users SET purge_after=now()-interval '1 second' WHERE id='$($memberId.Trim())'"
        if ($LASTEXITCODE -ne 0 -or $expireAccount -notmatch 'UPDATE 1')
        {
            throw 'Could not expire removed test account.'
        }
        $adminPageAfterPurge = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/accounts' -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        $remaining = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.users WHERE id='$($memberId.Trim())'"
        $sharedSurvivedPurge = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_lists WHERE id='$($sharedListId.Trim())'"
        $privatePurged = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_lists WHERE id='$($memberPrivateListId.Trim())'"
        $orphanedShared = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.task_lists WHERE id='$($memberSharedListId.Trim())' AND owner_id IS NULL"
        if ($adminPageAfterPurge.StatusCode -ne 200 -or $LASTEXITCODE -ne 0 -or $remaining.Trim() -ne '0' -or $sharedSurvivedPurge.Trim() -ne '1' -or $privatePurged.Trim() -ne '0' -or $orphanedShared.Trim() -ne '1')
        {
            throw 'Expired account purge did not remove personal data and preserve shared data.'
        }
        $pagesAfterPurge = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT (SELECT count(*) FROM householdhub.knowledge_pages WHERE id='$memberPersonalPage') || ':' || (SELECT count(*) FROM householdhub.knowledge_pages WHERE id='$memberSharedPageId' AND owner_id IS NULL)"
        if ($pagesAfterPurge.Trim() -ne '0:1')
        {
            throw "Expired account purge did not remove the personal page and keep the shared page: $pagesAfterPurge"
        }
        $eventsAfterPurge = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT (SELECT count(*) FROM householdhub.calendar_events WHERE id='$memberPersonalEvent') || ':' || (SELECT count(*) FROM householdhub.calendar_events WHERE id='$memberSharedEvent' AND owner_id IS NULL)"
        if ($eventsAfterPurge.Trim() -ne '0:1')
        {
            throw "Expired account purge did not remove the personal event and keep the shared event: $eventsAfterPurge"
        }
        if ((Invoke-TestSql "SELECT (SELECT count(*) FROM householdhub.routines WHERE id='$routineId') + (SELECT count(*) FROM householdhub.routine_runs WHERE routine_id='$routineId')") -ne '0')
        {
            throw 'Expired account purge kept a routine or its history.'
        }
        # The contents are deleted by the next cleanup run, so until then the file must be queued.
        $fileAfterPurge = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT (SELECT count(*) FROM householdhub.page_files WHERE id='$memberFileId') || ':' || (SELECT count(*) FROM householdhub.page_file_deletions WHERE id='$memberFileId')"
        if ($fileAfterPurge.Trim() -ne '0:1' -and ($fileAfterPurge.Trim() -ne '0:0' -or (Test-StoredFile $memberFileId)))
        {
            throw "Expired account purge did not delete its personal page files: $fileAfterPurge"
        }
        $orphanedPage = Invoke-WebRequest -Uri "http://127.0.0.1:8081/lists/$($memberSharedListId.Trim())" -Headers @{ Cookie = "householdhub_session=$sessionToken" }
        if ($orphanedPage.Content -notmatch 'Member shared list renamed' -or $orphanedPage.Content -notmatch 'Blank description task')
        {
            throw 'Shared content became inaccessible after its creator was purged.'
        }
        $orphanedDeleteCsrf = [regex]::Match($orphanedPage.Content, "action='/lists/$($memberSharedListId.Trim())/delete'.*?name='csrf' value='([0-9a-f]{64})'")
        $unconfirmedListDelete = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($memberSharedListId.Trim())/delete" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $orphanedDeleteCsrf.Groups[1].Value }
        if ($unconfirmedListDelete.StatusCode -ne 400 -or $orphanedPage.Content -match 'onsubmit=' -or $orphanedPage.Content -notmatch "name='confirm' value='yes' required><span>Yes, delete this list")
        {
            throw 'List deletion did not require confirmation.'
        }
        $orphanedDelete = Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/lists/$($memberSharedListId.Trim())/delete" -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $orphanedDeleteCsrf.Groups[1].Value; confirm = 'yes' }
        if (-not $orphanedDeleteCsrf.Success -or $orphanedDelete.StatusCode -ne 302)
        {
            throw 'An active member could not delete an orphaned shared list.'
        }
        # Inviting an expired account's address again cleans up its personal pages without waiting for the purge.
        $expireWithPage = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -Atc "WITH expired AS (UPDATE householdhub.users SET removed_at=now()-interval '2 days',purge_after=now()-interval '1 day' WHERE email_normalized='CONCURRENT@EXAMPLE.TEST' RETURNING id) INSERT INTO householdhub.knowledge_pages(id,owner_id,title) SELECT gen_random_uuid(),id,'Expired personal page' FROM expired"
        if ($LASTEXITCODE -ne 0 -or $expireWithPage -notmatch 'INSERT 0 1')
        {
            throw 'Could not prepare the expired account invitation check.'
        }
        $reinvite = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/invite' -Headers $adminHeaders -Fields @{ csrf = $inviteCsrf.Groups[1].Value; email = 'concurrent@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        $expiredPages = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT count(*) FROM householdhub.knowledge_pages WHERE title='Expired personal page'"
        if ($reinvite.StatusCode -ne 200 -or $expiredPages.Trim() -ne '0')
        {
            throw "Inviting an expired account again failed (HTTP $($reinvite.StatusCode)) or kept its personal pages."
        }
        $lateRestore = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/restore' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $restoreCsrf.Groups[1].Value; id = $memberId.Trim(); password = 'a-secure-test-passphrase-with-15-chars' }
        if ($lateRestore.StatusCode -ne 400)
        {
            throw 'Expired account could still be restored.'
        }
        $csrfMatch = [regex]::Match($account.Content, "action='/logout'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $csrfMatch.Success)
        {
            throw 'Account page did not include a session-bound CSRF token.'
        }
        $authStage = 'logout'
        $logout = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/logout' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$sessionToken" }) -Fields @{ csrf = $csrfMatch.Groups[1].Value }
        if ($logout.StatusCode -ne 302)
        {
            throw "Logout failed (HTTP $($logout.StatusCode))."
        }
        if ("$($logout.Headers['Clear-Site-Data'])" -ne '"cache"')
        {
            throw 'Sign-out did not ask the browser to drop what it kept.'
        }
        $authStage = 'successful login'
        $authStage = 'stay signed in'
        $signIn = @{ csrf = 'first-run-form-token-v1'; email = 'admin@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        $remembered = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields ($signIn + @{ remember = 'yes' })
        $rememberedCookie = [string]$remembered.Headers['Set-Cookie']
        $rememberedToken = [regex]::Match($rememberedCookie, 'householdhub_session=([0-9a-f]{64})').Groups[1].Value
        if ($rememberedCookie -notmatch 'max-age=31536000' -or -not $rememberedToken)
        {
            throw 'A remembered sign-in did not get a lasting cookie.'
        }
        $unused = @(
            @{ Token = $rememberedToken; Age = '89 days'; SignedIn = $true }
            @{ Token = $rememberedToken; Age = '91 days'; SignedIn = $false }
        )
        $forgotten = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields $signIn
        $forgottenCookie = [string]$forgotten.Headers['Set-Cookie']
        if ($forgottenCookie -notmatch 'max-age=43200')
        {
            throw 'A sign-in without the box ticked outlasted 12 hours.'
        }
        $forgottenToken = [regex]::Match($forgottenCookie, 'householdhub_session=([0-9a-f]{64})').Groups[1].Value
        $unused += @(
            @{ Token = $forgottenToken; Age = '29 minutes'; SignedIn = $true }
            @{ Token = $forgottenToken; Age = '31 minutes'; SignedIn = $false }
        )
        foreach ($case in $unused)
        {
            $hash = [System.Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes($case.Token))).ToLowerInvariant()
            docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -qc "UPDATE householdhub.sessions SET last_seen_at=now()-interval '$($case.Age)' WHERE token_hash='$hash'"
            $answer = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$($case.Token)" }
            if (($answer.Content -match 'Signed in as') -ne $case.SignedIn)
            {
                throw "A session unused for $($case.Age) was treated wrongly."
            }
        }
        # An app update must not sign anyone out.
        $lasting = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields ($signIn + @{ remember = 'yes' })
        $lastingToken = [regex]::Match([string]$lasting.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})').Groups[1].Value
        docker compose @composeArgs restart app
        # "compose up" would replace the container, and later checks read this one's log.
        foreach ($attempt in 1..60)
        {
            $health = docker inspect --format '{{.State.Health.Status}}' $appId; if ($health -eq 'healthy')
            {
                break
            }
            Start-Sleep -Seconds 1
        }
        $afterRestart = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$lastingToken" }
        if ($LASTEXITCODE -ne 0 -or $afterRestart.Content -notmatch 'Signed in as')
        {
            throw 'A restart of the app signed a member out.'
        }
        $login = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; email = 'admin@example.test'; password = 'a-secure-test-passphrase-with-15-chars' }
        $loginCookieMatch = [regex]::Match([string]$login.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if ($login.StatusCode -ne 302 -or -not $loginCookieMatch.Success)
        {
            throw 'Valid login failed to issue a fresh session.'
        }
        $loginToken = $loginCookieMatch.Groups[1].Value
        if ($loginToken -eq $sessionToken)
        {
            throw 'Session identifier was not rotated on login.'
        }
        $authStage = 'generic failed login'
        $badLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; email = 'missing@example.test'; password = 'bad-password' }
        if ($badLogin.StatusCode -ne 401 -or $badLogin.Content -notmatch 'Sign in failed' -or $badLogin.Content -match 'missing@example')
        {
            throw 'Login failure was not generic.'
        }
        $authStage = 'password change and session revocation'
        $accountAfterLogin = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$loginToken" }
        $passwordCsrf = [regex]::Match($accountAfterLogin.Content, "action='/account/password'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $passwordCsrf.Success)
        {
            throw 'Password-change form did not include a session-bound CSRF token.'
        }
        $commonPassword = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/account/password' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$loginToken" }) -Fields @{ csrf = $passwordCsrf.Groups[1].Value; currentPassword = 'a-secure-test-passphrase-with-15-chars'; newPassword = '123456789012' }
        if ($commonPassword.StatusCode -ne 400 -or $commonPassword.Content -notmatch 'too common')
        {
            throw 'A common password was not refused.'
        }
        $changePassword = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/account/password' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$loginToken" }) -Fields @{ csrf = $passwordCsrf.Groups[1].Value; currentPassword = 'a-secure-test-passphrase-with-15-chars'; newPassword = 'a-different-secure-passphrase-for-this-test' }
        $rotatedCookieMatch = [regex]::Match([string]$changePassword.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if ($changePassword.StatusCode -ne 302 -or -not $rotatedCookieMatch.Success)
        {
            throw 'Password change failed to rotate the current session.'
        }
        $rotatedToken = $rotatedCookieMatch.Groups[1].Value
        if ($rotatedToken -eq $loginToken)
        {
            throw 'Password change did not rotate the current session.'
        }
        $authStage = 'old session revocation'
        $oldSession = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$loginToken" }
        if ($oldSession.Content -notmatch 'Sign in')
        {
            throw 'Password change did not revoke the prior session.'
        }
        $newLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; email = 'admin@example.test'; password = 'a-different-secure-passphrase-for-this-test' }
        if ($newLogin.StatusCode -ne 302)
        {
            throw 'Changed password cannot be used to authenticate.'
        }
        foreach ($expiry in @('absolute', 'idle'))
        {
            $authStage = "$expiry session expiry"
            $expiryLogin = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; email = 'admin@example.test'; password = 'a-different-secure-passphrase-for-this-test' }
            $expiryCookieMatch = [regex]::Match([string]$expiryLogin.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
            if ($expiryLogin.StatusCode -ne 302 -or -not $expiryCookieMatch.Success)
            {
                throw "Could not create a session for $expiry expiry test."
            }
            $expiryHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($expiryCookieMatch.Groups[1].Value))).ToLowerInvariant()
            if ($expiry -eq 'absolute')
            {
                $expirySql = "UPDATE householdhub.sessions SET expires_at=now()-interval '1 second' WHERE token_hash='$expiryHash'"
            }
            else
            {
                $expirySql = "UPDATE householdhub.sessions SET last_seen_at=now()-interval '31 minutes' WHERE token_hash='$expiryHash'"
            }
            $expiryUpdate = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -c $expirySql
            if ($LASTEXITCODE -ne 0 -or $expiryUpdate -notmatch 'UPDATE 1')
            {
                throw "Could not prepare the $expiry expiry test."
            }
            $expiredAccount = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$($expiryCookieMatch.Groups[1].Value)" }
            if ($expiredAccount.Content -notmatch 'Sign in')
            {
                throw "Session was not rejected after $expiry expiry."
            }
        }
        $again = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/setup' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; code = $setupCode; email = 'second@example.test'; password = 'another-secure-test-passphrase' }
        if ($again.StatusCode -ne 404)
        {
            throw 'First-run setup remained available after administrator creation.'
        }
        $authStage = 'safe error pages'
        $guardToken = [regex]::Match([string]$newLogin.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})').Groups[1].Value
        $guardHeaders = $formHeaders + @{ Cookie = "householdhub_session=$guardToken" }
        $guardForm = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/lists/new' -Headers @{ Cookie = "householdhub_session=$guardToken" }
        $guardCsrf = [regex]::Match($guardForm.Content, "action='/lists'><input type='hidden' name='csrf' value='([0-9a-f]{64})'").Groups[1].Value
        if ($guardForm.Headers['Permissions-Policy'] -notmatch 'camera=\(\)' -or $guardForm.Headers['Cache-Control'] -notmatch 'no-store')
        {
            throw 'Pages omitted a security or caching header.'
        }
        $missing = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/no-such-page' -SkipHttpErrorCheck
        if ($missing.StatusCode -ne 404 -or $missing.Content -notmatch '<h1>Page not found</h1>' -or -not $missing.Headers['Content-Security-Policy'])
        {
            throw 'A missing page did not show the error page.'
        }
        $badList = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/lists' -Headers $guardHeaders -Fields @{ csrf = $guardCsrf; name = '' }
        if ($badList.StatusCode -ne 400 -or $badList.Content -notmatch '<p>Invalid list details\.</p>')
        {
            throw 'A rejected form did not show its reason on the error page.'
        }
        foreach ($name in @("nul$([char]0)name", "line`nname"))
        {
            $badName = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/lists' -Headers $guardHeaders -Fields @{ csrf = $guardCsrf; name = $name }
            if ($badName.StatusCode -ne 400)
            {
                throw "A list name with control characters returned HTTP $($badName.StatusCode)."
            }
        }
        $badQuery = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/pages?q=a%00b' -Headers @{ Cookie = "householdhub_session=$guardToken" } -SkipHttpErrorCheck
        if ($badQuery.StatusCode -ne 400)
        {
            throw 'A search with a NUL character was not rejected.'
        }
        $jsonPost = Invoke-WebRequest -Method Post -Uri 'http://127.0.0.1:8081/lists' -Headers $guardHeaders -ContentType 'application/json' -Body '{}' -SkipHttpErrorCheck
        if ($jsonPost.StatusCode -ne 415)
        {
            throw 'A JSON body was accepted by a form route.'
        }
        $largePost = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/lists' -Headers $guardHeaders -Fields @{ csrf = $guardCsrf; name = 'Large'; description = ('x' * 20000) }
        if ($largePost.StatusCode -ne 413 -or $largePost.Content -notmatch 'larger than Household Hub accepts')
        {
            throw 'An oversized form did not show the size error.'
        }
        docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -c 'ALTER TABLE householdhub.task_lists RENAME TO task_lists_hidden' | Out-Null
        try
        {
            $broken = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/lists' -Headers @{ Cookie = "householdhub_session=$guardToken" } -SkipHttpErrorCheck
        }
        finally
        {
            docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -c 'ALTER TABLE householdhub.task_lists_hidden RENAME TO task_lists' | Out-Null
        }
        $brokenReference = [regex]::Match($broken.Content, 'server log: <code>([^<]+)</code>').Groups[1].Value
        if ($broken.StatusCode -ne 500 -or -not $brokenReference -or $broken.Content -match 'task_lists|Npgsql|42P01| at ' -or -not $broken.Headers['Content-Security-Policy'])
        {
            throw 'An unexpected error exposed details or omitted its reference.'
        }
        if ((docker logs $appId 2>&1 | Out-String) -notmatch [regex]::Escape($brokenReference))
        {
            throw 'The error reference was missing from the server log.'
        }

        $authStage = 'activity log'
        $auditEvents = @(docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc 'SELECT DISTINCT event FROM householdhub.audit_events')
        foreach ($expected in @('setup.completed', 'login.succeeded', 'login.failed', 'logout', 'password.changed', 'invite.created', 'invite.revoked', 'invite.claimed', 'invite.claim_failed', 'account.removed', 'account.restored', 'account.purged'))
        {
            if ($auditEvents -notcontains $expected)
            {
                throw "The activity log omitted $expected."
            }
        }
        $activity = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/activity' -Headers @{ Cookie = "householdhub_session=$guardToken" }
        if ($activity.StatusCode -ne 200 -or $activity.Content -notmatch 'Signed in' -or $activity.Content -notmatch 'Older activity|audit-log')
        {
            throw 'The administrator activity page failed.'
        }
        $anonymousActivity = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/admin/activity' -SkipHttpErrorCheck
        if ($anonymousActivity.StatusCode -ne 404)
        {
            throw 'The activity page was visible without signing in.'
        }
        $retentionCsrf = [regex]::Match($activity.Content, "action='/admin/activity/retention'><input type='hidden' name='csrf' value='([0-9a-f]{64})'").Groups[1].Value
        $shortRetention = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/activity/retention' -Headers $guardHeaders -Fields @{ csrf = $retentionCsrf; days = '1' }
        $newRetention = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/admin/activity/retention' -Headers $guardHeaders -Fields @{ csrf = $retentionCsrf; days = '60' }
        if ($shortRetention.StatusCode -ne 400 -or $newRetention.StatusCode -ne 302)
        {
            throw 'Activity retention limits were not enforced.'
        }
        $auditGrants = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT has_table_privilege('householdhub_app','householdhub.audit_events','UPDATE') OR has_table_privilege('householdhub_app','householdhub.audit_events','DELETE') OR has_table_privilege('householdhub_app','householdhub.audit_events','TRUNCATE') OR has_column_privilege('householdhub_app','householdhub.audit_events','occurred_at','INSERT')"
        if ($auditGrants.Trim() -ne 'f')
        {
            throw 'The app database role can alter activity history.'
        }
        $auditPurge = docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -v ON_ERROR_STOP=1 -qAtc "INSERT INTO householdhub.audit_events(event,occurred_at) VALUES('test.old',now()-interval '61 days'),('test.kept',now()-interval '59 days'); SET ROLE householdhub_app; SELECT householdhub.purge_audit_events(); RESET ROLE; SELECT string_agg(event,',') FROM householdhub.audit_events WHERE event LIKE 'test.%'"
        if ($LASTEXITCODE -ne 0 -or ($auditPurge | Out-String).Trim() -ne 'test.kept')
        {
            throw "Activity cleanup did not follow the retention setting: $auditPurge"
        }

        $authStage = 'reminders and notifications'
        $guardGet = {
            param([string]$Path, [bool]$SignedIn = $true)
            $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, "http://127.0.0.1:8081$Path")
            if ($SignedIn)
            {
                [void]$request.Headers.TryAddWithoutValidation('Cookie', "householdhub_session=$guardToken")
            }
            $response = $script:AuthHttpClient.SendAsync($request).GetAwaiter().GetResult()
            [pscustomobject]@{ StatusCode = [int]$response.StatusCode; Location = [string]$response.Headers.Location; Content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() }
        }
        $guardPost = { param([string]$Path, [hashtable]$Fields) Invoke-HouseholdForm -Uri "http://127.0.0.1:8081$Path" -Headers $guardHeaders -Fields (@{ csrf = $guardCsrf } + $Fields) }
        $worker = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/sw.js'
        if ($worker.Headers['Content-Type'] -notmatch 'text/javascript' -or $worker.Headers['Cache-Control'] -notmatch 'no-cache' -or $worker.Content -notmatch '^// Build [0-9a-f]{16}' -or $worker.Content -notmatch 'SIGNED_OUT_PATH' -or $worker.Content -notmatch 'caches\.delete')
        {
            throw 'The service worker was missing its build, could be cached, or never erases its saved copy.'
        }
        if ($guardForm.Headers['Content-Security-Policy'] -notmatch "worker-src 'self'; connect-src 'self'")
        {
            throw 'The content security policy blocks the service worker.'
        }
        if ((& $guardGet '/notifications' $false).Location -ne '/login')
        {
            throw 'The notifications page was open without signing in.'
        }
        $null = & $guardPost '/lists' @{ name = 'Reminder checks' }
        $reminderListId = (docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT id FROM householdhub.task_lists WHERE name='Reminder checks'" | Out-String).Trim()
        $localNow = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTimeOffset]::UtcNow, 'America/Indiana/Indianapolis')
        $dueTask = @{ title = 'Water <the> plants'; priority = '2'; notifications = 'yes'; dueDate = $localNow.ToString('yyyy-MM-dd'); dueTime = $localNow.ToString('HH:mm'); reminderOffset = '0'; reminderTime = '09:00' }
        if ((& $guardPost "/lists/$reminderListId/tasks" ($dueTask + @{ interval = '1' })).StatusCode -ne 302)
        {
            throw 'A task with a reminder could not be added.'
        }
        if ((& $guardPost "/lists/$reminderListId/tasks" (@{ title = 'Bad'; priority = '2'; reminderOffset = '7' })).StatusCode -ne 400)
        {
            throw 'An unsupported reminder time was accepted.'
        }
        $eventFields = @{ title = 'Reminder event'; startDate = $localNow.AddDays(3).ToString('yyyy-MM-dd'); startTime = '15:00'; recurrence = 'none'; reminderTime = '09:00' }
        $reminderEvent = & $guardPost '/calendar' ($eventFields + @{ reminderOffset = '60' })
        if ($reminderEvent.StatusCode -ne 302 -or (& $guardGet $reminderEvent.Headers['Location']).Content -notmatch 'Reminder: 1 hour before')
        {
            throw 'An event reminder was not saved.'
        }
        if ((& $guardGet "$($reminderEvent.Headers['Location'])/edit").Content -notmatch "<option value='60' selected>")
        {
            throw 'The event form lost its reminder.'
        }
        if ((& $guardPost '/calendar' ($eventFields + @{ reminderOffset = '7' })).StatusCode -ne 400)
        {
            throw 'An unsupported event reminder was accepted.'
        }
        $routineFields = @{ name = 'Reminder routine'; items = 'One'; reset = 'none'; notifications = 'yes'; reminderTime = '20:00' }
        $reminderRoutine = & $guardPost '/routines' ($routineFields + @{ remind1 = 'yes'; remind3 = 'yes' })
        if ($reminderRoutine.StatusCode -ne 302 -or (& $guardGet $reminderRoutine.Headers['Location']).Content -notmatch 'Reminds you on Mon, Wed at 8:00 PM')
        {
            throw 'A routine reminder was not saved.'
        }
        if ((& $guardPost '/routines' $routineFields).StatusCode -ne 400)
        {
            throw 'A routine reminder without any days was accepted.'
        }
        foreach ($quiet in @(@{ quietStart = '22:00'; quietEnd = '' }, @{ quietStart = '22:00'; quietEnd = '22:00' }, @{ quietStart = 'late'; quietEnd = '07:00' }))
        {
            if ((& $guardPost '/notifications/settings' $quiet).StatusCode -ne 400)
            {
                throw 'Invalid quiet hours were accepted.'
            }
        }
        if ((& $guardPost '/notifications/settings' @{ tasks = 'yes'; calendar = 'yes'; quietStart = '22:00'; quietEnd = '07:00' }).StatusCode -ne 302)
        {
            throw 'Notification settings could not be saved.'
        }
        # Saving leads back to a page that confirms it, and only then.
        $savedSettings = & $guardPost '/notifications/settings' @{ tasks = 'yes'; calendar = 'yes'; quietStart = '22:00'; quietEnd = '07:00' }
        $confirmation = (& $guardGet ([string]$savedSettings.Headers['Location'] -replace '#.*')).Content
        $notifications = & $guardGet '/notifications'
        if ($confirmation -notmatch "Save settings</button><span role='status'>Saved<" -or $notifications.Content -notmatch "Save settings</button><span role='status'><")
        {
            throw 'Saving the notification settings was not confirmed.'
        }
        if ($notifications.Content -notmatch "name='tasks' value='yes' checked" -or $notifications.Content -match "name='routines' value='yes' checked" -or $notifications.Content -notmatch "name='quietStart' value='22:00'")
        {
            throw 'Notification settings were not kept.'
        }
        # The background pass runs every 30 seconds.
        $reminderId = ''
        for ($wait = 0; $wait -lt 45 -and -not $reminderId; $wait++)
        {
            Start-Sleep -Seconds 1
            $reminderId = (docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT r.id FROM householdhub.reminders r JOIN householdhub.tasks t ON t.id=r.task_id WHERE t.title LIKE 'Water%'" | Out-String).Trim()
        }
        if (-not $reminderId)
        {
            throw 'The background pass did not record a due reminder.'
        }
        $reminderDashboard = & $guardGet '/dashboard'
        if ($reminderDashboard.Content -notmatch "/notifications/$reminderId/open'>Water &lt;the&gt; plants</a>")
        {
            throw 'The dashboard omitted a due reminder.'
        }
        $tapped = & $guardGet "/notifications/$reminderId/open" $false
        if ($tapped.Location -ne "/login?reminder=$reminderId" -or (& $guardGet $tapped.Location $false).Content -notmatch "name='reminder' value='$reminderId'")
        {
            throw 'A tapped notification was lost at the sign-in page.'
        }
        if ((& $guardGet '/login?reminder=//evil.example' $false).Content -match 'evil')
        {
            throw 'The sign-in page repeated an invalid reminder.'
        }
        $resumed = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/login' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; email = 'admin@example.test'; password = 'a-different-secure-passphrase-for-this-test'; reminder = $reminderId }
        if ($resumed.StatusCode -ne 302 -or $resumed.Headers['Location'] -ne "/notifications/$reminderId/open")
        {
            throw 'Signing in did not continue to the reminder.'
        }
        if ((& $guardGet "/notifications/$reminderId/open").Location -notmatch "^/lists/$reminderListId/tasks/")
        {
            throw 'A reminder did not open its task.'
        }
        if ((& $guardGet '/dashboard').Content -match "/notifications/$reminderId/open")
        {
            throw 'An opened reminder stayed on the dashboard.'
        }
        if ((Invoke-HouseholdForm -Uri "http://127.0.0.1:8081/notifications/$reminderId/dismiss" -Headers $guardHeaders -Fields @{ csrf = 'invalid' }).StatusCode -ne 400)
        {
            throw 'A reminder change without a valid token was accepted.'
        }
        if ((& $guardPost "/notifications/$([guid]::NewGuid())/dismiss" @{}).StatusCode -ne 404)
        {
            throw 'A missing reminder was dismissed.'
        }
        $deviceFields = @{ p256dh = 'BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4'; auth = 'BTBZMqHH6r4Tts7J_aSIgg' }
        $device = & $guardPost '/notifications/devices' ($deviceFields + @{ endpoint = 'https://web.push.apple.com/integration-check' })
        if (docker exec $appId printenv PushKeyFile)
        {
            if ($device.StatusCode -ne 302)
            {
                throw "A device could not be turned on: $($device.Content)"
            }
            foreach ($address in @('http://web.push.apple.com/a', 'https://localhost/a', 'https://192.168.1.10/a', 'https://db:5432/', 'https://web.push.apple.com.example.test/a'))
            {
                if ((& $guardPost '/notifications/devices' ($deviceFields + @{ endpoint = $address })).StatusCode -ne 400)
                {
                    throw "The push address $address was accepted."
                }
            }
            $devicePage = & $guardGet '/notifications'
            $deviceId = [regex]::Match($devicePage.Content, '/notifications/devices/([0-9a-f-]{36})/remove').Groups[1].Value
            if (-not $deviceId -or $devicePage.Content -match 'integration-check')
            {
                throw 'The device list was missing the device or showed its push address.'
            }
            if ((& $guardPost "/notifications/devices/$deviceId/remove" @{}).StatusCode -ne 302 -or (& $guardPost "/notifications/devices/$deviceId/remove" @{}).StatusCode -ne 404)
            {
                throw 'A device could not be removed.'
            }
        }
        elseif ($device.StatusCode -ne 400 -or $device.Content -notmatch 'not set up' -or $notifications.Content -notmatch 'not set up')
        {
            throw 'Push did not report that it is not set up.'
        }

        $authStage = 'ntfy'
        if ((& $guardPost '/notifications/ntfy' @{ topic = 'early' }).StatusCode -ne 400)
        {
            throw 'A topic was accepted before the household had an ntfy server.'
        }
        foreach ($address in @('ntfy.example.test', 'file:///etc/passwd', 'https://user:password@ntfy.example.test', 'https://ntfy.example.test/topic'))
        {
            if ((& $guardPost '/admin/ntfy' @{ address = $address }).StatusCode -ne 400)
            {
                throw "The ntfy server address $address was accepted."
            }
        }
        $ntfySaved = & $guardPost '/admin/ntfy' @{ address = 'http://127.0.0.1:9/'; token = 'tk_integration' }
        $ntfyAdmin = (& $guardGet '/admin/ntfy').Content
        if ($ntfySaved.StatusCode -ne 302 -or $ntfyAdmin -notmatch "value='http://127.0.0.1:9'" -or $ntfyAdmin -notmatch "name='opens' type='url' value='http://127.0.0.1:8081'" -or $ntfyAdmin -notmatch 'A token is saved' -or $ntfyAdmin -match 'tk_integration')
        {
            throw 'The ntfy server was not saved, or its token was shown again.'
        }
        $ntfyStored = { (docker compose @composeArgs exec -T db psql -U householdhub -d householdhub -Atc "SELECT string_agg(value,',' ORDER BY key) FROM householdhub.settings WHERE key LIKE 'ntfy%'" | Out-String).Trim() }
        $null = & $guardPost '/admin/ntfy' @{ address = 'http://127.0.0.1:9'; opens = 'https://hub.example.test' }
        $sameServer = & $ntfyStored
        $null = & $guardPost '/admin/ntfy' @{ address = 'http://127.0.0.1:10' }
        $otherServer = & $ntfyStored
        if ($sameServer -ne 'http://127.0.0.1:9,https://hub.example.test,tk_integration' -or $otherServer -ne 'http://127.0.0.1:10,http://127.0.0.1:8081')
        {
            throw "The ntfy token was lost, or kept for another server: $sameServer then $otherServer"
        }
        if ((& $guardPost '/notifications/ntfy' @{ topic = '../v1/account' }).StatusCode -ne 400 -or (& $guardPost '/notifications/ntfy' @{ topic = 'my-topic' }).StatusCode -ne 302)
        {
            throw 'ntfy topics were not checked or saved.'
        }
        $ntfyPage = (& $guardGet '/notifications').Content
        $topicId = [regex]::Match($ntfyPage, "<strong>my-topic</strong>.*?/notifications/devices/([0-9a-f-]{36})/test").Groups[1].Value
        if (-not $topicId -or (& $guardPost "/notifications/devices/$topicId/test" @{}).Headers['Location'] -ne '/notifications?test=failed' -or (& $guardGet '/notifications').Content -notmatch 'The ntfy server could not be reached')
        {
            throw 'A failed ntfy test did not say why.'
        }
        if ((& $guardPost "/notifications/devices/$topicId/remove" @{}).StatusCode -ne 302 -or (& $guardPost '/admin/ntfy' @{ address = '' }).StatusCode -ne 302 -or (& $ntfyStored) -ne '')
        {
            throw 'ntfy could not be turned off.'
        }

        $authStage = 'sign-in rate limit'
        $limited = $null
        for ($attempt = 0; $attempt -lt 21; $attempt++)
        {
            $limited = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/invite/claim' -Headers $formHeaders -Fields @{ csrf = 'first-run-form-token-v1'; code = 'none'; password = 'a-member-secure-passphrase-with-15-chars' }
            if ($limited.StatusCode -eq 429)
            {
                break
            }
        }
        if ($limited.StatusCode -ne 429 -or $limited.Headers['Retry-After'] -ne '60' -or $limited.Content -notmatch 'Too many requests')
        {
            throw "Repeated attempts were not limited (HTTP $($limited.StatusCode))."
        }
        $authStage = 'revoke all own sessions'
        $selfTokenMatch = [regex]::Match([string]$newLogin.Headers['Set-Cookie'], 'householdhub_session=([0-9a-f]{64})')
        if (-not $selfTokenMatch.Success)
        {
            throw 'Could not prepare self-revocation check.'
        }
        $selfToken = $selfTokenMatch.Groups[1].Value
        $selfAccount = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$selfToken" }
        $selfCsrf = [regex]::Match($selfAccount.Content, "action='/account/revoke-sessions'><input type='hidden' name='csrf' value='([0-9a-f]{64})'")
        if (-not $selfCsrf.Success)
        {
            throw 'Sign out all devices form was missing.'
        }
        $revokeAll = Invoke-HouseholdForm -Uri 'http://127.0.0.1:8081/account/revoke-sessions' -Headers ($formHeaders + @{ Cookie = "householdhub_session=$selfToken" }) -Fields @{ csrf = $selfCsrf.Groups[1].Value }
        if ($revokeAll.StatusCode -ne 302)
        {
            throw 'Could not revoke all own sessions.'
        }
        foreach ($token in @($selfToken, $rotatedToken))
        {
            $revokedAccount = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/account' -Headers @{ Cookie = "householdhub_session=$token" }
            if ($revokedAccount.Content -notmatch 'Sign in')
            {
                throw 'Sign out all devices left a session active.'
            }
        }
    }
    catch
    {
        throw "Authentication integration failed during ${authStage}: $($_.Exception.ToString())"
    }

    $liveResponse = Invoke-WebRequest -Uri 'http://127.0.0.1:8081/health/live'
    if ($liveResponse.StatusCode -ne 200 -or $liveResponse.Content -notmatch '"status":"ok"')
    {
        throw "Liveness failed: $($liveResponse.Content)"
    }

    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $proxyStartupOutput = docker run --rm --network none -e ASPNETCORE_ENVIRONMENT=Production -e 'ConnectionStrings__Default=Host=localhost;Database=test;Username=test' --entrypoint dotnet household-hub-app HouseholdHub.dll 2>&1 | Out-String
    $proxyStartupExitCode = $LASTEXITCODE
    if ($proxyStartupExitCode -eq 0 -or $proxyStartupOutput -notmatch 'TRUSTED_PROXY_IPS')
    {
        $ErrorActionPreference = $previousErrorAction
        throw 'Production startup did not fail when trusted proxy addresses are missing.'
    }
    $startupOutput = docker run --rm --network none -e ASPNETCORE_ENVIRONMENT=Production -e RequireTrustedProxy=false -e 'ConnectionStrings__Default=Host=localhost;Database=test;Username=test' --entrypoint dotnet household-hub-app HouseholdHub.dll 2>&1 | Out-String
    $startupExitCode = $LASTEXITCODE
    $ErrorActionPreference = $previousErrorAction
    if ($startupExitCode -eq 0 -or $startupOutput -notmatch 'DB_PASSWORD_FILE')
    {
        throw 'Production startup did not fail with a clear missing-secret error.'
    }

    Write-Output 'PASS: app and database health, readiness, per-response CSP nonce, and fail-closed production startup.'
}
finally
{
    # HTTP responses are kept in memory; no temporary files need cleanup.
    if ($script:AuthHttpClient)
    {
        $script:AuthHttpClient.Dispose()
    }
}
