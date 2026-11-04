# OrchManagerBudget.ps1 - manager tick, worker-start and resume caps.
# Windows PowerShell 5.1 only. Counts come from the truth event log, never a separate counter.

function Get-OrchManagerBudgetPath {
    param([string] $Root)
    return (Join-Path $Root 'manager-budget.json')
}

function Get-OrchManagerBudget {
    param([string] $Root)
    $values = [ordered]@{
        maxManagerTicksPerHour = 12
        maxWorkerStartsPerHour = 20
        maxResumesPerAreaPerDay = 20
    }
    $path = Get-OrchManagerBudgetPath $Root
    if ([IO.File]::Exists($path)) {
        try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop }
        catch { Throw-Orch 5 "budget: manager-budget.json is invalid: $($_.Exception.Message)" }
        if ($null -ne $raw) {
            $aliases = @{
                maxManagerTicksPerHour = @('maxManagerTicksPerHour', 'maxTicksPerHour', 'maxManagerTicks')
                maxWorkerStartsPerHour = @('maxWorkerStartsPerHour', 'maxWorkerStarts', 'maxStartsPerHour')
                maxResumesPerAreaPerDay = @('maxResumesPerAreaPerDay', 'maxResumesPerArea', 'maxResumes')
            }
            foreach ($key in $aliases.Keys) {
                foreach ($name in @($aliases[$key])) {
                    if ($null -ne $raw.PSObject.Properties[$name]) { $values[$key] = [int]$raw.$name; break }
                }
            }
        }
    }
    foreach ($key in @($values.Keys)) { if ($values[$key] -lt 0) { $values[$key] = 0 } }
    return [pscustomobject]$values
}

function ConvertTo-OrchBudgetUtc {
    param([string] $Text)
    try {
        return [DateTime]::Parse([string]$Text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

function Get-OrchManagerRecentEvents {
    param([string] $Root, [string] $Command, [int] $Hours = 1)
    $store = Read-OrchStore $Root
    $cutoff = [DateTime]::UtcNow.AddHours(-1 * $Hours)
    $list = @()
    foreach ($e in @($store.Events)) {
        if ([string]$e.cmd -cne $Command) { continue }
        $when = ConvertTo-OrchBudgetUtc ([string]$e.utc)
        if ($when -ne [DateTime]::MinValue -and $when -ge $cutoff) { $list += $e }
    }
    return @($list)
}

function Get-OrchManagerBudgetUsage {
    param([string] $Root)
    $budget = Get-OrchManagerBudget $Root
    $ticks = @(Get-OrchManagerRecentEvents $Root 'manager.tick' 1).Count
    $starts = @(Get-OrchManagerRecentEvents $Root 'fleet.started' 1).Count
    $reviews = @(Get-OrchManagerRecentEvents $Root 'review.done' 24)
    $delivered = @(Get-OrchManagerRecentEvents $Root 'mail.delivered' 24)
    $resumes = @{}
    foreach ($e in @($reviews)) {
        $area = ''
        if (Test-OrchProp $e 'area') { $area = [string]$e.area }
        if ([string]::IsNullOrWhiteSpace($area)) { continue }
        if (-not $resumes.ContainsKey($area)) { $resumes[$area] = 0 }
        $resumes[$area] = [int]$resumes[$area] + 1
    }
    foreach ($e in @($delivered)) {
        $area = ''
        if (Test-OrchProp $e 'to') { $area = [string]$e.to }
        if ([string]::IsNullOrWhiteSpace($area)) { continue }
        if (-not $resumes.ContainsKey($area)) { $resumes[$area] = 0 }
        $resumes[$area] = [int]$resumes[$area] + 1
    }
    return [pscustomobject]@{
        budget = $budget; ticksThisHour = $ticks; startsThisHour = $starts; reviewsByArea = $resumes
    }
}

function Test-OrchManagerTickBudget {
    param([string] $Root)
    $usage = Get-OrchManagerBudgetUsage $Root
    if ($usage.ticksThisHour -ge [int]$usage.budget.maxManagerTicksPerHour) {
        return [pscustomobject]@{ ok = $false; reason = "manager budget: $($usage.ticksThisHour) ticks this hour >= $($usage.budget.maxManagerTicksPerHour)" }
    }
    return [pscustomobject]@{ ok = $true; reason = '' }
}

function Test-OrchManagerWorkerBudget {
    param([string] $Root)
    $usage = Get-OrchManagerBudgetUsage $Root
    $remaining = [int]$usage.budget.maxWorkerStartsPerHour - [int]$usage.startsThisHour
    if ($remaining -lt 0) { $remaining = 0 }
    return [pscustomobject]@{
        ok = ($remaining -gt 0); remaining = $remaining
        reason = "manager budget: max $($usage.budget.maxWorkerStartsPerHour) worker starts per hour reached"
    }
}

function Test-OrchManagerResumeBudget {
    param([string] $Root, [string] $Area)
    $usage = Get-OrchManagerBudgetUsage $Root
    $used = 0
    if ($usage.reviewsByArea.ContainsKey($Area)) { $used = [int]$usage.reviewsByArea[$Area] }
    if ($used -ge [int]$usage.budget.maxResumesPerAreaPerDay) {
        return [pscustomobject]@{
            ok = $false; used = $used
            reason = "manager budget: $Area has $used reviews/resumes in 24 h >= $($usage.budget.maxResumesPerAreaPerDay)"
        }
    }
    return [pscustomobject]@{ ok = $true; used = $used; reason = '' }
}

# Caller may hold the OrchStore lock (fleet tick), so this appends without taking it.
function Add-OrchManagerDecisionLocked {
    param([string] $Root, [string] $Id, [string] $Question, [string] $Actor = 'manager')
    $store = Read-OrchStore $Root
    if ($store.Health -ne 'ok') { return $false }
    $events = @($store.Events)
    foreach ($d in @(ConvertTo-OrchState -Events $events -Health 'ok').decisions) {
        if ([string]$d.id -ceq $Id -and [string]$d.state -eq 'open') { return $false }
    }
    $seq = 1
    if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
    $event = [ordered]@{
        seq = $seq; utc = (Get-OrchUtc); actor = $Actor; cmd = 'decide.add'
        id = $Id; question = $Question; options = @()
    }
    Add-OrchEvent -Root $Root -Event $event
    $events += $event
    $state = ConvertTo-OrchState -Events $events -Health 'ok'
    Write-OrchDerived -Root $Root -State $state -Events $events -Health 'ok'
    return $true
}

function Add-OrchManagerBudgetDecision {
    param([string] $Root, [string] $Kind, [string] $Reason)
    $id = 'budget-' + $Kind
    $question = "Manager budget refused: $Reason. Raise the limit, or accept the pause?"
    $lock = Enter-OrchLock $Root
    try { return (Add-OrchManagerDecisionLocked $Root $id $question 'manager-budget') }
    finally { Exit-OrchLock $lock }
}
