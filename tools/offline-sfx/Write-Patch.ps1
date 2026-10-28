#requires -Version 5.1
<#
    Regenerates the v1b apply patch + manifest from artifacts\sfx\stage.
    The patch is NEW FILES ONLY (the stage tree is the whole v1 payload); AgentScripts is excluded.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage'
$applyRoot = Join-Path $repoRoot 'artifacts\sfx\apply'
$diffPath = Join-Path $applyRoot 'sfx-v1.diff'
$manifestPath = Join-Path $applyRoot 'manifest.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)

New-Item -ItemType Directory -Force -Path $applyRoot | Out-Null

$files = @(Get-ChildItem -LiteralPath $stageRoot -Recurse -File | Sort-Object FullName)
$diff = New-Object System.Text.StringBuilder
$rows = New-Object 'System.Collections.Generic.List[string]'

foreach ($file in $files) {
    $relative = $file.FullName.Substring($stageRoot.Length).TrimStart('\', '/') -replace '\\', '/'
    $text = [System.IO.File]::ReadAllText($file.FullName)
    $hasFinalNewline = $text.EndsWith("`n")
    $normalized = $text.Replace("`r`n", "`n").Replace("`r", "`n")
    if ($hasFinalNewline) { $normalized = $normalized.Substring(0, $normalized.Length - 1) }
    $lines = if ($normalized.Length -eq 0) { @() } else { $normalized.Split("`n") }

    $hash = (& git hash-object -- $file.FullName).Trim()
    if ($LASTEXITCODE -ne 0 -or $hash.Length -eq 0) { throw "git hash-object failed for $relative" }

    [void]$diff.Append("diff --git a/$relative b/$relative`n")
    [void]$diff.Append("new file mode 100644`n")
    [void]$diff.Append("index 000000000..$hash`n")
    [void]$diff.Append("--- /dev/null`n")
    [void]$diff.Append("+++ b/$relative`n")
    [void]$diff.Append("@@ -0,0 +1,$($lines.Count) @@`n")
    foreach ($line in $lines) { [void]$diff.Append("+$line`n") }
    if (-not $hasFinalNewline -and $lines.Count -gt 0) {
        [void]$diff.Append("\ No newline at end of file`n")
    }

    $rows.Add(("{0} {1}" -f $lines.Count, $relative))
}

$rows.Sort([StringComparer]::Ordinal)
[System.IO.File]::WriteAllText($diffPath, $diff.ToString(), $utf8)
[System.IO.File]::WriteAllText($manifestPath, (($rows -join "`n") + "`n"), $utf8)

Write-Host ("patch  {0} files {1} bytes" -f $files.Count, $diff.Length)
Write-Host ("manifest {0} rows" -f $rows.Count)
