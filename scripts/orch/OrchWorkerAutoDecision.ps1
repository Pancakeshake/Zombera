# OrchWorkerAutoDecision.ps1 - allowance facts, Auto ranking and the bounded Why text.
# Read-only: cached Codex percentage via the existing fresh quota helper and the cached
# DeepSeek balance file. It never fetches a balance, reads a key or calls a provider.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchWorkerAutoBenchmark)) {
    . (Join-Path $PSScriptRoot 'OrchWorkerAutoEvidence.ps1')
}

$script:OrchWorkerAutoReasonMaxChars = 400
$script:OrchWorkerAutoBalanceMaxAgeSeconds = 900

function Get-OrchWorkerAutoThreshold {
    param([string] $Root)
    $threshold = 15.0
    if (Test-Path function:Read-OrchProfileConfig) {
        try {
            $config = Read-OrchProfileConfig $Root
            $parsed = ConvertTo-OrchWorkerAutoNumber $config.lowUsageThresholdPercent 0 100
            if ($parsed.ok) { $threshold = [double]$parsed.value }
        } catch { }
    }
    return $threshold
}

function Read-OrchWorkerAutoDeepSeekBalance {
    param([string] $Root, [DateTime] $NowUtc)
    $unknown = { param($Reason) [pscustomobject]@{ known = $false; total = $null; isAvailable = $null; reason = $Reason } }
    $path = Join-Path (Join-Path $Root 'usage') 'deepseek-balance.json'
    $file = Read-OrchWorkerAutoJson -Root $Root -Path $path -MaxBytes 65536
    if (-not $file.ok) { return (& $unknown 'cache missing or invalid') }
    $okMember = Get-OrchWorkerAutoMember $file.value 'ok'
    if (-not $okMember.present -or $okMember.value -isnot [bool] -or -not [bool]$okMember.value) {
        return (& $unknown 'cache is not a successful reading')
    }
    $currencyMember = Get-OrchWorkerAutoMember $file.value 'currency'
    if (-not $currencyMember.present -or $currencyMember.value -isnot [string] -or
        ([string]$currencyMember.value).Trim() -ine 'USD') { return (& $unknown 'currency is not USD') }
    $totalMember = Get-OrchWorkerAutoMember $file.value 'total'
    if (-not $totalMember.present) { return (& $unknown 'balance total is absent') }
    $total = ConvertTo-OrchWorkerAutoNumber $totalMember.value 0 1000000000
    if (-not $total.ok) { return (& $unknown 'balance total is not a finite number') }
    $available = $true
    $availableMember = Get-OrchWorkerAutoMember $file.value 'isAvailable'
    if ($availableMember.present) {
        if ($availableMember.value -isnot [bool]) { return (& $unknown 'availability flag is not a boolean') }
        $available = [bool]$availableMember.value
    }
    $whenRaw = $null
    $successMember = Get-OrchWorkerAutoMember $file.value 'lastSuccessUtc'
    if ($successMember.present -and $successMember.value -is [string] -and
        -not [string]::IsNullOrWhiteSpace([string]$successMember.value)) { $whenRaw = $successMember.value }
    if ($null -eq $whenRaw) {
        $utcMember = Get-OrchWorkerAutoMember $file.value 'utc'
        if ($utcMember.present) { $whenRaw = $utcMember.value }
    }
    $when = ConvertTo-OrchWorkerAutoUtc $whenRaw
    if ($null -eq $when -or -not (Test-OrchWorkerAutoFreshUtc -When $when -NowUtc $NowUtc -MaxAgeSeconds $script:OrchWorkerAutoBalanceMaxAgeSeconds)) {
        return (& $unknown 'cache is stale or has no verifiable timestamp')
    }
    return [pscustomobject]@{ known = $true; total = [double]$total.value; isAvailable = $available; reason = '' }
}

function Get-OrchWorkerAutoAllowance {
    param([string] $Root, [string] $Id, [double] $ThresholdPercent, [DateTime] $NowUtc)
    $unknown = {
        param($Text) [pscustomobject]@{ known = $false; kind = 'unknown'; value = $null; exhausted = $false
            low = $false; tier = 0; text = $Text }
    }
    switch ([string]$Id) {
        'luna' {
            $quota = $null
            try {
                if (Test-Path function:Get-OrchProfileQuota) {
                    $quota = Get-OrchProfileQuota $Root 'codex' $NowUtc
                }
            } catch { $quota = $null }
            if ($null -eq $quota -or -not [bool]$quota.known) { return (& $unknown 'codex quota unknown') }
            $left = ConvertTo-OrchWorkerAutoNumber $quota.leftPercent 0 100
            if (-not $left.ok) { return (& $unknown 'codex quota unknown') }
            $percent = [double]$left.value
            if ($percent -le 0) {
                return [pscustomobject]@{ known = $true; kind = 'percent'; value = $percent; exhausted = $true
                    low = $false; tier = 0; text = 'codex weekly quota exhausted' }
            }
            $low = ($percent -le $ThresholdPercent)
            $text = 'codex ' + $percent.ToString('0.#', [Globalization.CultureInfo]::InvariantCulture) + '% weekly left'
            if ($low) {
                $text += ' (at/below ' + $ThresholdPercent.ToString('0.#', [Globalization.CultureInfo]::InvariantCulture) + '% threshold)'
            }
            return [pscustomobject]@{ known = $true; kind = 'percent'; value = $percent; exhausted = $false
                low = $low; tier = $(if ($low) { 1 } else { 0 }); text = $text }
        }
        'deepseek' {
            $balance = Read-OrchWorkerAutoDeepSeekBalance -Root $Root -NowUtc $NowUtc
            if (-not [bool]$balance.known) { return (& $unknown ('deepseek balance unknown (' + [string]$balance.reason + ')')) }
            $money = ([double]$balance.total).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
            if ([double]$balance.total -le 0) {
                return [pscustomobject]@{ known = $true; kind = 'usd'; value = [double]$balance.total; exhausted = $true
                    low = $false; tier = 0; text = 'deepseek $0.00 USD balance (fresh exhausted)' }
            }
            if (-not [bool]$balance.isAvailable) {
                return [pscustomobject]@{ known = $true; kind = 'usd'; value = [double]$balance.total; exhausted = $true
                    low = $false; tier = 0; text = ('deepseek $' + $money + ' USD balance (provider reports unavailable)') }
            }
            return [pscustomobject]@{ known = $true; kind = 'usd'; value = [double]$balance.total; exhausted = $false
                low = $false; tier = 0; text = ('deepseek $' + $money + ' USD balance') }
        }
        'local' {
            return [pscustomobject]@{ known = $true; kind = 'none'; value = $null; exhausted = $false
                low = $false; tier = 0; text = 'local no paid allowance required' }
        }
        'antigravity' {
            return [pscustomobject]@{ known = $true; kind = 'subscription'; value = $null; exhausted = $false
                low = $false; tier = 0; text = 'antigravity CLI available' }
        }
        default { return (& $unknown 'allowance unknown') }
    }
}

function Get-OrchWorkerAutoAllowanceMap {
    param([string] $Root, $Candidates, [double] $ThresholdPercent, [DateTime] $NowUtc)
    $map = @{}
    foreach ($candidate in @($Candidates)) {
        $id = [string]$candidate.id
        if ([string]::IsNullOrWhiteSpace($id) -or $map.ContainsKey($id)) { continue }
        $map[$id] = Get-OrchWorkerAutoAllowance -Root $Root -Id $id -ThresholdPercent $ThresholdPercent -NowUtc $NowUtc
    }
    return $map
}

function Get-OrchWorkerAutoCandidateSummary {
    param($Candidates, $Allowance)
    $parts = @()
    foreach ($candidate in @($Candidates)) {
        $id = [string]$candidate.id
        $text = 'unknown'
        if ($null -ne $Allowance -and $Allowance.ContainsKey($id)) { $text = [string]$Allowance[$id].text }
        $parts += ($id + ' ' + $text)
    }
    return ($parts -join ', ')
}

function Format-OrchWorkerAutoReasonText {
    param([string] $Text)
    $value = [regex]::Replace(([string]$Text), '[\u0000-\u001F\u007F]+', ' ')
    $value = [regex]::Replace($value, '\s+', ' ').Trim()
    if ($value.Length -gt $script:OrchWorkerAutoReasonMaxChars) {
        $value = $value.Substring(0, ($script:OrchWorkerAutoReasonMaxChars - 3)).TrimEnd() + '...'
    }
    return $value
}

function Select-OrchWorkerAutoFallback {
    param($Eligible, $Order, $Allowance)
    $lookup = @{}
    foreach ($candidate in @($Eligible)) { $lookup[[string]$candidate.id] = $candidate }
    $ordered = @()
    $added = @{}
    foreach ($tier in @(0,1)) {
        foreach ($id in @($Order)) {
            if ($added.ContainsKey([string]$id) -or -not $lookup.ContainsKey([string]$id)) { continue }
            $candidate = $lookup[[string]$id]
            $candidateTier = 0
            if ($null -ne $Allowance -and $Allowance.ContainsKey([string]$id)) { $candidateTier = [int]$Allowance[[string]$id].tier }
            if ($candidateTier -ne $tier) { continue }
            $ordered += $candidate; $added[[string]$id] = $true
        }
    }
    foreach ($candidate in @($Eligible)) {
        if (-not $added.ContainsKey([string]$candidate.id)) { $ordered += $candidate; $added[[string]$candidate.id] = $true }
    }
    return $ordered[0].id
}

function Resolve-OrchWorkerAutoDecision {
    param([string] $Root, [string] $TaskType, $Candidates, $Order, $Allowance,
        [double] $ThresholdPercent, [bool] $HasImages, $Pool, $Excluded = @(), [DateTime] $NowUtc)
    $excluded = @($Excluded)
    $eligible = @()
    foreach ($candidate in @($Candidates)) {
        $id = [string]$candidate.id
        $fact = $null
        if ($null -ne $Allowance -and $Allowance.ContainsKey($id)) { $fact = $Allowance[$id] }
        if ($null -ne $fact -and [bool]$fact.exhausted) { $excluded += ($id + ' (' + [string]$fact.text + ')'); continue }
        if ($HasImages -and $id -notin @('luna', 'antigravity')) { $excluded += ($id + ' (no verified image input)'); continue }
        $eligible += $candidate
    }
    if ($TaskType -eq 'fully-specified-implementation') {
        $local = @($eligible | Where-Object { [string]$_.id -eq 'local' })
        if ($local.Count -gt 0) {
            $excluded += 'local (text-only; not auto-delegated for file-edit implementation)'
            $eligible = @($eligible | Where-Object { [string]$_.id -ne 'local' })
        }
    }
    if ($eligible.Count -eq 0) {
        $reason = 'auto: none; task=' + $TaskType + '; basis=no eligible worker'
        if ($HasImages) { $reason += '; constraint=image request requires verified vision image input' }
        if ($TaskType -eq 'fully-specified-implementation' -and @($excluded | Where-Object { $_ -like 'local *' }).Count -gt 0) {
            $reason += '; constraint=local is text-only (no auto file-edit delegation)'
        }
        if ($excluded.Count -gt 0) { $reason += '; excluded=' + ($excluded -join ', ') }
        if (@($Pool).Count -gt 0) { $reason += '; pool=' + (@($Pool) -join ',') }
        return [pscustomobject]@{ ok = $false; worker = ''; basis = 'none'; reason = (Format-OrchWorkerAutoReasonText $reason)
            allowanceText = ''; evidenceText = ''; excluded = @($excluded); eligible = @() }
    }
    $bench = Get-OrchWorkerAutoBenchmark -Root $Root -TaskType $TaskType -Candidates $eligible `
        -Order $Order -Allowance $Allowance -NowUtc $NowUtc
    $basis = 'task policy order; no comparable benchmark evidence'
    $evidenceText = [string]$bench.reason
    $worker = ''
    if ($bench.state -eq 'qualified') {
        $worker = [string]$bench.winner
        $basis = 'mapped measured benchmark (' + $evidenceText + ')'
    } elseif ($bench.state -eq 'unqualified') {
        $evaluated = @($bench.evaluated)
        $unmeasured = @($eligible | Where-Object { $evaluated -notcontains [string]$_.id })
        foreach ($id in @($bench.belowFloor)) { $excluded += ($id + ' (below measured quality floors)') }
        if ($unmeasured.Count -eq 0) {
            $reason = 'auto: none; task=' + $TaskType + '; basis=no qualified benchmark candidate; quality floors not met'
            if ($excluded.Count -gt 0) { $reason += '; excluded=' + ($excluded -join ', ') }
            if (@($Pool).Count -gt 0) { $reason += '; pool=' + (@($Pool) -join ',') }
            return [pscustomobject]@{ ok = $false; worker = ''; basis = 'no-qualified-benchmark'; reason = (Format-OrchWorkerAutoReasonText $reason)
                allowanceText = ''; evidenceText = $evidenceText; excluded = @($excluded); eligible = @() }
        }
        $eligible = @($unmeasured)
        $basis = 'benchmark below quality floors; unmeasured fallback (quality unverified)'
        $worker = Select-OrchWorkerAutoFallback -Eligible $eligible -Order $Order -Allowance $Allowance
    } elseif ($bench.state -eq 'ambiguous') {
        $reason = 'auto: none; task=' + $TaskType + '; basis=ambiguous benchmark evidence; no automatic selection'
        if ($excluded.Count -gt 0) { $reason += '; excluded=' + ($excluded -join ', ') }
        if (@($Pool).Count -gt 0) { $reason += '; pool=' + (@($Pool) -join ',') }
        return [pscustomobject]@{ ok = $false; worker = ''; basis = 'ambiguous'; reason = (Format-OrchWorkerAutoReasonText $reason)
            allowanceText = ''; evidenceText = $evidenceText; excluded = @($excluded); eligible = @() }
    } elseif ($bench.state -eq 'unavailable') {
        $basis = 'benchmark evidence unavailable; task policy order'
        $worker = Select-OrchWorkerAutoFallback -Eligible $eligible -Order $Order -Allowance $Allowance
    } elseif ($bench.state -eq 'inconclusive') {
        $basis = 'not every consented benchmark task qualified; task policy order (quality unverified)'
        $worker = Select-OrchWorkerAutoFallback -Eligible $eligible -Order $Order -Allowance $Allowance
    } else {
        $worker = Select-OrchWorkerAutoFallback -Eligible $eligible -Order $Order -Allowance $Allowance
    }
    if ([string]::IsNullOrWhiteSpace($worker)) {
        $worker = Select-OrchWorkerAutoFallback -Eligible $eligible -Order $Order -Allowance $Allowance
    }
    $chosenFact = $null
    if ($null -ne $Allowance -and $Allowance.ContainsKey($worker)) { $chosenFact = $Allowance[$worker] }
    $allowanceText = 'unknown'
    if ($null -ne $chosenFact) { $allowanceText = [string]$chosenFact.text }
    $reason = 'auto: ' + $worker + '; task=' + $TaskType + '; basis=' + $basis + '; allowance=' + $allowanceText
    if ($null -ne $chosenFact -and [bool]$chosenFact.low) {
        if ($worker -ne 'luna') { $reason += '; low codex allowance conserved' }
        else { $reason += '; low codex allowance; no better eligible alternative' }
    } elseif ($worker -ne 'luna' -and $null -ne $Allowance -and $Allowance.ContainsKey('luna') -and [bool]$Allowance['luna'].low) {
        $reason += '; low codex allowance conserved'
    }
    if ($HasImages) { $reason += '; constraint=image request (verified vision input)' }
    if ($TaskType -eq 'fully-specified-implementation' -and @($excluded | Where-Object { $_ -like 'local *' }).Count -gt 0) {
        $reason += '; constraint=local is text-only'
    }
    if ($excluded.Count -gt 0) { $reason += '; excluded=' + ($excluded -join ', ') }
    if (@($Pool).Count -gt 0) { $reason += '; pool=' + (@($Pool) -join ',') }
    return [pscustomobject]@{ ok = $true; worker = $worker; basis = $basis; reason = (Format-OrchWorkerAutoReasonText $reason)
        allowanceText = $allowanceText; evidenceText = $evidenceText; excluded = @($excluded); eligible = @($eligible) }
}

function Add-OrchWorkerTaskRoutingReason {
    param([string] $Path, [string] $Reason)
    $text = Format-OrchWorkerAutoReasonText $Reason
    if ([string]::IsNullOrWhiteSpace($text) -or -not [IO.File]::Exists($Path)) { return }
    $existing = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    if ($existing -match '(?m)^## Routing decision\s*$') { return }
    $section = "`r`n## Routing decision`r`n- " + $text + "`r`n"
    [IO.File]::AppendAllText($Path, $section, (New-Object Text.UTF8Encoding($false)))
}
