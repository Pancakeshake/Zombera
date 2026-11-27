# Test-UsageCliEnded.ps1 - ended-run rule tests, dot-sourced by Test-UsageCli.ps1.
# Shares its scope: $StateRoot, $labRoot, Check, New-Case, Get-Vars, Write-Text,
# Format-Stamp, New-ToolUse, New-ToolResult and New-UsageJson.
# Every must-detect first shows the wrong result on a broken copy of OrchUsageCliEnded.ps1.

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $labRoot 'scripts\orch\OrchUsageReadCursor.ps1')

function New-EndedRun {
    param([string] $Case, [string] $Suffix, [object[]] $Events)
    $folder = Join-Path (Join-Path $Case 'bridge') ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $Suffix)
    $null = New-Item -ItemType Directory -Path $folder -Force
    Write-Text (Join-Path $folder 'task.txt') "# DeepSeek ended fixture`n"
    Write-JsonLines (Join-Path $folder 'events.ndjson') $Events
    return $folder
}

function New-PendingCall {
    param([string] $Id, [DateTime] $At)
    return [ordered]@{
        type = 'tool_call'; callId = $Id; utc = (Format-Stamp $At); tool = 'Bash'
        input = [ordered]@{ command = 'git status' }
    }
}

# Empty $Old returns the real split. Otherwise a mutated copy of the production
# classifier is dot-sourced, used once, and the real definitions are restored.
function Get-EndedSplit {
    param([string] $Case, [string] $Old = '', [string] $New = '')
    $real = Join-Path $labRoot 'scripts\orch\OrchUsageCliEnded.ps1'
    if ([string]::IsNullOrEmpty($Old)) {
        return (Get-OrchUsageCliSplit -Cursor (Read-OrchUsageCursor $Case) -NowUtc ([DateTime]::UtcNow) -Root $Case)
    }
    $text = [IO.File]::ReadAllText($real, [Text.Encoding]::UTF8)
    if ($text.IndexOf($Old, [StringComparison]::Ordinal) -lt 0) { throw "broken copy: pattern not found: $Old" }
    $path = Assert-TestPath (Join-Path $StateRoot ('broken-ended-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.ps1'))
    Write-Text $path $text.Replace($Old, $New)
    try {
        . $path
        return (Get-OrchUsageCliSplit -Cursor (Read-OrchUsageCursor $Case) -NowUtc ([DateTime]::UtcNow) -Root $Case)
    } finally {
        . $real
    }
}

function Test-DeepSeekFinalEnded {
    Write-Host 'ended: a pending DeepSeek call in a run with final.txt is not running'
    $d = New-Case 'ended-final'
    $folder = New-EndedRun $d '424242' @((New-PendingCall 'f1' ([DateTime]::UtcNow.AddSeconds(-20))))
    Write-Text (Join-Path $folder 'final.txt') "done`n"
    $id = [IO.Path]::GetFileName($folder)
    $u = New-UsageJson $d (Get-Vars $d)
    Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    $real = Get-EndedSplit $d
    $bad = Get-EndedSplit $d 'if ([IO.File]::Exists($finalPath)) {' 'if ($false) {'
    Check 'must-detect: ignoring final.txt loses its rule (detected)' (@($bad.ended | Where-Object { [string]$_.sourceId -eq $id -and ([string]$_.rule).Contains('final.txt') }).Count -eq 0) ($bad.ended | ConvertTo-Json -Depth 3)
    $ended = @($real.ended | Where-Object { [string]$_.sourceId -eq $id })
    Check 'the final.txt call is not running and is ended with the final.txt rule' (@($u.data.cliRunning | Where-Object { [string]$_.sourceId -eq $id }).Count -eq 0 -and $ended.Count -eq 1 -and ([string]$ended[0].rule).Contains('final.txt')) ($real | ConvertTo-Json -Depth 4)
    Check 'the ended row keeps source, sourceId, file, tool, command and startUtc' ($ended.Count -eq 1 -and [string]$ended[0].source -eq 'deepseek' -and [string]$ended[0].file -eq (Join-Path $folder 'events.ndjson') -and [string]$ended[0].tool -eq 'git' -and [string]$ended[0].command -eq 'git status' -and -not [string]::IsNullOrWhiteSpace([string]$ended[0].startUtc)) ($ended | ConvertTo-Json -Depth 4)
}

function Test-DeepSeekNoLinkStaleEnded {
    Write-Host 'ended: no pid link plus stale events.ndjson ends the call'
    $d = New-Case 'ended-stale'
    $folder = New-EndedRun $d '0' @((New-PendingCall 's1' ([DateTime]::UtcNow.AddSeconds(-20))))
    $id = [IO.Path]::GetFileName($folder)
    [IO.File]::SetLastWriteTimeUtc((Join-Path $folder 'events.ndjson'), [DateTime]::UtcNow.AddMinutes(-45))
    $u = New-UsageJson $d (Get-Vars $d)
    Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    $real = Get-EndedSplit $d
    $bad = Get-EndedSplit $d 'if ($null -ne $eventsAge -and $eventsAge -gt $StaleMinutes) {' 'if ($false) {'
    Check 'must-detect: ignoring the stale window keeps it running (detected)' (@($bad.running | Where-Object { [string]$_.sourceId -eq $id }).Count -eq 1) ($bad | ConvertTo-Json -Depth 3)
    Check 'the stale call is not running and the rule names events.ndjson' (@($u.data.cliRunning | Where-Object { [string]$_.sourceId -eq $id }).Count -eq 0 -and @($real.ended | Where-Object { [string]$_.sourceId -eq $id -and ([string]$_.rule).Contains('events.ndjson') }).Count -eq 1) ($real | ConvertTo-Json -Depth 4)
}

function Test-DeepSeekLiveStaysRunning {
    Write-Host 'running: a live Invoke-DeepSeek process keeps the pending call running'
    $d = New-Case 'ended-live'
    $p = $null
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $psExe
        $psi.Arguments = '-NoProfile -Command "Start-Sleep -Seconds 120; # Invoke-DeepSeek"'
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
        $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi; $null = $p.Start()
        Start-Sleep -Milliseconds 700
        $folder = New-EndedRun $d ([string]$p.Id) @((New-PendingCall 'l1' ([DateTime]::UtcNow.AddSeconds(-20))))
        $id = [IO.Path]::GetFileName($folder)
        $u = New-UsageJson $d (Get-Vars $d)
        Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
        if ($null -eq $u.data) { return }
        $real = Get-EndedSplit $d
        $bad = Get-EndedSplit $d 'if ($live) { return '''' }' 'if ($false) { return '''' }'
        Check 'must-detect: ignoring the live process ends it (detected)' (@($bad.ended | Where-Object { [string]$_.sourceId -eq $id }).Count -eq 1) ($bad | ConvertTo-Json -Depth 3)
        Check 'the live call stays running in cliRunning and the split' (@($u.data.cliRunning | Where-Object { [string]$_.sourceId -eq $id }).Count -eq 1 -and @($real.running | Where-Object { [string]$_.sourceId -eq $id }).Count -eq 1 -and @($real.ended | Where-Object { [string]$_.sourceId -eq $id }).Count -eq 0) ($real | ConvertTo-Json -Depth 4)
    } finally {
        if ($null -ne $p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    }
}

function Test-ClaudeLaterResultEnded {
    Write-Host 'ended: a later tool_result leaves an older Claude call ended'
    $d = New-Case 'ended-later'
    $b = [DateTime]::UtcNow
    Write-JsonLines (Join-Path $d 'claude\A--Zombera-fixture\later.jsonl') @(
        (New-ToolUse 'l1' 'git status' (Format-Stamp $b.AddSeconds(-90))),
        (New-ToolUse 'l2' 'python x.py' (Format-Stamp $b.AddSeconds(-80))),
        (New-ToolResult 'l2' (Format-Stamp $b.AddSeconds(-20))))
    $u = New-UsageJson $d (Get-Vars $d)
    Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    $real = Get-EndedSplit $d
    $bad = Get-EndedSplit $d 'if ($null -ne $Pending -and [string]$Pending.endedBy -eq ''later-result'') {' 'if ($false) {'
    Check 'must-detect: ignoring endedBy keeps the older call running (detected)' (@($bad.running | Where-Object { [string]$_.sourceId -eq 'later' -and [string]$_.tool -eq 'git' }).Count -eq 1) ($bad | ConvertTo-Json -Depth 3)
    Check 'the older call is not running and the rule names the later tool result' (@($u.data.cliRunning | Where-Object { [string]$_.sourceId -eq 'later' -and [string]$_.tool -eq 'git' }).Count -eq 0 -and @($real.ended | Where-Object { [string]$_.sourceId -eq 'later' -and [string]$_.tool -eq 'git' -and ([string]$_.rule).Contains('later tool result') }).Count -eq 1) ($real | ConvertTo-Json -Depth 4)
}

function Test-ClaudeTranscriptStaleEnded {
    Write-Host 'ended: a stale Claude transcript ends the pending call'
    $d = New-Case 'ended-claude-stale'
    $path = Join-Path $d 'claude\A--Zombera-fixture\stale.jsonl'
    Write-JsonLines $path @((New-ToolUse 't1' 'git log' (Format-Stamp ([DateTime]::UtcNow.AddSeconds(-30)))))
    [IO.File]::SetLastWriteTimeUtc($path, [DateTime]::UtcNow.AddMinutes(-45))
    $u = New-UsageJson $d (Get-Vars $d)
    Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    $real = Get-EndedSplit $d
    $bad = Get-EndedSplit $d 'if ($null -ne $transcriptAge -and $transcriptAge -gt $StaleMinutes) {' 'if ($false) {'
    Check 'must-detect: ignoring the stale transcript keeps it running (detected)' (@($bad.running | Where-Object { [string]$_.sourceId -eq 'stale' }).Count -eq 1) ($bad | ConvertTo-Json -Depth 3)
    Check 'the stale call is not running and the rule names transcript stale' (@($u.data.cliRunning | Where-Object { [string]$_.sourceId -eq 'stale' }).Count -eq 0 -and @($real.ended | Where-Object { [string]$_.sourceId -eq 'stale' -and ([string]$_.rule).Contains('transcript stale') }).Count -eq 1) ($real | ConvertTo-Json -Depth 4)
}

function Test-RunningCountExcludesEnded {
    Write-Host 'running count: cliRunning keeps the live Claude call and drops the ended one'
    $d = New-Case 'ended-count'
    $root = Join-Path $d 'claude\A--Zombera-fixture'
    Write-JsonLines (Join-Path $root 'kept.jsonl') @((New-ToolUse 'k1' 'git status' (Format-Stamp ([DateTime]::UtcNow.AddSeconds(-20)))))
    $gonePath = Join-Path $root 'gone.jsonl'
    Write-JsonLines $gonePath @((New-ToolUse 'g1' 'python x.py' (Format-Stamp ([DateTime]::UtcNow.AddSeconds(-30)))))
    [IO.File]::SetLastWriteTimeUtc($gonePath, [DateTime]::UtcNow.AddMinutes(-45))
    $u = New-UsageJson $d (Get-Vars $d)
    Check 'usage -Json exits 0' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    $real = Get-EndedSplit $d
    $bad = Get-EndedSplit $d 'if ([string]::IsNullOrEmpty($rule)) { $running.Add($row) }' 'if ($true) { $running.Add($row) }'
    $ids = @($u.data.cliRunning | ForEach-Object { [string]$_.sourceId } | Sort-Object)
    Check 'must-detect: treating every pending call as running lists both (detected)' (@($bad.running).Count -eq 2) ($bad | ConvertTo-Json -Depth 3)
    Check 'cliRunning holds only the kept call' (($ids -join ',') -eq 'kept' -and @($real.ended | Where-Object { [string]$_.sourceId -eq 'gone' }).Count -eq 1) (($ids -join ',') + ' kept=' + @($real.running).Count)
}

function Test-StaleMinutesConfig {
    Write-Host 'stale minutes: default 30, cli-config.json and a positive test override win'
    $d = New-Case 'stale-minutes'
    Check 'default stale minutes is 30' ((Get-OrchUsageCliStaleMinutes -Root $d) -eq 30)
    Write-Text (Join-Path $d 'usage\cli-config.json') '{"staleMinutes": 7}'
    Check 'cli-config.json staleMinutes 7 is used' ((Get-OrchUsageCliStaleMinutes -Root $d) -eq 7)
    try {
        $env:ORCH_TEST_USAGE_CLI_STALE_MINUTES = '11'
        Check 'positive test override 11 wins' ((Get-OrchUsageCliStaleMinutes -Root $d) -eq 11)
        $env:ORCH_TEST_USAGE_CLI_STALE_MINUTES = '0'
        Check 'invalid override falls back to the config' ((Get-OrchUsageCliStaleMinutes -Root $d) -eq 7)
    } finally { Remove-Item Env:ORCH_TEST_USAGE_CLI_STALE_MINUTES -ErrorAction SilentlyContinue }
    Write-Text (Join-Path $d 'usage\cli-config.json') '{"staleMinutes": 0}'
    Check 'invalid config falls back to 30' ((Get-OrchUsageCliStaleMinutes -Root $d) -eq 30)
}
