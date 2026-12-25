param(
    # Push services may use this address to contact the operator about a problem.
    [Parameter(Mandatory = $true)][ValidatePattern('^(mailto:[^\s@]+@[^\s@]+|https://\S+)$')][string]$Contact,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$path = Join-Path $repoRoot 'secrets/push_key.txt'
if ((Test-Path -LiteralPath $path) -and -not $Force)
{
    throw 'secrets/push_key.txt already exists. Replacing it turns off notifications on every device until each one is enabled again. Use -Force to replace it.'
}

New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force | Out-Null
$key = [System.Security.Cryptography.ECDsa]::Create([System.Security.Cryptography.ECCurve]::CreateFromFriendlyName('nistP256'))
try
{
    $private = [Convert]::ToBase64String($key.ExportPkcs8PrivateKey())
    [System.IO.File]::WriteAllText($path, "$Contact`n$private`n", [System.Text.UTF8Encoding]::new($false))
}
finally
{
    $key.Dispose()
}
Write-Host 'Created secrets/push_key.txt. Keep it private and do not replace it. Start the app with compose.push.yaml added, as described in the README.'
