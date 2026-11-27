# OrchDispatchDecide.ps1 - dispatch decision rules and the shared small helpers.
# Windows PowerShell 5.1 only. Read-only: nothing here writes a file.

function Get-OrchDispatchUtc { return [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture) }

function Get-OrchDispatchProp {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        foreach ($k in @($Object.Keys)) { if ([string]$k -ieq $Name) { return $Object[$k] } }
        return $Default
    }
    if ($Object -is [string]) { return $Default }
    try { $p = $Object.PSObject.Properties[$Name]; if ($null -ne $p) { return $p.Value } } catch { }
    return $Default
}

function Set-OrchDispatchProp {
    param($Object, [string] $Name, $Value)
    if ($null -eq $Object) { return }
    if ($Object -is [System.Collections.IDictionary]) { $Object[$Name] = $Value; return }
    $null = $Object | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
}

function ConvertTo-OrchDispatchBool {
    param($Value)
    if ($Value -is [bool]) { return $Value }
    if ($null -eq $Value) { return $false }
    $s = ([string]$Value).Trim().ToLowerInvariant()
    if ($s -in @('true', '1', 'yes')) { return $true }
    if ($s -in @('false', '0', 'no', '')) { return $false }
    return [bool]$Value
}

function Get-OrchDispatchName {
    param($Object)
    if ($null -eq $Object) { return '' }
    if ($Object -is [string]) { return [string]$Object }
    return [string](Get-OrchDispatchProp $Object 'name' '')
}

function Test-OrchDispatchShaSame {
    param([string] $A, [string] $B)
    $a = ([string]$A).Trim().ToLowerInvariant(); $b = ([string]$B).Trim().ToLowerInvariant()
    if ($a.Length -eq 0 -or $b.Length -eq 0) { return $false }
    if ($a -eq $b) { return $true }
    if ($a.Length -ge 7 -and $b.Length -ge 7) {
        if ($a.Length -lt $b.Length -and $b.StartsWith($a)) { return $true }
        if ($b.Length -lt $a.Length -and $a.StartsWith($b)) { return $true }
    }
    return $false
}

function Test-OrchDispatchLabStale {
    param($Profile, $Config)
    foreach ($name in @('labBehind', 'labBehindTarget')) {
        $flag = Get-OrchDispatchProp $Profile $name $null
        if ($null -ne $flag) { return (ConvertTo-OrchDispatchBool $flag) }
    }
    $labSha = [string](Get-OrchDispatchProp $Profile 'baseSha' '')
    if ([string]::IsNullOrWhiteSpace($labSha)) { $labSha = [string](Get-OrchDispatchProp $Profile 'labBaseSha' '') }
    $targetSha = [string](Get-OrchDispatchProp $Config 'targetBaseSha' '')
    if ([string]::IsNullOrWhiteSpace($labSha) -or [string]::IsNullOrWhiteSpace($targetSha)) { return $false }
    return (-not (Test-OrchDispatchShaSame $labSha $targetSha))
}

function Get-OrchDispatchHandoffFor {
    param($Profile, [string] $Root)
    if ($null -eq $Profile) { return '' }
    if ($Profile -is [string]) {
        $leaf = [IO.Path]::GetFileName([string]$Profile)
        if ($leaf.Length -eq 0) { return '' }
        if (-not $leaf.EndsWith('.md')) { $leaf += '.md' }
        return (Join-Path (Join-Path $Root 'handoff') $leaf)
    }
    $path = Get-OrchDispatchProp $Profile 'handoffPath' $null
    if ($null -ne $path) { return [string]$path }
    $name = [string](Get-OrchDispatchProp $Profile 'name' '')
    if ([string]::IsNullOrWhiteSpace($name)) { return '' }
    return (Join-Path (Join-Path $Root 'handoff') ($name + '.md'))
}

function Get-OrchDispatchClosestHandoff {
    param($Match, [string] $Root, $Target = $null, $Runner = $null)
    if ($null -eq $Target) { $Target = Get-OrchDispatchProp $Match 'target' $null }
    if ($null -eq $Runner) { $Runner = Get-OrchDispatchProp $Match 'runnerUp' $null }
    if ($null -ne $Target) {
        $path = Get-OrchDispatchHandoffFor $Target $Root
        if (-not [string]::IsNullOrWhiteSpace($path)) { return $path }
    }
    return (Get-OrchDispatchHandoffFor $Runner $Root)
}

function Get-OrchDispatchHoldInfo {
    param($State, [string] $Name)
    $result = [pscustomobject]@{ Set = $false; Reason = '' }
    if ($null -eq $State) { return $result }
    foreach ($h in @($State.holds)) {
        if ([string]$h.name -ceq $Name) { $result.Set = $true; $result.Reason = [string]$h.reason; return $result }
    }
    return $result
}

function Resolve-OrchDispatchDecision {
    param($Match, $Config, [string] $Root)
    if ($null -eq $Match) { return $null }
    $minScore = 2.0; $maxBytes = [long]2097152; $score = 0.0
    $rawMin = Get-OrchDispatchProp $Config 'minScore' $null
    if ($null -ne $rawMin) { try { $minScore = [double]$rawMin } catch { $minScore = 2.0 } }
    $rawMax = Get-OrchDispatchProp $Config 'maxResumeBytes' $null
    if ($null -ne $rawMax) { try { $maxBytes = [long]$rawMax } catch { $maxBytes = [long]2097152 } }
    $rawScore = Get-OrchDispatchProp $Match 'score' $null
    if ($null -ne $rawScore) { try { $score = [double]$rawScore } catch { $score = 0.0 } }
    $inv = [Globalization.CultureInfo]::InvariantCulture
    Set-OrchDispatchProp $Match 'queue' $false
    Set-OrchDispatchProp $Match 'seedHandoff' ''
    Set-OrchDispatchProp $Match 'decisionReason' ''
    # The matcher returns the target and runner-up by name. Resolve them to full
    # profiles so carrier, state, session and handoff facts are the real ones.
    $targetRaw = Get-OrchDispatchProp $Match 'target' $null
    $runnerRaw = Get-OrchDispatchProp $Match 'runnerUp' $null
    $profiles = @()
    if ($targetRaw -is [string]) {
        if (Test-Path function:Get-OrchDispatchProfiles) {
            try { $profiles = @(Get-OrchDispatchProfiles -Root $Root) } catch { $profiles = @() }
        }
    }
    $target = $targetRaw
    if ($target -is [string]) {
        $name = [string]$target; $found = $null
        foreach ($p in @($profiles)) { if ((Get-OrchDispatchName $p) -ieq $name) { $found = $p; break } }
        if ($null -ne $found) { $target = $found; Set-OrchDispatchProp $Match 'targetProfile' $found }
        else { $target = [pscustomobject]@{ name = $name; handoffPath = ''; carrier = ''; state = ''; sessionId = '' } }
    }
    $runner = $runnerRaw
    if ($runner -is [string]) {
        $name = [string]$runner; $found = $null
        foreach ($p in @($profiles)) { if ((Get-OrchDispatchName $p) -ieq $name) { $found = $p; break } }
        if ($null -ne $found) { $runner = $found; Set-OrchDispatchProp $Match 'runnerUpProfile' $found }
    }
    if ($score -lt $minScore) {
        Set-OrchDispatchProp $Match 'decision' 'fresh'
        Set-OrchDispatchProp $Match 'seedHandoff' (Get-OrchDispatchClosestHandoff -Match $Match -Root $Root -Target $target -Runner $runner)
        Set-OrchDispatchProp $Match 'decisionReason' ('score ' + $score.ToString('0.###', $inv) + ' is below minScore ' + $minScore.ToString('0.###', $inv))
        return $Match
    }
    $targetName = Get-OrchDispatchName $target
    if ($null -eq $target -or [string]::IsNullOrWhiteSpace($targetName)) {
        Set-OrchDispatchProp $Match 'decision' 'fresh'
        Set-OrchDispatchProp $Match 'seedHandoff' (Get-OrchDispatchClosestHandoff -Match $Match -Root $Root -Target $target -Runner $runner)
        Set-OrchDispatchProp $Match 'decisionReason' 'no matching chat; fresh run'
        return $Match
    }
    $carrier = ([string](Get-OrchDispatchProp $target 'carrier' '')).ToLowerInvariant()
    if ($carrier -eq 'claude') {
        Set-OrchDispatchProp $Match 'decision' 'message-claude'
        Set-OrchDispatchProp $Match 'decisionReason' ("target '" + $targetName + "' uses the Claude carrier; message it through the mailbox")
        return $Match
    }
    if ($carrier -eq 'codex') {
        Set-OrchDispatchProp $Match 'decision' 'message-codex'
        Set-OrchDispatchProp $Match 'decisionReason' ("target '" + $targetName + "' uses the Codex carrier; queue its mailbox and never resume it with dsh")
        return $Match
    }
    $state = ([string](Get-OrchDispatchProp $target 'state' '')).ToLowerInvariant()
    $sessionId = [string](Get-OrchDispatchProp $target 'sessionId' '')
    $sessionBytes = [long]0
    try { $sessionBytes = [long](Get-OrchDispatchProp $target 'sessionBytes' 0) } catch { $sessionBytes = [long]0 }
    $sizeOk = ($sessionBytes -le $maxBytes)
    $behind = Test-OrchDispatchLabStale $target $Config
    $labSha = [string](Get-OrchDispatchProp $target 'baseSha' '')
    $baseSha = [string](Get-OrchDispatchProp $Config 'targetBaseSha' '')
    $targetHandoff = Get-OrchDispatchHandoffFor $target $Root
    $decision = 'fresh-seeded'; $reason = ''
    if ([string]::IsNullOrWhiteSpace($sessionId)) {
        $decision = 'fresh-seeded'; $reason = 'no DeepSeek session id; seed a fresh run from the handoff'
    } elseif ($state -notin @('', 'idle', 'waiting', 'running')) {
        $decision = 'fresh-seeded'; $reason = "DeepSeek chat is $state, not idle or waiting; seed a fresh run"
    } elseif (-not $sizeOk) {
        $decision = 'fresh-seeded'; $reason = 'session size ' + $sessionBytes.ToString($inv) + ' exceeds maxResumeBytes ' + $maxBytes.ToString($inv)
    } elseif ($behind) {
        $decision = 'fresh-seeded'; $reason = "lab base $labSha is behind target base $baseSha"
    } else {
        $decision = 'resume-deepseek'; $reason = 'idle DeepSeek session under maxResumeBytes on the target base'
    }
    if ($decision -eq 'fresh-seeded') { Set-OrchDispatchProp $Match 'seedHandoff' $targetHandoff }
    if ($state -eq 'running') {
        Set-OrchDispatchProp $Match 'queue' $true
        $reason = 'queued behind the running target; ' + $reason
    }
    Set-OrchDispatchProp $Match 'decision' $decision
    Set-OrchDispatchProp $Match 'decisionReason' $reason
    return $Match
}
