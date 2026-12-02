$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$secretsDirectory = Join-Path $repoRoot 'secrets'
$passwordPath = Join-Path $secretsDirectory 'db_password.txt'

New-Item -ItemType Directory -Path $secretsDirectory -Force | Out-Null

if (-not (Test-Path -LiteralPath $passwordPath)) {
    $randomBytes = New-Object byte[] 48
    [System.Security.Cryptography.RandomNumberGenerator]::Fill($randomBytes)
    $password = [Convert]::ToBase64String($randomBytes)
    [System.IO.File]::WriteAllText($passwordPath, $password)
    Write-Host 'Created secrets/db_password.txt. It is ignored by Git.'
} else {
    Write-Host 'secrets/db_password.txt already exists; left it unchanged.'
}
