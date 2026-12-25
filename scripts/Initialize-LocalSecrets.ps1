$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$secretsDirectory = Join-Path $repoRoot 'secrets'
$passwordPaths = @(
    (Join-Path $secretsDirectory 'db_password.txt'),
    (Join-Path $secretsDirectory 'db_app_password.txt')
)

New-Item -ItemType Directory -Path $secretsDirectory -Force | Out-Null
# The containers read these files as other users, so on Linux and macOS the folder keeps other people on the server out.
if ($IsLinux -or $IsMacOS)
{
    chmod 700 $secretsDirectory
}

foreach ($passwordPath in $passwordPaths)
{
    if (-not (Test-Path -LiteralPath $passwordPath))
    {
        $randomBytes = New-Object byte[] 48
        [System.Security.Cryptography.RandomNumberGenerator]::Fill($randomBytes)
        $password = [Convert]::ToBase64String($randomBytes)
        [System.IO.File]::WriteAllText($passwordPath, $password)
        Write-Host "Created $([System.IO.Path]::GetFileName($passwordPath)). It is ignored by Git."
    }
    else
    {
        Write-Host "$([System.IO.Path]::GetFileName($passwordPath)) already exists; left it unchanged."
    }
}
