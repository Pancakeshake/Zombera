# OrchControlSims.ps1 - Phase 2 Offline Simulations & Playtest Hub collector and safe runner.
# Windows PowerShell 5.1 only. Zero LLM tokens; bounded background runs with per-sim locks.

if (-not (Test-Path function:Get-OrchControlRepoRoot)) { . (Join-Path $PSScriptRoot 'OrchControlSeeds.ps1') }

function Get-OrchControlSimCatalog {
    param([string] $ManifestPath = '')
    if ([string]::IsNullOrWhiteSpace($ManifestPath)) {
        $ManifestPath = Join-Path $PSScriptRoot 'recipes\simulations.json'
    }
    $data = Read-OrchControlJsonFile -Path $ManifestPath -MaxBytes 131072
    if ($null -eq $data -or $null -eq $data.simulations) { return @() }
    return @($data.simulations)
}

function Get-OrchControlSimHistoryPath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'control') 'sim-history.jsonl')
}

function Read-OrchControlSimHistory {
    param([string] $Root, [int] $Limit = 60)
    $path = Get-OrchControlSimHistoryPath $Root
    if (-not [IO.File]::Exists($path)) { return @() }
    $rows = @()
    try {
        $lines = @([IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8))
        $start = [Math]::Max(0, $lines.Count - $Limit)
        for ($i = $lines.Count - 1; $i -ge $start; $i--) {
            if ([string]::IsNullOrWhiteSpace($lines[$i])) { continue }
            try { $rows += (ConvertFrom-Json -InputObject $lines[$i] -ErrorAction Stop) } catch { }
        }
    } catch { return @() }
    return @($rows)
}

function Add-OrchControlSimHistory {
    param([string] $Root, [string] $SimId, [string] $Status, [long] $DurationMs,
        [int] $ExitCode = 0, [string] $Note = '', [string] $LogPath = '')
    $path = Get-OrchControlSimHistoryPath $Root
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $entry = [ordered]@{
        utc = [DateTime]::UtcNow.ToString('o'); simId = $SimId; status = $Status
        durationMs = $DurationMs; exitCode = $ExitCode; note = $Note; logPath = $LogPath
    }
    $line = (ConvertTo-Json -InputObject $entry -Compress -Depth 6) + "`n"
    [IO.File]::AppendAllText($path, $line, (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]$entry
}

function Get-OrchControlPlaytestTelemetry {
    param([string] $ProjectRoot)
    $latestPath = Join-Path $ProjectRoot 'artifacts\playtest\latest.txt'
    $ledgerPath = Join-Path $ProjectRoot 'artifacts\playtest\ledger.md'
    $latest = [ordered]@{ available = $false; runId = ''; outcome = ''; joinedMs = 0; settleP50Ms = 0.0; warnings = 0; errors = 0; exceptions = 0 }
    if ([IO.File]::Exists($latestPath)) {
        try {
            $lines = @([IO.File]::ReadAllLines($latestPath, [Text.Encoding]::UTF8) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
            if ($lines.Count -ge 1) { $latest.runId = $lines[0].Trim(); $latest.available = $true }
            if ($lines.Count -ge 2) {
                $kv = $lines[1]
                $m = [regex]::Match($kv, 'outcome=(\S+)'); if ($m.Success) { $latest.outcome = $m.Groups[1].Value }
                $m = [regex]::Match($kv, 'joinedMs=(-?\d+)'); if ($m.Success) { $latest.joinedMs = [int]$m.Groups[1].Value }
                $m = [regex]::Match($kv, 'settleP50ms=([0-9.]+)'); if ($m.Success) { $latest.settleP50Ms = ConvertTo-OrchControlDouble $m.Groups[1].Value 0 }
                $m = [regex]::Match($kv, 'warnings=(\d+)'); if ($m.Success) { $latest.warnings = [int]$m.Groups[1].Value }
                $m = [regex]::Match($kv, 'errors=(\d+)'); if ($m.Success) { $latest.errors = [int]$m.Groups[1].Value }
                $m = [regex]::Match($kv, 'exceptions=(\d+)'); if ($m.Success) { $latest.exceptions = [int]$m.Groups[1].Value }
            }
        } catch { }
    }
    $rows = @()
    if ([IO.File]::Exists($ledgerPath)) {
        try {
            $allLines = @([IO.File]::ReadAllLines($ledgerPath, [Text.Encoding]::UTF8))
            $dataLines = @($allLines | Where-Object { $_ -match '^\|' -and $_ -notmatch '^\|\s*runId\s*\|' -and $_ -notmatch '^\|\s*-+' })
            $tail = @($dataLines | Select-Object -Last 25)
            foreach ($ln in $tail) {
                $cols = @($ln.Trim().Trim('|').Split('|') | ForEach-Object { $_.Trim() })
                if ($cols.Count -lt 17) { continue }
                $rows += [pscustomobject][ordered]@{
                    runId = $cols[0]; label = $cols[1]
                    joinedMs = [int](ConvertTo-OrchControlDouble $cols[2] -1)
                    settleP50 = [math]::Round((ConvertTo-OrchControlDouble $cols[10] 0), 1)
                    settleP95 = [math]::Round((ConvertTo-OrchControlDouble $cols[11] 0), 1)
                    drawCalls = [int](ConvertTo-OrchControlDouble $cols[12] 0)
                    warnings = [int](ConvertTo-OrchControlDouble $cols[14] 0)
                    errors = [int](ConvertTo-OrchControlDouble $cols[15] 0)
                    exceptions = [int](ConvertTo-OrchControlDouble $cols[16] 0)
                }
            }
        } catch { }
    }
    return [pscustomobject][ordered]@{
        latest = [pscustomobject]$latest
        budgetTargetMs = 14000
        historyCount = $rows.Count
        rows = @($rows)
    }
}

function Get-OrchControlOfflineTestsSummary {
    param([string] $ProjectRoot)
    $path = Join-Path $ProjectRoot 'artifacts\offline-tests\last-run.json'
    $data = Read-OrchControlJsonFile -Path $path -MaxBytes 262144
    if ($null -eq $data) {
        return [pscustomobject][ordered]@{ available = $false; verdict = 'none'; generatedAt = ''; suiteCount = 0; pass = 0; fail = 0; suites = @() }
    }
    $suites = @()
    foreach ($s in @($data.suites)) {
        if ($null -eq $s) { continue }
        $suites += [pscustomobject][ordered]@{
            name = [string]$s.name; pass = [int]$s.pass; fail = [int]$s.fail
            knownBug = [int]$s.knownBug; seconds = [math]::Round((ConvertTo-OrchControlDouble $s.seconds 0), 1)
            buildError = $(if ($null -ne $s.buildError) { [string]$s.buildError } else { '' })
        }
    }
    $tot = $data.totals
    return [pscustomobject][ordered]@{
        available = $true; generatedAt = [string]$data.generatedAt
        verdict = $(if ($null -ne $tot) { [string]$tot.verdict } else { 'unknown' })
        suiteCount = $suites.Count
        pass = $(if ($null -ne $tot) { [int]$tot.pass } else { 0 })
        fail = $(if ($null -ne $tot) { [int]$tot.fail } else { 0 })
        suites = @($suites | Select-Object -First 30)
    }
}

function Get-OrchControlSimsData {
    param([string] $Root, [string] $ProjectRoot = '', [string] $ManifestPath = '')
    $repo = Get-OrchControlRepoRoot $ProjectRoot
    $catalog = @(Get-OrchControlSimCatalog -ManifestPath $ManifestPath)
    $history = @(Read-OrchControlSimHistory -Root $Root -Limit 60)
    $latestBySim = @{}
    $prevBySim = @{}
    foreach ($h in $history) {
        $sid = [string]$h.simId
        if (-not $latestBySim.ContainsKey($sid)) { $latestBySim[$sid] = $h }
        elseif (-not $prevBySim.ContainsKey($sid)) { $prevBySim[$sid] = $h }
    }
    $lockDir = Join-Path $Root 'control\locks'
    $sims = @()
    $readyCount = 0; $passCount = 0; $failCount = 0; $runningCount = 0
    foreach ($spec in $catalog) {
        $id = [string]$spec.id
        $entryFull = Join-Path $repo ([string]$spec.entry)
        $exists = [IO.File]::Exists($entryFull)
        if ($exists) { $readyCount++ }
        $running = $false; $runPid = 0
        $lockPath = Join-Path $lockDir ('sim-' + $id + '.lock')
        if ([IO.File]::Exists($lockPath)) {
            try {
                $rawPid = ([IO.File]::ReadAllText($lockPath, [Text.Encoding]::UTF8)).Trim()
                if ([int]::TryParse($rawPid, [ref]$runPid) -and $runPid -gt 0 -and
                    $null -ne (Get-Process -Id $runPid -ErrorAction SilentlyContinue)) {
                    $running = $true; $runningCount++
                }
            } catch { }
        }
        $last = if ($latestBySim.ContainsKey($id)) { $latestBySim[$id] } else { $null }
        $prev = if ($prevBySim.ContainsKey($id)) { $prevBySim[$id] } else { $null }
        $status = if ($running) { 'running' } elseif (-not $exists) { 'missing' } elseif ($null -eq $last) { 'idle' } else { [string]$last.status }
        if ($status -eq 'pass') { $passCount++ } elseif ($status -eq 'fail') { $failCount++ }
        $lastMs = if ($null -ne $last) { [long]$last.durationMs } else { [long]0 }
        $deltaMs = if ($null -ne $last -and $null -ne $prev -and [long]$prev.durationMs -gt 0) { [long]$last.durationMs - [long]$prev.durationMs } else { $null }
        $sims += [pscustomobject][ordered]@{
            id = $id; title = [string]$spec.title; category = [string]$spec.category
            kind = [string]$spec.kind; entry = [string]$spec.entry; available = $exists
            status = $status; running = $running; pid = $runPid
            lastUtc = $(if ($null -ne $last) { [string]$last.utc } else { '' })
            lastMs = $lastMs; deltaMs = $deltaMs
            lastNote = $(if ($null -ne $last) { [string]$last.note } else { '' })
            logPath = $(if ($null -ne $last) { [string]$last.logPath } else { '' })
            ownerHints = @($spec.ownerHints)
        }
    }
    return [ordered]@{
        total = $sims.Count; ready = $readyCount; running = $runningCount
        passed = $passCount; failed = $failCount
        sims = @($sims)
        playtest = (Get-OrchControlPlaytestTelemetry -ProjectRoot $repo)
        offlineTests = (Get-OrchControlOfflineTestsSummary -ProjectRoot $repo)
        history = @($history | Select-Object -First 30)
    }
}

function Invoke-OrchServeControlRunSim {
    param($Body, [string] $Root, [string] $ProjectRoot = '', [string] $ManifestPath = '')
    $simId = ''
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['simId']) { $simId = ([string]$Body.simId).Trim().ToLowerInvariant() }
    if ([string]::IsNullOrWhiteSpace($simId) -or $simId -cnotmatch '^[a-z0-9][a-z0-9-]{0,39}$') {
        Throw-Orch 3 'control-run-sim: invalid simId'
    }
    $catalog = @(Get-OrchControlSimCatalog -ManifestPath $ManifestPath)
    $spec = @($catalog | Where-Object { [string]$_.id -ceq $simId })[0]
    if ($null -eq $spec) { Throw-Orch 3 ('control-run-sim: unknown simulation "' + $simId + '"') }
    $repo = Get-OrchControlRepoRoot $ProjectRoot
    $entryFull = Join-Path $repo ([string]$spec.entry)
    $lockDir = Join-Path $Root 'control\locks'
    $runsDir = Join-Path $Root 'control\runs'
    foreach ($d in @($lockDir, $runsDir)) { if (-not [IO.Directory]::Exists($d)) { $null = [IO.Directory]::CreateDirectory($d) } }
    $lockPath = Join-Path $lockDir ('sim-' + $simId + '.lock')
    if ([IO.File]::Exists($lockPath)) {
        try {
            $oldPid = 0
            $rawPid = ([IO.File]::ReadAllText($lockPath, [Text.Encoding]::UTF8)).Trim()
            if ([int]::TryParse($rawPid, [ref]$oldPid) -and $oldPid -gt 0 -and
                $null -ne (Get-Process -Id $oldPid -ErrorAction SilentlyContinue)) {
                return [ordered]@{ ok = $false; action = 'control-run-sim'; simId = $simId; error = ('simulation "' + $simId + '" is already running (pid ' + $oldPid + ')') }
            }
        } catch { }
    }
    $isTest = (Test-Path function:Test-OrchUnderTestState) -and (Test-OrchUnderTestState $Root)
    if ($isTest) {
        $entry = Add-OrchControlSimHistory -Root $Root -SimId $simId -Status 'queued-test' -DurationMs 0 -ExitCode 0 -Note 'test-state dry run'
        return [ordered]@{ ok = $true; action = 'control-run-sim'; simId = $simId; testMode = $true; history = $entry; message = ('Queued test-mode simulation ' + $simId) }
    }
    if (-not [IO.File]::Exists($entryFull)) { Throw-Orch 2 ('control-run-sim: entry not found on disk: ' + [string]$spec.entry) }
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $runId = 'sim-' + $simId + '-' + $stamp
    $logPath = Join-Path $runsDir ($runId + '.log')
    $wrapPath = Join-Path $runsDir ($runId + '.wrapper.ps1')
    $histPath = Get-OrchControlSimHistoryPath $Root
    $extraArgs = @($spec.args | ForEach-Object { "'" + ([string]$_).Replace("'", "''") + "'" }) -join ', '
    $execLine = if ([string]$spec.kind -eq 'dotnet-test') {
        "& dotnet test '$entryFull' @($extraArgs) 2>&1 | Out-File -FilePath '$logPath' -Encoding utf8"
    } else {
        "& powershell.exe -NoProfile -ExecutionPolicy Bypass -File '$entryFull' @($extraArgs) 2>&1 | Out-File -FilePath '$logPath' -Encoding utf8"
    }
    $wrapper = @(
        '$sw = [Diagnostics.Stopwatch]::StartNew()'
        $execLine
        '$code = $LASTEXITCODE; $sw.Stop()'
        '$st = if ($code -eq 0) { "pass" } else { "fail" }'
        ('$rec = [ordered]@{ utc=[DateTime]::UtcNow.ToString("o"); simId="' + $simId + '"; status=$st; durationMs=[long]$sw.ElapsedMilliseconds; exitCode=[int]$code; note=("exit " + $code); logPath="' + $logPath.Replace('\', '\\') + '" }')
        ('[IO.File]::AppendAllText("' + $histPath.Replace('\', '\\') + '", ((ConvertTo-Json -InputObject $rec -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))')
        ('Remove-Item -LiteralPath "' + $lockPath.Replace('\', '\\') + '" -Force -ErrorAction SilentlyContinue')
    ) -join "`r`n"
    [IO.File]::WriteAllText($wrapPath, ($wrapper + "`r`n"), (New-Object Text.UTF8Encoding($false)))
    $hostExe = Join-Path $PSHOME 'powershell.exe'
    $p = Start-Process -FilePath $hostExe -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File',$wrapPath) -WorkingDirectory $repo -PassThru -WindowStyle Hidden
    [IO.File]::WriteAllText($lockPath, [string]$p.Id, (New-Object Text.UTF8Encoding($false)))
    $null = Add-OrchControlSimHistory -Root $Root -SimId $simId -Status 'running' -DurationMs 0 -ExitCode 0 -Note ('pid ' + $p.Id) -LogPath $logPath
    return [ordered]@{
        ok = $true; action = 'control-run-sim'; simId = $simId; runId = $runId; pid = [int]$p.Id
        logPath = $logPath; message = ('Started offline simulation "' + $simId + '" (pid ' + $p.Id + ')')
    }
}
