param(
    [Parameter(Mandatory=$true)][ValidatePattern('^(mailto:.+|https://.+)$')][string]$Subject,
    [string]$ConfigPath = ".env.vapid"
)

$ErrorActionPreference = 'Stop'
$key = [System.Security.Cryptography.ECDsa]::Create()
try {
    $key.GenerateKey([System.Security.Cryptography.ECCurve]::CreateFromFriendlyName('nistP256'))
    $parameters = $key.ExportParameters($false)
    $rawPublic = [byte[]]::new(65)
    $rawPublic[0] = 4
    [Array]::Copy($parameters.Q.X, 0, $rawPublic, 1, 32)
    [Array]::Copy($parameters.Q.Y, 0, $rawPublic, 33, 32)
    $public = [Convert]::ToBase64String($rawPublic).TrimEnd('=').Replace('+','-').Replace('/','_')
    $private = [Convert]::ToBase64String($key.ExportPkcs8PrivateKey())
    $requestedPath = $PSBoundParameters['ConfigPath']
    if ([string]::IsNullOrWhiteSpace($requestedPath)) { $requestedPath = $ConfigPath }
    if ([string]::IsNullOrWhiteSpace($requestedPath)) { $requestedPath = Join-Path (Get-Location).Path '.env.vapid' }
    $fullPath = [System.IO.Path]::GetFullPath([string]$requestedPath)
    $content = "VAPID_PUBLIC_KEY=$public`nVAPID_PRIVATE_KEY=$private`nVAPID_SUBJECT=$Subject`n"
    [System.IO.File]::WriteAllText($fullPath, $content, [System.Text.UTF8Encoding]::new($false))
    Write-Output "Wrote VAPID configuration to $fullPath"
    Write-Output "Keep that file private. It is ignored by Git. Load it with: docker compose --env-file `"$fullPath`" -f compose.yaml -f compose.dev.yaml up --build -d"
}
finally { $key.Dispose() }
