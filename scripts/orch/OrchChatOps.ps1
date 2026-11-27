# OrchChatOps.ps1 - operational rail data, built during the background snapshot pass.
# No network, no payment, no process stop. Process identity uses the shared process-tree
# creation check; a reused PID is never called a running agent.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchBalanceView)) { . (Join-Path $PSScriptRoot 'OrchBalance.ps1') }
if (-not (Test-Path function:Get-OrchWeeklyLeftSummary)) { . (Join-Path $PSScriptRoot 'OrchWeeklyLeft.ps1') }
if (-not (Test-Path function:Get-OrchProcessTree)) { . (Join-Path $PSScriptRoot 'OrchProcessTree.ps1') }
if (-not (Test-Path function:Get-OrchChatValue)) { . (Join-Path $PSScriptRoot 'OrchChatTree.ps1') }
if (-not (Test-Path function:Get-OrchAntigravityUsage) -and [IO.File]::Exists((Join-Path $PSScriptRoot 'OrchAntigravityUsage.ps1'))) {
    . (Join-Path $PSScriptRoot 'OrchAntigravityUsage.ps1')
}

function Get-OrchChatOpsProcessTable {
    param([string] $Root)
    if (Test-OrchUnderTestState $Root) {
        $path = $env:ORCH_TEST_CHAT_OPS_PROCESS_TABLE
        if (-not [string]::IsNullOrWhiteSpace($path) -and [IO.File]::Exists($path)) {
            try { return @(ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop) }
            catch { return @() }
        }
        # Test-state never falls back to the host process table.
        return @()
    }
    return @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)
}

# Verified only when the recorded WMI creation identity matches exactly and the command
# line contains the expected task/run path. A lower bound alone is only a cleanup guard:
# a later process with a reused PID and the same generic provider marker does not match.
function Test-OrchChatRecordedProcess {
    param([int] $ProcId, [string] $StartedLowerUtc, [string] $ProcessCreationUtc,
        [string] $ProcessStartTicks, [string] $ExpectedPath, [string] $Marker,
        [object[]] $ProcessTable, [bool] $TableBound)
    $result = [pscustomobject]@{
        alive = $false; verified = $false; processName = ''; commandLine = ''
        creationUtc = ''; creationMatches = $false; pathMatches = $false
    }
    if ($ProcId -le 0) { return $result }
    $root = $null
    if ($TableBound) {
        $flat = @()
        foreach ($entry in @($ProcessTable)) {
            if ($entry -is [System.Array]) { foreach ($q in $entry) { $flat += ,$q } } else { $flat += ,$entry }
        }
        foreach ($p in @($flat)) {
            if ([int]$p.ProcessId -eq $ProcId) { $root = $p; break }
        }
    } else {
        try { $root = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcId" -ErrorAction SilentlyContinue } catch { $root = $null }
    }
    if ($null -eq $root) { return $result }
    $result.alive = $true
    if ($null -ne $root.PSObject.Properties['Name']) { $result.processName = [string]$root.Name }
    if ($null -ne $root.PSObject.Properties['CommandLine']) { $result.commandLine = [string]$root.CommandLine }
    $creation = $null
    if ($null -ne $root.PSObject.Properties['CreationDate']) { $creation = ConvertTo-OrchProcessTreeTime $root.CreationDate }
    if ($null -ne $creation) {
        $result.creationUtc = $creation.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ', [Globalization.CultureInfo]::InvariantCulture)
    }
    $ticksMatch = $false
    if ([string]::IsNullOrWhiteSpace($result.creationUtc) -and -not $TableBound -and
        -not [string]::IsNullOrWhiteSpace($ProcessStartTicks)) {
        try {
            $live = Get-Process -Id $ProcId -ErrorAction Stop
            $ticksMatch = ($live.StartTime.ToUniversalTime().Ticks.ToString() -eq [string]$ProcessStartTicks)
        } catch { $ticksMatch = $false }
    }
    if ([string]::IsNullOrWhiteSpace($ProcessCreationUtc) -and [string]::IsNullOrWhiteSpace($ProcessStartTicks)) {
        return $result
    }
    if ([string]::IsNullOrWhiteSpace($ProcessCreationUtc) -and -not [string]::IsNullOrWhiteSpace($ProcessStartTicks)) {
        $result.creationMatches = $ticksMatch
    } else {
        $expectedCreation = ConvertTo-OrchWeeklyUtc $ProcessCreationUtc
        if ($expectedCreation -ne [DateTime]::MinValue -and $null -ne $creation) {
            $expectedText = $expectedCreation.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ', [Globalization.CultureInfo]::InvariantCulture)
            $result.creationMatches = ($expectedText -eq [string]$result.creationUtc)
        }
    }
    $result.pathMatches = (-not [string]::IsNullOrWhiteSpace($ExpectedPath) -and
        $result.commandLine.IndexOf($ExpectedPath, [StringComparison]::OrdinalIgnoreCase) -ge 0)
    $markerMatches = [string]::IsNullOrWhiteSpace($Marker) -or
        ($result.commandLine.IndexOf($Marker, [StringComparison]::OrdinalIgnoreCase) -ge 0)
    $result.verified = ([bool]$result.creationMatches -and [bool]$result.pathMatches -and [bool]$markerMatches)
    return $result
}

function Get-OrchChatProcessCreationIdentity {
    param([int] $ProcId, [string] $Root = '', [object[]] $ProcessTable = @(), [bool] $TableBound = $false)
    if ($ProcId -le 0) { return [pscustomobject]@{ creationUtc = ''; commandLine = '' } }
    $root = $null
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        if ($TableBound) {
            foreach ($entry in @($ProcessTable)) {
                if ($entry -is [System.Array]) {
                    foreach ($q in $entry) { if ([int]$q.ProcessId -eq $ProcId) { $root = $q; break } }
                } elseif ([int]$entry.ProcessId -eq $ProcId) { $root = $entry; break }
            }
        } else {
            try { $root = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcId" -ErrorAction SilentlyContinue } catch { $root = $null }
        }
        if ($null -ne $root) { break }
        Start-Sleep -Milliseconds 50
    }
    $creationUtc = ''
    $commandLine = ''
    $startTicks = ''
    try {
        $live = Get-Process -Id $ProcId -ErrorAction Stop
        $startTicks = $live.StartTime.ToUniversalTime().Ticks.ToString()
    } catch { $startTicks = '' }
    if ($null -ne $root) {
        if ($null -ne $root.PSObject.Properties['CreationDate']) {
            $creation = ConvertTo-OrchProcessTreeTime $root.CreationDate
            if ($null -ne $creation) {
                $creationUtc = $creation.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.ffffffZ', [Globalization.CultureInfo]::InvariantCulture)
            }
        }
        if ($null -ne $root.PSObject.Properties['CommandLine']) { $commandLine = [string]$root.CommandLine }
    }
    return [pscustomobject]@{ creationUtc = $creationUtc; commandLine = $commandLine; startTicks = $startTicks }
}

function Get-OrchChatBlenderCount {
    param([string] $Root)
    if (Test-OrchUnderTestState $Root) {
        $seam = $env:ORCH_TEST_BLENDER_COUNT
        $n = 0
        if ($null -ne $seam -and [int]::TryParse([string]$seam, [ref]$n) -and $n -ge 0) { return $n }
        return 0
    }
    try { return @(Get-Process -Name 'Blender' -ErrorAction SilentlyContinue).Count } catch { return 0 }
}

function Get-OrchChatOpsSlot {
    param($State)
    $holder = $null
    $next = $null
    if ($null -ne $State) {
        $holderId = [string]$State.holder
        $holderBooking = [string]$State.holderBooking
        if (-not [string]::IsNullOrWhiteSpace($holderId)) {
            $b = $null
            foreach ($candidate in @($State.bookings)) {
                if ([string]$candidate.id -ceq $holderBooking) { $b = $candidate; break }
            }
            $holder = [ordered]@{
                owner = $holderId; id = $holderBooking
                kind = $(if ($null -ne $b) { [string]$b.kind } else { '' })
                booking = $(if ($null -ne $b) { [string]$b.booking } else { '' })
                since = $(if ($null -ne $b) { [string]$b.goUtc } else { '' })
            }
        }
        # Queue order is the stored booking order; no time is invented for the next slot.
        foreach ($candidate in @($State.bookings)) {
            if ([string]$candidate.state -eq 'booked' -and [string]$candidate.id -ne $holderBooking) {
                $next = [ordered]@{
                    owner = [string]$candidate.owner; id = [string]$candidate.id
                    kind = [string]$candidate.kind; booking = [string]$candidate.booking
                }
                break
            }
        }
    }
    return [ordered]@{ holder = $holder; next = $next }
}

function Get-OrchChatOpsBalance {
    param([string] $Root)
    $b = Get-OrchBalanceView $Root
    return [ordered]@{
        available = [bool]$b.available; ok = [bool]$b.ok; status = [string]$b.status
        toppedUp = $b.toppedUp; total = $b.total; currency = [string]$b.currency
        utc = [string]$b.utc; ageSeconds = $b.ageSeconds; stale = [bool]$b.stale; error = [string]$b.error
    }
}

function ConvertTo-OrchChatOpsUtc {
    param([string] $Stamp)
    if ([string]::IsNullOrWhiteSpace($Stamp)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse($Stamp, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

# Cached Ollama status plus the autostart record. No network and no process launch:
# this runs while the Info rail snapshot is built.
function Get-OrchChatOpsOllama {
    param([string] $Root, [DateTime] $NowUtc = ([DateTime]::UtcNow))
    $entry = [ordered]@{
        label = 'Ollama'; state = 'unknown'; value = 'unknown'; stale = $false
        checkedUtc = ''; model = ''; busy = 0; slots = 0; reason = ''; title = 'Ollama local'
    }
    $now = $NowUtc.ToUniversalTime()
    $statusWhen = [DateTime]::MinValue
    $statusAvailable = $false
    $statusOk = $false
    $model = ''
    $busy = 0
    $slots = 0
    $errorText = ''
    try {
        $statusPath = Join-Path (Join-Path $Root 'usage') 'ollama-status.json'
        if ([IO.File]::Exists($statusPath)) {
            $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($statusPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
            if ($null -ne $raw) {
                $statusAvailable = $true
                $statusOk = [bool](Get-OrchChatValue $raw 'ok' $false)
                $statusWhen = ConvertTo-OrchChatOpsUtc ([string](Get-OrchChatValue $raw 'checkedUtc' ''))
                $errorText = [string](Get-OrchChatValue $raw 'error' '')
                $model = [string](Get-OrchChatValue $raw 'loadedModel' '')
                $backends = @(Get-OrchChatValue $raw 'backends' @())
                $backend = $null
                foreach ($b in $backends) {
                    if ([string](Get-OrchChatValue $b 'name' '') -ieq 'rx6600') { $backend = $b; break }
                }
                if ($null -eq $backend -and $backends.Count -gt 0) { $backend = $backends[0] }
                if ($null -ne $backend) {
                    $slots = [int](Get-OrchChatValue $backend 'slots' 0)
                    $busy = [int](Get-OrchChatValue $backend 'busy' 0)
                    if ([string]::IsNullOrWhiteSpace($model)) { $model = [string](Get-OrchChatValue $backend 'loadedModel' '') }
                    if (-not $statusOk) { $statusOk = [bool](Get-OrchChatValue $backend 'ok' $false) }
                    if ([string]::IsNullOrWhiteSpace($errorText)) { $errorText = [string](Get-OrchChatValue $backend 'error' '') }
                }
            }
        }
    } catch { }

    $auto = $null
    $autoWhen = [DateTime]::MinValue
    $autoState = ''
    try {
        $autoPath = Join-Path (Join-Path $Root 'usage') 'ollama-autostart.json'
        if ([IO.File]::Exists($autoPath)) {
            $auto = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($autoPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
            if ($null -ne $auto) {
                $autoWhen = ConvertTo-OrchChatOpsUtc ([string](Get-OrchChatValue $auto 'lastAttemptUtc' ''))
                $autoState = [string](Get-OrchChatValue $auto 'state' '')
            }
        }
    } catch { }
    $autoRecent = ($null -ne $auto -and $autoWhen -ne [DateTime]::MinValue -and
        ($now - $autoWhen).TotalSeconds -le [double]120 -and
        $autoState -in @('launched', 'starting', 'backoff'))

    $state = 'unknown'
    $value = 'unknown'
    $checkedWhen = [DateTime]::MinValue
    $reason = ''
    if ($statusAvailable) {
        $checkedWhen = $statusWhen
        if ($statusOk) {
            $state = 'running'
            if (-not [string]::IsNullOrWhiteSpace($model)) {
                $value = 'running · ' + $model
            } elseif ($busy -gt 0 -and $slots -gt 0) {
                $value = 'running · ' + [string]$busy + '/' + [string]$slots + ' busy'
            } else {
                $value = 'running · idle'
            }
        } else {
            $state = 'down'
            $value = 'down'
            $reason = $errorText
        }
    }
    if ($autoRecent -and $state -ne 'running') {
        $state = 'starting'
        $value = 'starting'
        $reason = 'autostart ' + $autoState
        if ($autoWhen -gt $checkedWhen) { $checkedWhen = $autoWhen }
    }

    $stale = $false
    if ($checkedWhen -ne [DateTime]::MinValue) {
        $stale = (($now - $checkedWhen).TotalSeconds -gt [double]120)
    }
    $checkedUtc = ''
    if ($checkedWhen -ne [DateTime]::MinValue) {
        $checkedUtc = $checkedWhen.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
    }
    $titleParts = @('Ollama local')
    if (-not [string]::IsNullOrWhiteSpace($checkedUtc)) { $titleParts += 'checked=' + $checkedUtc }
    $titleParts += 'state=' + $state
    if (-not [string]::IsNullOrWhiteSpace($model)) { $titleParts += 'model=' + $model }
    if ($slots -gt 0) { $titleParts += 'slots=' + [string]$busy + '/' + [string]$slots }
    if ($stale) { $titleParts += 'stale' }
    if (-not [string]::IsNullOrWhiteSpace($reason)) { $titleParts += 'reason=' + $reason }

    $entry.label = 'Ollama'
    $entry.state = $state
    $entry.value = $value
    $entry.stale = [bool]$stale
    $entry.checkedUtc = $checkedUtc
    $entry.model = $model
    $entry.busy = [int]$busy
    $entry.slots = [int]$slots
    $entry.reason = $reason
    $entry.title = ($titleParts -join ' · ')
    return $entry
}

function Get-OrchChatOpsAgents {
    param([string] $Root, $Rows)
    $agents = @()
    foreach ($row in @($Rows)) {
        if ($null -eq $row) { continue }
        $name = [string](Get-OrchChatValue $row 'name' '')
        $provider = [string](Get-OrchChatValue $row 'carrier' '')
        if ($provider -notin @('codex', 'deepseek', 'claude', 'antigravity')) { $provider = [string](Get-OrchChatValue $row 'driver' '') }
        if ($provider -notin @('codex', 'deepseek', 'claude', 'antigravity')) { continue }
        $verified = [bool](Get-OrchChatValue $row 'verifiedRunning' $false)
        $state = [string](Get-OrchChatValue $row 'state' '')
        if ($verified -and $state -eq 'running') {
            $task = [string](Get-OrchChatValue $row 'title' '')
            if ([string]::IsNullOrWhiteSpace($task)) { $task = $name }
            $agents += [ordered]@{
                kind = 'bridge'; provider = $provider; name = $name; task = $task
                startedUtc = [string](Get-OrchChatValue $row 'lastActivityUtc' ''); pid = 0
                status = 'running'; verified = $true
            }
            continue
        }
        if ($state -eq 'activity') {
            $agents += [ordered]@{
                kind = 'activity'; provider = $provider; name = $name
                task = $(if ((Get-OrchChatValue $row 'title' '')) { [string](Get-OrchChatValue $row 'title' '') } else { $name })
                startedUtc = [string](Get-OrchChatValue $row 'lastActivityUtc' ''); pid = 0
                status = 'working (activity)'; verified = $false
            }
        }
    }
    return @($agents)
}

function Get-OrchChatOps {
    param([string] $Root, [string] $Mode, $State = $null, $Rows = @(), [DateTime] $NowUtc = ([DateTime]::UtcNow))
    $statusRows = @($Rows)
    $needsResolve = $false
    foreach ($row in $statusRows) {
        if ($null -eq $row) { continue }
        if (-not (Test-OrchProp $row 'statusSource')) { $needsResolve = $true; break }
    }
    if ($needsResolve) {
        if (-not (Test-Path function:Resolve-OrchChatRows)) { . (Join-Path $PSScriptRoot 'OrchChatStatus.ps1') }
        $statusRows = @(Resolve-OrchChatRows -Root $Root -Rows $statusRows -Context (Get-OrchChatStatusContext -Root $Root -NowUtc $NowUtc))
    }
    $weekly = Get-OrchWeeklyLeftSummary -Root $Root -NowUtc $NowUtc
    $agyOps = [ordered]@{ available = $false; value = 'unknown'; title = 'Antigravity local telemetry unavailable' }
    if (Test-Path function:Get-OrchAntigravityUsage) {
        try {
            $au = Get-OrchAntigravityUsage -Root $Root
            $valText = Format-OrchAntigravityChipValue $au
            $mName = if (-not [string]::IsNullOrWhiteSpace([string]$au.cliModel)) { [string]$au.cliModel } else { 'default' }
            $agyTitle = if (Test-Path function:Format-OrchAntigravityChipTitle) { Format-OrchAntigravityChipTitle $au } else { 'Antigravity local telemetry' }
            $agyLevel = if (Test-Path function:Format-OrchAntigravityQuotaLevel) { Format-OrchAntigravityQuotaLevel $au } else { '' }
            $agyOps = [ordered]@{ available = [bool]$au.available; value = $valText; title = $agyTitle; quotaLevel = $agyLevel; cliModel = $mName; useG1Credits = [bool]$au.useG1Credits }
        } catch { }
    }
    return [ordered]@{
        generatedUtc = (Format-OrchWeeklyUtc $NowUtc)
        unity = (Get-OrchChatOpsSlot $State)
        blender = [ordered]@{ count = (Get-OrchChatBlenderCount $Root); basis = 'desktop process activity' }
        ollama = (Get-OrchChatOpsOllama -Root $Root -NowUtc $NowUtc)
        balance = (Get-OrchChatOpsBalance $Root)
        antigravity = $agyOps
        weekly = $weekly
        agents = @(Get-OrchChatOpsAgents -Root $Root -Rows $statusRows)
        mode = $Mode
    }
}
