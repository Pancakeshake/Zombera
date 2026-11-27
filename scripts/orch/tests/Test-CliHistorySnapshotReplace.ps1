# Test-CliHistorySnapshotReplace.ps1 - WinPS 5 repeated atomic cache replacement.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$lab = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
. (Join-Path $lab 'scripts\orch\OrchUsageCliHistory.ps1')
. (Join-Path $lab 'scripts\orch\OrchCliHistorySnapshot.ps1')
$root = Join-Path (Join-Path $lab 'test-state') ('cli-cache-replace-' + [guid]::NewGuid().ToString('N'))
$usage = Join-Path $root 'usage'
$null = [IO.Directory]::CreateDirectory($usage)
$source = Join-Path $usage 'cli.json'
$cache = Join-Path $usage 'cli-history-cache.json'
$utf8 = New-Object Text.UTF8Encoding($false)
$script:passed = 0; $script:failed = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail='') {
    if ($Ok) { $script:passed++; Write-Host "  ok    $Name" } else { $script:failed++; Write-Host "  FAIL  $Name $Detail" }
}
function Write-Source([string] $Command, [string] $Id) {
    $row = [ordered]@{ source='orch'; sourceId=$Id; file='private'; tool='git'; command=$Command; startUtc='2026-11-08T01:00:00Z'; durationMs=5; timed=$true; exit=0; seenUtc='2026-11-08T01:00:01Z' }
    [IO.File]::WriteAllText($source, (ConvertTo-Json -InputObject ([ordered]@{ version=1; records=@($row) }) -Depth 6 -Compress), $utf8)
}
Write-Source 'git status --short' 'first'
$first = Update-OrchCliHistorySnapshot -Root $root
Write-Source 'git fetch origin' 'second-change'
$second = Update-OrchCliHistorySnapshot -Root $root
$page = Get-OrchCliHistoryCached -Root $root
Check 'two successive native WinPS updates publish over an existing cache' ($first.ok -and $second.ok -and [IO.File]::Exists($cache)) "first=$($first.notice) second=$($second.notice)"
Check 'the replaced cache reflects the latest source row' ($page.ok -and $page.total -eq 1 -and $page.rows[0].command -eq 'git fetch') "ok=$($page.ok) total=$($page.total) command=$($page.rows[0].command)"
$prior = [IO.File]::ReadAllText($cache, [Text.Encoding]::UTF8)
[IO.File]::WriteAllText($source, '{malformed', $utf8)
$bad = Update-OrchCliHistorySnapshot -Root $root
$after = [IO.File]::ReadAllText($cache, [Text.Encoding]::UTF8)
Check 'malformed source fails closed and preserves the last good cache' (-not $bad.ok -and $prior -ceq $after) "ok=$($bad.ok) notice=$($bad.notice)"
$linkRoot = Join-Path (Join-Path $lab 'test-state') ('cli-cache-link-root-' + [guid]::NewGuid().ToString('N'))
$targetUsage = Join-Path (Join-Path $lab 'test-state') ('cli-cache-link-target-' + [guid]::NewGuid().ToString('N') + '\usage')
$null = [IO.Directory]::CreateDirectory($linkRoot)
$null = [IO.Directory]::CreateDirectory($targetUsage)
$sentinel = Join-Path $targetUsage 'sentinel.txt'
[IO.File]::WriteAllText($sentinel, 'preserve', $utf8)
$null = cmd.exe /c ('mklink /J "' + (Join-Path $linkRoot 'usage') + '" "' + $targetUsage + '"') 2>&1
if ($LASTEXITCODE -ne 0) { throw 'fixture could not create the cache usage junction' }
$unsafeBuild = Update-OrchCliHistorySnapshot -Root $linkRoot
$unsafeRead = Get-OrchCliHistoryCached -Root $linkRoot
Check 'reparse cache directory fails closed without modifying its target' (-not $unsafeBuild.ok -and -not $unsafeRead.ok -and [IO.File]::ReadAllText($sentinel) -ceq 'preserve' -and -not [IO.File]::Exists((Join-Path $targetUsage 'cli-history-cache.json'))) "build=$($unsafeBuild.notice) read=$($unsafeRead.notice)"
Write-Host ("CLI snapshot replacement: {0} passed, {1} failed" -f $script:passed,$script:failed)
if ($script:failed -gt 0) { exit 1 }
