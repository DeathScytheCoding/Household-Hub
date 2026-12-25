<#
.SYNOPSIS
Formats the PowerShell scripts, or with -Check reports unformatted files and lint findings.
#>
param([switch]$Check)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$settings = Join-Path $repoRoot 'PSScriptAnalyzerSettings.psd1'
Import-Module PSScriptAnalyzer -RequiredVersion 1.24.0

$problems = 0
foreach ($file in (git -C $repoRoot ls-files '*.ps1'))
{
    $path = Join-Path $repoRoot $file
    if ($Check)
    {
        foreach ($finding in (Invoke-ScriptAnalyzer -Path $path -Settings $settings))
        {
            Write-Host "${file}:$($finding.Line) $($finding.RuleName): $($finding.Message)"
            $problems++
        }
    }
    $current = [System.IO.File]::ReadAllText($path)
    $formatted = Invoke-Formatter -ScriptDefinition $current -Settings $settings
    # The formatter can leave spaces at the end of a line. None of the scripts has a here-string that needs them.
    $formatted = $formatted -replace '[ \t]+(?=\r?\n)', ''
    if ($formatted -cne $current)
    {
        if ($Check)
        {
            Write-Host "$file is not formatted."
            $problems++
        }
        else
        {
            [System.IO.File]::WriteAllText($path, $formatted)
            Write-Host "Formatted $file."
        }
    }
}
if ($problems -gt 0)
{
    exit 1
}
