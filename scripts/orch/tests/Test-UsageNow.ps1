# Test-UsageNow.ps1 - running-now cutoff, stopped-without-report section, readable names
# and elapsed formatting. Dot-sourced by Test-Usage.ps1 so Check/New-Case/Get-UsageJson
# and the state-root guard are shared. All writes stay in test-state.

function New-StoppedRun([string] $CaseRoot, [double] $HoursAgo, [int] $FakePid) {
    $when = (Get-Date).AddHours(-$HoursAgo)
    $name = $when.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-' + $FakePid
    $folder = Join-Path (Join-Path $CaseRoot 'bridge') $name
    $null = New-Item -ItemType Directory -Path $folder -Force
    Write-Text (Join-Path $folder 'task.txt') ('stopped ' + $name)
    [IO.Directory]::SetLastWriteTime($folder, $when)
    return [pscustomobject]@{ Folder = $name; When = $when }
}

function Test-RunningNowCutoff {
    Write-Host 'now: stopped runs leave Running now and split into recent and older rows'
    $d = New-Case 'cutoff'
    $two = New-StoppedRun $d 2 2100001
    $thirty = New-StoppedRun $d 30 2100002
    $eighty = New-StoppedRun $d 80 2100003
    $vars = Get-UsageVars $d
    $u = Get-UsageJson $d $vars
    Check 'usage -Json exits 0 with the cutoff defaults' ($u.exit -eq 0 -and $null -ne $u.data) "exit=$($u.exit) $($u.err)"
    if ($null -eq $u.data) { return }
    $inNow = @($u.data.now.deepseek | Where-Object { $_.folder -in @($two.Folder, $thirty.Folder, $eighty.Folder) })
    Check 'running now contains none of the stopped runs' ($inNow.Count -eq 0) ($u.data.now.deepseek | ConvertTo-Json -Depth 5)
    Check 'stopped section has one recent 2 h row' (@($u.data.now.stopped.recent).Count -eq 1 -and [string]$u.data.now.stopped.recent[0].folder -eq $two.Folder) ($u.data.now.stopped | ConvertTo-Json -Depth 5)
    Check 'two older runs collapse into one count and the oldest date' ([int]$u.data.now.stopped.olderCount -eq 2 -and [string]$u.data.now.stopped.oldest -eq $eighty.When.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)) ($u.data.now.stopped | ConvertTo-Json -Depth 5)
    $text = Invoke-OrchCli $d @('usage') $vars
    Check 'text report shows the stopped section and one older row' ($text.out -match 'stopped without a report \(last 24 h\)' -and $text.out -match '2 older runs stopped without report \(oldest ') $text.out
    $wideRun = Invoke-OrchCli $d @('usage', '-Json', '-StoppedHours', '100') $vars
    $wide = $null
    try { $wide = ConvertFrom-Json -InputObject $wideRun.out -ErrorAction Stop } catch { }
    Check 'must-detect cutoff 100 h shows all three stopped runs' ($wideRun.exit -eq 0 -and $null -ne $wide -and @($wide.now.stopped.recent).Count -eq 3 -and [int]$wide.now.stopped.olderCount -eq 0) "exit=$($wideRun.exit) $($wideRun.err)"
    $html = Invoke-OrchCli $d @('usage', '-Html') $vars
    $page = Join-Path $d 'usage\index.html'
    if ($html.exit -eq 0 -and (Test-Path -LiteralPath $page)) {
        $pageText = [IO.File]::ReadAllText($page)
        # The old "Stopped without a report" section is gone; the 2 h run is now an ended
        # row in the Overview process list, so assert the new data rather than old markup.
        $m = [regex]::Match($pageText, '<script type="application/json" id="usage-data">(.*?)</script>')
        $pageData = $null
        try { $pageData = ConvertFrom-Json -InputObject $m.Groups[1].Value -ErrorAction Stop } catch { }
        $stoppedRows = @()
        if ($null -ne $pageData) { $stoppedRows = @($pageData.processes | Where-Object { [string]$_.status -eq 'Stopped / no report' }) }
        Check 'page has the 5 tabs and the stopped run as an ended process row' ($pageText.Contains('data-tab="overview"') -and $pageText.Contains('data-tab="testing"') -and $stoppedRows.Count -eq 1 -and [string]$stoppedRows[0].title -eq ('stopped ' + $two.Folder)) ($pageData | ConvertTo-Json -Depth 4)
    } else {
        Check 'page has the 5 tabs and the stopped run as an ended process row' $false "exit=$($html.exit) $($html.err)"
    }
}

function Test-ChatNames {
    Write-Host 'names: same folder/branch rows differ, the worktree prefix is dropped and names.json wins'
    $d = New-Case 'names'
    $root = Join-Path $d 'claude\A--Zombera--claude-worktrees-fork'
    $null = New-Item -ItemType Directory -Path $root -Force
    $vars = Get-UsageVars $d @{ ORCH_TEST_USAGE_CLAUDE_ROOTS = $root }
    $idA = 'aaaaaaaa-0000-0000-0000-000000000001'
    $idB = 'bbbbbbbb-0000-0000-0000-000000000002'
    $localA = '2026-11-04T10:00:00.000Z'
    $localB = '2026-11-04T11:00:00.000Z'
    $null = Write-JsonLines (Join-Path $root ($idA + '.jsonl')) @(New-AssistantLine $idA 10 1 2 3 0 $localA)
    $null = Write-JsonLines (Join-Path $root ($idB + '.jsonl')) @(New-AssistantLine $idB 20 2 4 6 1 $localB)
    $u = Get-UsageJson $d $vars
    Check 'two sessions from one folder and branch' ($u.exit -eq 0 -and @($u.data.sessions).Count -eq 2) "exit=$($u.exit) $($u.err)"
    if ($u.exit -ne 0 -or @($u.data.sessions).Count -ne 2) { return }
    $sessions = @($u.data.sessions | Sort-Object id)
    $firstA = ([DateTime]::Parse($localA, [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::RoundtripKind)).ToLocalTime().ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
    $firstB = ([DateTime]::Parse($localB, [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::RoundtripKind)).ToLocalTime().ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
    $expectedA = 'fork · main · ' + $firstA + ' · ' + $idA.Substring(0, 8)
    $expectedB = 'fork · main · ' + $firstB + ' · ' + $idB.Substring(0, 8)
    Check 'same folder and branch get different display names' ([string]$sessions[0].name -ne [string]$sessions[1].name) ($sessions | ConvertTo-Json -Depth 5)
    Check 'fallback name has folder, branch, first local time and id prefix' ([string]$sessions[0].name -eq $expectedA -and [string]$sessions[1].name -eq $expectedB) ($sessions | ConvertTo-Json -Depth 5)
    $names = Join-Path $d 'usage\names.json'
    Write-Text $names ('{"' + $idA + '":"Readable A"}')
    $u2 = Get-UsageJson $d $vars
    $named = @($u2.data.sessions | Where-Object { [string]$_.id -eq $idA })
    Check 'names.json entry wins over the fallback' ($named.Count -eq 1 -and [string]$named[0].name -eq 'Readable A') ($u2.data.sessions | ConvertTo-Json -Depth 5)
}

function Test-ElapsedFormat {
    Write-Host 'elapsed: seconds, hours/minutes and days/hours'
    Check '59 s prints as 59.0s' ((Format-OrchUsageSeconds 59) -eq '59.0s')
    Check '3,700 s prints as 1h 1m' ((Format-OrchUsageSeconds 3700) -eq '1h 1m')
    Check '90,000 s prints as 1d 1h' ((Format-OrchUsageSeconds 90000) -eq '1d 1h')
}
