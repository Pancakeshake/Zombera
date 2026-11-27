# OrchAntigravityUsage.ps1 - cached zero-token local Antigravity usage & % quota projection.
# Reads cached usage\antigravity-usage.json during page builds; refreshed on a 60s TTL
# in the background serve worker via orch_antigravity_usage.mjs. Windows PowerShell 5.1 only.

function Get-OrchAntigravityUsagePath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'usage') 'antigravity-usage.json')
}

function New-OrchAntigravityEmptyWindow {
    return [ordered]@{
        total = [long]0; input = [long]0; cacheRead = [long]0; cacheWrite = [long]0
        output = [long]0; thinking = [long]0; messages = [long]0; sessions = [int]0
        cacheReadShare = 0.0; quotaUnits = 0.0; oldestUtc = ''; rollsOffUtc = ''
    }
}

function New-OrchAntigravityEmptyQuota {
    $emptySlot = [ordered]@{
        known = $false; leftPercent = $null; usedPercent = $null
        resetsAt = ''; unitsNow = 0.0; unitsPerPct = 0.0; freshness = 'uncalibrated'
    }
    return [ordered]@{
        calibrated = $false; asOfUtc = ''; source = 'uncalibrated'
        lowestLeftPercent = $null; quotaLevel = ''
        window5h = $emptySlot; weekly = $emptySlot
    }
}

function New-OrchAntigravityUnavailable {
    param([string] $Notice = 'Antigravity usage not collected yet.')
    return [ordered]@{
        available = $false; checkedUtc = ''; asOfUtc = ''
        source = 'local Antigravity SQLite telemetry'; notice = $Notice
        cliModel = ''; useG1Credits = $false
        window5h = (New-OrchAntigravityEmptyWindow)
        today = (New-OrchAntigravityEmptyWindow)
        week = (New-OrchAntigravityEmptyWindow)
        month = (New-OrchAntigravityEmptyWindow)
        quota = (New-OrchAntigravityEmptyQuota)
        topModels = @(); days = @()
    }
}

function Get-OrchAntigravityUsage {
    param([string] $Root)
    if ([string]::IsNullOrWhiteSpace($Root)) { return (New-OrchAntigravityUnavailable) }
    $path = Get-OrchAntigravityUsagePath -Root $Root
    if (-not [IO.File]::Exists($path)) { return (New-OrchAntigravityUnavailable) }
    try {
        $raw = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
        if ([string]::IsNullOrWhiteSpace($raw)) { return (New-OrchAntigravityUnavailable) }
        $obj = ConvertFrom-Json -InputObject $raw -ErrorAction Stop
        if ($null -eq $obj) { return (New-OrchAntigravityUnavailable) }
        return $obj
    } catch {
        return (New-OrchAntigravityUnavailable 'Cached Antigravity usage could not be read.')
    }
}

function Update-OrchAntigravityUsage {
    param([string] $Root, [switch] $Force, [int] $TtlSeconds = 60)
    if ([string]::IsNullOrWhiteSpace($Root)) { return (New-OrchAntigravityUnavailable) }
    if ((Test-Path function:Test-OrchUnderTestState) -and (Test-OrchUnderTestState $Root)) {
        return (Get-OrchAntigravityUsage -Root $Root)
    }
    $path = Get-OrchAntigravityUsagePath -Root $Root
    if (-not $Force -and [IO.File]::Exists($path)) {
        try {
            $age = ([DateTime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($path)).TotalSeconds
            if ($age -ge 0 -and $age -lt $TtlSeconds) { return (Get-OrchAntigravityUsage -Root $Root) }
        } catch { }
    }
    $scriptPath = Join-Path $PSScriptRoot 'orch_antigravity_usage.mjs'
    if (-not [IO.File]::Exists($scriptPath)) { return (New-OrchAntigravityUnavailable 'orch_antigravity_usage.mjs missing.') }
    $nodeExe = (Get-Command node -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if ([string]::IsNullOrWhiteSpace($nodeExe)) { return (New-OrchAntigravityUnavailable 'node.exe not found on PATH.') }
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $nodeExe; $psi.Arguments = '"' + $scriptPath + '"'
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
        $p = [Diagnostics.Process]::Start($psi)
        $out = $p.StandardOutput.ReadToEnd()
        if ($p.WaitForExit(10000) -and $p.ExitCode -eq 0 -and -not [string]::IsNullOrWhiteSpace($out)) {
            $parsed = ConvertFrom-Json -InputObject $out -ErrorAction Stop
            $dir = [IO.Path]::GetDirectoryName($path)
            if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
            if (Test-Path function:Write-OrchTextAtomic) { Write-OrchTextAtomic -Path $path -Text $out }
            else { [IO.File]::WriteAllText($path, $out, (New-Object Text.UTF8Encoding($false))) }
            return $parsed
        }
        try { if (-not $p.HasExited) { $p.Kill() } } catch { }
    } catch { }
    return (Get-OrchAntigravityUsage -Root $Root)
}

function Format-OrchAntigravityCount {
    param([double] $Value)
    if ($Value -ge 1e9) { return ([math]::Round($Value / 1e9, 1)).ToString([Globalization.CultureInfo]::InvariantCulture) + 'B' }
    if ($Value -ge 1e6) { return ([math]::Round($Value / 1e6, 1)).ToString([Globalization.CultureInfo]::InvariantCulture) + 'M' }
    if ($Value -ge 1e3) { return ([math]::Round($Value / 1e3, 1)).ToString([Globalization.CultureInfo]::InvariantCulture) + 'K' }
    return ([long][math]::Round($Value)).ToString([Globalization.CultureInfo]::InvariantCulture)
}

function Format-OrchAntigravityPct {
    param($Value)
    if ($null -eq $Value) { return '-' }
    $n = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$n)) { return '-' }
    $c = [math]::Min(100.0, [math]::Max(0.0, [math]::Round($n, 1)))
    return ($c.ToString('0.#', [Globalization.CultureInfo]::InvariantCulture) + '%')
}

function Get-OrchAntigravityField {
    param($Obj, [string] $Name, $Default = $null)
    if ($null -eq $Obj) { return $Default }
    if ($Obj -is [Collections.IDictionary]) {
        if ($Obj.Contains($Name) -and $null -ne $Obj[$Name]) { return $Obj[$Name] }
        return $Default
    }
    $prop = $Obj.PSObject.Properties[$Name]
    if ($null -ne $prop -and $null -ne $prop.Value) { return $prop.Value }
    return $Default
}

function Get-OrchAntigravityWindow {
    param($Usage, [string] $Name)
    $v = Get-OrchAntigravityField $Usage $Name $null
    if ($null -ne $v) { return $v }
    return (New-OrchAntigravityEmptyWindow)
}

function Get-OrchAntigravityQuota {
    param($Usage)
    $q = Get-OrchAntigravityField $Usage 'quota' $null
    if ($null -ne $q) { return $q }
    return (New-OrchAntigravityEmptyQuota)
}

function Format-OrchAntigravityQuotaLevel {
    param($Usage)
    $q = Get-OrchAntigravityQuota $Usage
    return [string](Get-OrchAntigravityField $q 'quotaLevel' '')
}

function Format-OrchAntigravityChipValue {
    param($Usage)
    if ($null -eq $Usage -or -not [bool]$Usage.available) { return 'unknown' }
    $q = Get-OrchAntigravityQuota $Usage
    $q5 = Get-OrchAntigravityField $q 'window5h' $null
    $qw = Get-OrchAntigravityField $q 'weekly' $null
    $k5 = [bool](Get-OrchAntigravityField $q5 'known' $false)
    $kw = [bool](Get-OrchAntigravityField $qw 'known' $false)
    if ($k5 -and $kw) {
        return ((Format-OrchAntigravityPct (Get-OrchAntigravityField $q5 'leftPercent' $null)) + ' 5h · ' +
            (Format-OrchAntigravityPct (Get-OrchAntigravityField $qw 'leftPercent' $null)) + ' wk')
    }
    if ($k5) { return ((Format-OrchAntigravityPct (Get-OrchAntigravityField $q5 'leftPercent' $null)) + ' 5h left') }
    if ($kw) { return ((Format-OrchAntigravityPct (Get-OrchAntigravityField $qw 'leftPercent' $null)) + ' wk left') }
    $w5 = Get-OrchAntigravityWindow $Usage 'window5h'
    $wk = Get-OrchAntigravityWindow $Usage 'week'
    $n5 = [double](Get-OrchAntigravityField $w5 'total' 0)
    $n7 = [double](Get-OrchAntigravityField $wk 'total' 0)
    if ($n5 -gt 0 -and $n7 -gt 0) {
        return ((Format-OrchAntigravityCount $n5) + ' 5h · ' + (Format-OrchAntigravityCount $n7) + ' wk')
    }
    if ($n7 -gt 0) { return ((Format-OrchAntigravityCount $n7) + ' wk') }
    if ($n5 -gt 0) { return ((Format-OrchAntigravityCount $n5) + ' 5h') }
    return '0 tok'
}

function Format-OrchAntigravityChipTitle {
    param($Usage)
    if ($null -eq $Usage -or -not [bool]$Usage.available) { return 'Antigravity local telemetry unavailable' }
    $w5 = Get-OrchAntigravityWindow $Usage 'window5h'
    $wk = Get-OrchAntigravityWindow $Usage 'week'
    $q = Get-OrchAntigravityQuota $Usage
    $q5 = Get-OrchAntigravityField $q 'window5h' $null
    $qw = Get-OrchAntigravityField $q 'weekly' $null
    $k5 = [bool](Get-OrchAntigravityField $q5 'known' $false)
    $kw = [bool](Get-OrchAntigravityField $qw 'known' $false)
    $t5 = Format-OrchAntigravityCount ([double](Get-OrchAntigravityField $w5 'total' 0))
    $t7 = Format-OrchAntigravityCount ([double](Get-OrchAntigravityField $wk 'total' 0))
    $s7 = ([math]::Round([double](Get-OrchAntigravityField $wk 'cacheReadShare' 0), 1)).ToString([Globalization.CultureInfo]::InvariantCulture)
    if ($k5 -or $kw) {
        $p5 = Format-OrchAntigravityPct (Get-OrchAntigravityField $q5 'leftPercent' $null)
        $pw = Format-OrchAntigravityPct (Get-OrchAntigravityField $qw 'leftPercent' $null)
        $src = [string](Get-OrchAntigravityField $q 'source' 'synced')
        return ('Antigravity · 5h left=' + $p5 + ' (' + $t5 + ' tok) · weekly left=' + $pw + ' (' + $t7 + ' tok, ' + $s7 + '% cache) · ' + $src)
    }
    $m5 = [long](Get-OrchAntigravityField $w5 'messages' 0)
    $m7 = [long](Get-OrchAntigravityField $wk 'messages' 0)
    return ('Antigravity local usage · 5h=' + $t5 + ' tok (' + $m5 + ' steps) · 7d=' + $t7 + ' tok (' + $m7 + ' steps, ' + $s7 + '% cache) · Click to open Usage & Cost')
}

function Get-OrchAntigravityProjection {
    param([string] $Root, [string] $Since = '')
    $u = Get-OrchAntigravityUsage -Root $Root
    $days = @($u.days | Where-Object { $null -ne $_ -and ([string]::IsNullOrWhiteSpace($Since) -or [string]$_.date -ge $Since) })
    if ($days.Count -gt 30) { $days = @($days | Select-Object -Last 30) }
    $w5 = Get-OrchAntigravityWindow $u 'window5h'
    $today = Get-OrchAntigravityWindow $u 'today'
    $week = Get-OrchAntigravityWindow $u 'week'
    $quota = Get-OrchAntigravityQuota $u
    return [ordered]@{
        available = [bool]$u.available; days = @($days); window5h = $w5; today = $today; week = $week; quota = $quota
        usage = [ordered]@{
            available = [bool]$u.available; checkedUtc = [string]$u.checkedUtc; asOfUtc = [string]$u.asOfUtc
            source = [string]$u.source; notice = [string]$u.notice
            cliModel = [string]$u.cliModel; useG1Credits = [bool]$u.useG1Credits
            window5h = $w5; today = $today; week = $week; quota = $quota; topModels = @($u.topModels)
        }
    }
}

function Get-OrchAntigravityPlanCardHtml {
    param($AgyUsage)
    $avail = ($null -ne $AgyUsage -and [bool]$AgyUsage.available)
    $q = Get-OrchAntigravityQuota $AgyUsage
    $cal = [bool](Get-OrchAntigravityField $q 'calibrated' $false)
    $q5 = Get-OrchAntigravityField $q 'window5h' $null
    $qw = Get-OrchAntigravityField $q 'weekly' $null
    $k5 = [bool](Get-OrchAntigravityField $q5 'known' $false)
    $kw = [bool](Get-OrchAntigravityField $qw 'known' $false)
    $qLvl = [string](Get-OrchAntigravityField $q 'quotaLevel' '')
    $stateKey = if ($cal -or $avail) { 'fresh' } else { 'unknown' }
    $stateLbl = if ($cal) { 'SYNCED' } elseif ($avail) { 'LIVE' } else { 'NO DATA' }
    $mark = if (Test-Path function:Get-OrchUsageProviderMark) { Get-OrchUsageProviderMark 'antigravity' 'plan-logo' } else { '' }
    $w5 = Get-OrchAntigravityWindow $AgyUsage 'window5h'
    $wk = Get-OrchAntigravityWindow $AgyUsage 'week'
    $stat5Num = if ($k5) { Format-OrchAntigravityPct (Get-OrchAntigravityField $q5 'leftPercent' $null) } elseif ($avail) { Format-OrchAntigravityCount ([double](Get-OrchAntigravityField $w5 'total' 0)) } else { '-' }
    $stat5Lbl = if ($k5) { '5h left' } else { '5h tokens' }
    $statWNum = if ($kw) { Format-OrchAntigravityPct (Get-OrchAntigravityField $qw 'leftPercent' $null) } elseif ($avail) { Format-OrchAntigravityCount ([double](Get-OrchAntigravityField $wk 'total' 0)) } else { '-' }
    $statWLbl = if ($kw) { 'weekly left' } else { '7d tokens' }
    $left5Txt = if ($k5) { Format-OrchAntigravityPct (Get-OrchAntigravityField $q5 'leftPercent' $null) } else { '-' }
    $leftWTxt = if ($kw) { Format-OrchAntigravityPct (Get-OrchAntigravityField $qw 'leftPercent' $null) } else { '-' }
    $used5Num = if ($k5) { [math]::Min(100, [math]::Max(0, [double](Get-OrchAntigravityField $q5 'usedPercent' 0))) } else { 0.0 }
    $usedWNum = if ($kw) { [math]::Min(100, [math]::Max(0, [double](Get-OrchAntigravityField $qw 'usedPercent' 0))) } else { 0.0 }
    $cliModel = if ($null -ne $AgyUsage -and -not [string]::IsNullOrWhiteSpace([string]$AgyUsage.cliModel)) { [string]$AgyUsage.cliModel } else { 'default' }
    $g1Txt = if ($null -ne $AgyUsage -and [bool]$AgyUsage.useG1Credits) { 'ON' } else { 'false (hard stop)' }
    $topModel = 'n/a'
    if ($avail -and $null -ne $AgyUsage.topModels -and @($AgyUsage.topModels).Count -gt 0) {
        $m0 = @($AgyUsage.topModels)[0]
        $topModel = [string]$m0.model + ' (' + (Format-OrchAntigravityCount ([double]$m0.tokens)) + ' · ' + [string]$m0.cacheHitPct + '% cache)'
    }
    $w5Meta = if ($avail) { (Format-OrchAntigravityCount ([double](Get-OrchAntigravityField $w5 'total' 0))) + ' tok · ' + [string][long](Get-OrchAntigravityField $w5 'messages' 0) + ' steps · ' + ([math]::Round([double](Get-OrchAntigravityField $w5 'cacheReadShare' 0), 1)).ToString([Globalization.CultureInfo]::InvariantCulture) + '% cache' } else { 'not supplied' }
    $wkMeta = if ($avail) { (Format-OrchAntigravityCount ([double](Get-OrchAntigravityField $wk 'total' 0))) + ' tok · ' + [string][long](Get-OrchAntigravityField $wk 'messages' 0) + ' steps · ' + [string][int](Get-OrchAntigravityField $wk 'sessions' 0) + ' sessions' } else { 'not supplied' }
    $asOf = if ($cal) { Format-OrchUsagePlanStamp ([string](Get-OrchAntigravityField $q 'asOfUtc' '')) } elseif ($avail) { Format-OrchUsagePlanStamp ([string]$AgyUsage.asOfUtc) } else { 'not supplied' }
    $rows = ''
    $rows += New-OrchUsagePlanMetaRow '5h rolling window' $w5Meta
    $rows += New-OrchUsagePlanMetaRow '7d weekly window' $wkMeta
    $rows += New-OrchUsagePlanMetaRow 'Top model (7d)' $topModel
    $rows += New-OrchUsagePlanMetaRow 'CLI Quota Guard' ($cliModel + ' · useG1Credits ' + $g1Txt)
    $rows += New-OrchUsagePlanMetaRow 'Quota sync' ([string](Get-OrchAntigravityField $q 'source' 'uncalibrated') + ' · ' + $(if ($asOf) { $asOf } else { 'n/a' }))

    $meters = '<div class="agy-meters">'
    $u5s = $used5Num.ToString('0.#', [Globalization.CultureInfo]::InvariantCulture)
    $uws = $usedWNum.ToString('0.#', [Globalization.CultureInfo]::InvariantCulture)
    $meters += '<div class="agy-meter-row"><span>5h left ' + $left5Txt + '</span><div class="plan-meter" role="meter" aria-label="Antigravity 5h window used" aria-valuemin="0" aria-valuemax="100" aria-valuenow="' + $u5s + '"><span style="width:' + $u5s + '%"></span></div></div>'
    $meters += '<div class="agy-meter-row"><span>Weekly left ' + $leftWTxt + '</span><div class="plan-meter" role="meter" aria-label="Antigravity weekly window used" aria-valuemin="0" aria-valuemax="100" aria-valuenow="' + $uws + '"><span style="width:' + $uws + '%"></span></div></div>'
    $meters += '</div>'

    $qlAttr = if ($qLvl) { ' data-quota-level="' + $qLvl + '"' } else { '' }
    $html = '<article class="card plan-card" id="plan-antigravity" data-provider="antigravity" data-known="' + $cal.ToString().ToLowerInvariant() + '" data-freshness="' + $stateKey + '"' + $qlAttr + '>'
    $html += '<div class="plan-head"><div class="plan-title">' + $mark + '<h2 id="plan-title-antigravity">Antigravity</h2></div>'
    $html += '<span class="pill plan-state ' + $stateKey + '">' + $stateLbl + '</span></div>'
    $html += '<div class="plan-stats"><div class="plan-stat"><span class="plan-number">' + (ConvertTo-OrchUsagePlanText $stat5Num) + '</span><span class="plan-word">' + $stat5Lbl + '</span></div>'
    $html += '<div class="plan-stat"><span class="plan-number">' + (ConvertTo-OrchUsagePlanText $statWNum) + '</span><span class="plan-word">' + $statWLbl + '</span></div></div>'
    $html += $meters + '<dl class="plan-meta">' + $rows + '</dl>'
    $html += '<div class="agy-sync-row"><input type="number" id="agy-sync-5h" min="0" max="100" step="1" placeholder="5h % left" aria-label="Antigravity 5h percent left">'
    $html += '<input type="number" id="agy-sync-wk" min="0" max="100" step="1" placeholder="Weekly % left" aria-label="Antigravity weekly percent left">'
    $html += '<button type="button" class="btn" id="agy-sync-save">Sync %</button><span class="note" id="agy-sync-msg"></span></div>'
    return $html + '</article>'
}
