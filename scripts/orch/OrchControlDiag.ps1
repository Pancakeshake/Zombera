# OrchControlDiag.ps1 - Phase 3 Command & Pipeline Diagnostics + Token-Saver Telemetry.
# Reads retained cli.json (zero LLM tokens) to compute per-verb p50/p95/max/fail-rate/drift,
# plus cached RTK, Context Mode, and 250k compact-cap hook health. Windows PowerShell 5.1 only.

if (-not (Test-Path function:Read-OrchCliHistoryStore)) { . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1') }
if (-not (Test-Path function:Read-OrchControlJsonFile)) { . (Join-Path $PSScriptRoot 'OrchControlSeeds.ps1') }

function Get-OrchControlPercentile {
    param([double[]] $SortedValues, [double] $P)
    if ($null -eq $SortedValues -or $SortedValues.Count -eq 0) { return 0.0 }
    if ($SortedValues.Count -eq 1) { return [double]$SortedValues[0] }
    $rank = ($P / 100.0) * ($SortedValues.Count - 1)
    $lo = [int][math]::Floor($rank)
    $hi = [int][math]::Ceiling($rank)
    if ($lo -eq $hi) { return [double]$SortedValues[$lo] }
    $w = $rank - $lo
    return ([double]$SortedValues[$lo] * (1.0 - $w)) + ([double]$SortedValues[$hi] * $w)
}

function Get-OrchControlCommandDiagnostics {
    param([string] $Root, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $store = Read-OrchCliHistoryStore -Root $Root
    if (-not $store.ok -or @($store.records).Count -eq 0) {
        return [pscustomobject][ordered]@{
            available = $false; notice = [string]$store.notice
            totalRecords = 0; verbCount = 0; regressedCount = 0
            regressions = @(); verbs = @()
        }
    }
    $cut24h = $NowUtc.AddHours(-24)
    $cut7d = $NowUtc.AddDays(-7)
    $groups = @{}
    $ordinal = 0
    foreach ($rec in @($store.records)) {
        $ordinal++
        $row = ConvertTo-OrchCliHistoryRow -Record $rec -Ordinal $ordinal
        if ($null -eq $row) { continue }
        $verb = [string]$row.command
        if ([string]::IsNullOrWhiteSpace($verb)) { continue }
        if (-not $groups.ContainsKey($verb)) {
            $groups[$verb] = @{
                verb = $verb; count = 0; timed = 0; failed = 0
                allMs = (New-Object 'System.Collections.Generic.List[double]')
                recent24h = (New-Object 'System.Collections.Generic.List[double]')
                baseline7d = (New-Object 'System.Collections.Generic.List[double]')
                sources = @{}
            }
        }
        $g = $groups[$verb]
        $g.count++
        if ($row.status -eq 'failed') { $g.failed++ }
        if (-not [string]::IsNullOrWhiteSpace([string]$row.source)) { $g.sources[[string]$row.source] = $true }
        if ($row.timed -and $null -ne $row.durationMs) {
            $ms = [double]$row.durationMs
            $g.timed++
            [void]$g.allMs.Add($ms)
            $dt = [DateTime]::MinValue
            $stamp = if (-not [string]::IsNullOrWhiteSpace([string]$row.startUtc)) { [string]$row.startUtc } else { [string]$row.seenUtc }
            if ([DateTime]::TryParse($stamp, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$dt)) {
                $dtUtc = $dt.ToUniversalTime()
                if ($dtUtc -ge $cut24h) { [void]$g.recent24h.Add($ms) }
                elseif ($dtUtc -ge $cut7d) { [void]$g.baseline7d.Add($ms) }
            }
        }
    }

    $verbs = @()
    $regressions = @()
    foreach ($k in @($groups.Keys)) {
        $g = $groups[$k]
        $sortedAll = @($g.allMs.ToArray() | Sort-Object)
        $p50 = [math]::Round((Get-OrchControlPercentile $sortedAll 50), 0)
        $p95 = [math]::Round((Get-OrchControlPercentile $sortedAll 95), 0)
        $maxMs = if ($sortedAll.Count -gt 0) { [math]::Round([double]$sortedAll[$sortedAll.Count - 1], 0) } else { 0 }
        $recentP50 = if ($g.recent24h.Count -gt 0) { [math]::Round((Get-OrchControlPercentile @($g.recent24h.ToArray() | Sort-Object) 50), 0) } else { $p50 }
        $baseP50 = if ($g.baseline7d.Count -ge 2) { [math]::Round((Get-OrchControlPercentile @($g.baseline7d.ToArray() | Sort-Object) 50), 0) } else { $p50 }
        $drift = if ($baseP50 -gt 0 -and $g.recent24h.Count -ge 2) { [math]::Round(($recentP50 / $baseP50), 2) } else { 1.0 }
        $failRate = if ($g.count -gt 0) { [math]::Round((100.0 * [double]$g.failed / [double]$g.count), 1) } else { 0.0 }
        $isSlowDrift = ($drift -ge 1.5 -and $g.recent24h.Count -ge 2 -and ($recentP50 - $baseP50) -ge 200)
        $isHighFail = ($failRate -ge 20.0 -and $g.failed -ge 2)
        $regressed = ($isSlowDrift -or $isHighFail)
        $reason = ''
        if ($isSlowDrift) { $reason = ('24h p50 ' + $recentP50 + 'ms vs 7d ' + $baseP50 + 'ms (' + $drift + 'x)') }
        if ($isHighFail) {
            $fNote = ($failRate.ToString([Globalization.CultureInfo]::InvariantCulture) + '% fail (' + $g.failed + '/' + $g.count + ')')
            $reason = if ($reason) { $reason + ' · ' + $fNote } else { $fNote }
        }
        $item = [pscustomobject][ordered]@{
            verb = $g.verb; count = [int]$g.count; timed = [int]$g.timed
            failed = [int]$g.failed; failRatePct = $failRate
            p50Ms = [long]$p50; p95Ms = [long]$p95; maxMs = [long]$maxMs
            baselineP50Ms = [long]$baseP50; recent24hP50Ms = [long]$recentP50
            driftRatio = $drift; regressed = $regressed; reason = $reason
            sources = @($g.sources.Keys | Sort-Object)
        }
        $verbs += $item
        if ($regressed) { $regressions += $item }
    }
    $verbs = @($verbs | Sort-Object @{ Expression = { [bool]$_.regressed }; Descending = $true }, @{ Expression = { [long]$_.p95Ms }; Descending = $true }, @{ Expression = { [int]$_.count }; Descending = $true } | Select-Object -First 40)
    $regressions = @($regressions | Sort-Object @{ Expression = { [double]$_.driftRatio }; Descending = $true } | Select-Object -First 12)
    return [pscustomobject][ordered]@{
        available = $true; notice = ''
        totalRecords = @($store.records).Count
        verbCount = $verbs.Count
        regressedCount = $regressions.Count
        regressions = @($regressions)
        verbs = @($verbs)
    }
}

function Get-OrchControlTokenSaverStatus {
    param([string] $Root)
    $isTest = (Test-Path function:Test-OrchUnderTestState) -and (Test-OrchUnderTestState $Root)
    $homeDir = [string]$env:USERPROFILE
    $rtk = [ordered]@{ available = $false; commands = 0; savedTokens = [long]0; savingsPct = 0.0; note = 'not probed' }
    if (-not $isTest) {
        $cachePath = Join-Path $Root 'control\token-savers-cache.json'
        $cached = Read-OrchControlJsonFile -Path $cachePath -MaxBytes 65536
        $fresh = $false
        if ($null -ne $cached -and -not [string]::IsNullOrWhiteSpace([string]$cached.checkedUtc)) {
            $dt = [DateTime]::MinValue
            if ([DateTime]::TryParse([string]$cached.checkedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$dt)) {
                if (([DateTime]::UtcNow - $dt.ToUniversalTime()).TotalMinutes -lt 5) { $fresh = $true }
            }
        }
        if ($fresh -and $null -ne $cached.rtk) {
            $rtk = [ordered]@{
                available = [bool]$cached.rtk.available; commands = [int]$cached.rtk.commands
                savedTokens = [long]$cached.rtk.savedTokens; savingsPct = [double]$cached.rtk.savingsPct
                note = [string]$cached.rtk.note
            }
        } else {
            $rtkExe = @(
                (Join-Path $homeDir '.gemini\antigravity\bin\rtk.exe'),
                (Join-Path $homeDir '.local\bin\rtk.exe')
            ) | Where-Object { [IO.File]::Exists($_) } | Select-Object -First 1
            if ($rtkExe) {
                try {
                    $psi = New-Object System.Diagnostics.ProcessStartInfo
                    $psi.FileName = $rtkExe; $psi.Arguments = 'gain --format json'
                    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
                    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
                    $p = [Diagnostics.Process]::Start($psi)
                    $out = $p.StandardOutput.ReadToEnd()
                    if ($p.WaitForExit(2000) -and $p.ExitCode -eq 0 -and -not [string]::IsNullOrWhiteSpace($out)) {
                        $j = ConvertFrom-Json -InputObject $out -ErrorAction Stop
                        $sum = if ($null -ne $j.summary) { $j.summary } else { $j }
                        $rtk.available = $true
                        $rtk.commands = [int](ConvertTo-OrchControlDouble $sum.total_commands 0)
                        $rtk.savedTokens = [long](ConvertTo-OrchControlDouble $sum.total_saved 0)
                        $rtk.savingsPct = [math]::Round((ConvertTo-OrchControlDouble $sum.avg_savings_pct 0), 1)
                        $rtk.note = 'rtk gain --format json'
                    } else {
                        try { if (-not $p.HasExited) { $p.Kill() } } catch { }
                        $rtk.available = $true; $rtk.note = 'rtk installed (no gain stats yet)'
                    }
                } catch { $rtk.available = $true; $rtk.note = 'rtk installed' }
            } else { $rtk.note = 'rtk.exe not found' }
            try {
                $cdir = [IO.Path]::GetDirectoryName($cachePath)
                if (-not [IO.Directory]::Exists($cdir)) { $null = [IO.Directory]::CreateDirectory($cdir) }
                $saveObj = [ordered]@{ checkedUtc = [DateTime]::UtcNow.ToString('o'); rtk = $rtk }
                [IO.File]::WriteAllText($cachePath, (ConvertTo-Json -InputObject $saveObj -Compress -Depth 6), (New-Object Text.UTF8Encoding($false)))
            } catch { }
        }
    }
    $cmPlug = Read-OrchControlJsonFile (Join-Path $homeDir '.gemini\config\plugins\antigravity-plugin-context-mode\plugin.json') 65536
    $cmDbPath = Join-Path $homeDir '.context-mode\context.db'
    $cmDbKb = if ([IO.File]::Exists($cmDbPath)) { [math]::Round(((New-Object IO.FileInfo($cmDbPath)).Length / 1024.0), 1) } else { 0 }
    $capHook = [IO.File]::Exists((Join-Path $homeDir '.gemini\config\hooks\context-cap-250k.mjs'))
    $cliSet = Read-OrchControlJsonFile (Join-Path $homeDir '.gemini\antigravity-cli\settings.json') 32768
    return [pscustomobject][ordered]@{
        rtk = [pscustomobject]$rtk
        contextMode = [pscustomobject][ordered]@{
            installed = ($null -ne $cmPlug); version = $(if ($null -ne $cmPlug) { [string]$cmPlug.version } else { '' })
            dbKb = $cmDbKb
        }
        compactCapHook = [pscustomobject][ordered]@{ active = $capHook; capTokens = 250000 }
        cliSettings = [pscustomobject][ordered]@{
            model = $(if ($null -ne $cliSet) { [string]$cliSet.model } else { '' })
            useG1Credits = $(if ($null -ne $cliSet) { [bool]$cliSet.useG1Credits } else { $false })
        }
    }
}

function Get-OrchControlDiagData {
    param([string] $Root, [DateTime] $NowUtc = [DateTime]::UtcNow)
    return [ordered]@{
        commands = (Get-OrchControlCommandDiagnostics -Root $Root -NowUtc $NowUtc)
        tokenSavers = (Get-OrchControlTokenSaverStatus -Root $Root)
    }
}
