#requires -Version 5.1
<#
    Grep gate for the pure Farming and Needs cores: no engine references, no file-scoped namespaces,
    and every file stays under 500 lines. Prints each file's line count.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$coreDirs = @(
    (Join-Path $root '..\..\Assets\01_Game\00_Framework\Core\Farming'),
    (Join-Path $root '..\..\Assets\01_Game\00_Framework\Core\Needs')
)

$files = @()
foreach ($dir in $coreDirs) {
    $core = [System.IO.Path]::GetFullPath($dir)
    if (-not (Test-Path $core)) {
        Write-Host "FAIL: core directory not found: $core" -ForegroundColor Red
        exit 1
    }

    # Recursive: the ItemStoreSetFarmStores adapter lives in Core\Farming\Adapters and must pass the same gate.
    $files += @(Get-ChildItem -Path $core -Filter '*.cs' -File -Recurse)
}

$files = @($files | Sort-Object FullName)
if ($files.Count -eq 0) {
    Write-Host "FAIL: no C# files under the core directories" -ForegroundColor Red
    exit 1
}

$failures = @()
foreach ($file in $files) {
    $lines = @(Get-Content -Path $file.FullName)
    $count = $lines.Count
    Write-Host ("{0,5}  {1}" -f $count, $file.Name)

    if ($count -gt 499) {
        $failures += ("{0}: {1} lines (limit 499)" -f $file.Name, $count)
    }

    $text = [string]::Join("`n", $lines)
    if ($text -match 'UnityEngine') {
        $failures += ("{0}: contains UnityEngine" -f $file.Name)
    }

    if ($text -match 'UnityEditor') {
        $failures += ("{0}: contains UnityEditor" -f $file.Name)
    }

    if ($text -match '(?m)^namespace\s+[^\r\n;]+;') {
        $failures += ("{0}: file-scoped namespace" -f $file.Name)
    }
}

Write-Host ''
if ($failures.Count -gt 0) {
    foreach ($failure in $failures) {
        Write-Host ("FAIL {0}" -f $failure) -ForegroundColor Red
    }

    exit 1
}

Write-Host ("OK: {0} files pass (no engine refs, block namespaces, < 500 lines)" -f $files.Count) -ForegroundColor Green
exit 0
