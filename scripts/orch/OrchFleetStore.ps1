# OrchFleetStore.ps1 - the durable fleet job state, config and read-side summary.
# Windows PowerShell 5.1 only. Mutations happen while the caller holds the OrchStore lock.

if (-not (Get-Command ConvertTo-OrchPathKey -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1') }
if (-not (Get-Command Read-OrchOwners -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchOwners.ps1') }

function Get-OrchFleetDir {
    param([string] $Root)
    return (Join-Path $Root 'fleet')
}

function Get-OrchFleetStatePath {
    param([string] $Root)
    return (Join-Path (Get-OrchFleetDir $Root) 'state.json')
}

function New-OrchFleetState {
    return [ordered]@{ version = 1; nextId = 1; jobs = @() }
}

function Read-OrchFleetState {
    param([string] $Root)
    $path = Get-OrchFleetStatePath $Root
    if (-not [IO.File]::Exists($path)) { return (New-OrchFleetState) }
    try { $state = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop }
    catch { Throw-Orch 5 "fleet: state.json is invalid: $($_.Exception.Message)" }
    if ($null -eq $state) { return (New-OrchFleetState) }
    if ($null -eq $state.PSObject.Properties['jobs']) { $state | Add-Member -NotePropertyName jobs -NotePropertyValue @() -Force }
    if ($null -eq $state.PSObject.Properties['nextId']) { $state | Add-Member -NotePropertyName nextId -NotePropertyValue 1 -Force }
    $state.jobs = @($state.jobs)
    return $state
}

function Write-OrchFleetState {
    param([string] $Root, $State)
    $dir = Get-OrchFleetDir $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Write-OrchTextAtomic -Path (Get-OrchFleetStatePath $Root) -Text ((ConvertTo-Json -InputObject $State -Depth 12) + "`n")
}

function Get-OrchFleetJobs {
    param($State)
    if ($null -eq $State) { return @() }
    return @($State.jobs)
}

function Find-OrchFleetJob {
    param($State, [string] $Id)
    foreach ($j in @(Get-OrchFleetJobs $State)) { if ([string]$j.id -eq $Id) { return $j } }
    return $null
}

function Test-OrchFleetJobAlive {
    param($Job)
    if ($null -eq $Job -or [string]$Job.state -ne 'running') { return $false }
    return (Test-OrchPidAlive ([int]$Job.pid))
}

function Find-OrchFleetRunDir {
    param($Job)
    if ($null -eq $Job) { return '' }
    $known = [string]$Job.runDir
    if (-not [string]::IsNullOrWhiteSpace($known) -and [IO.Directory]::Exists($known)) { return $known }
    $lab = [string]$Job.labRoot
    $procId = [int]$Job.pid
    if ([string]::IsNullOrWhiteSpace($lab) -or $procId -le 0) { return '' }
    $bridge = Join-Path $lab 'artifacts\agent-bridge'
    if (-not [IO.Directory]::Exists($bridge)) { return '' }
    $found = @(Get-ChildItem -LiteralPath $bridge -Directory -Filter "*-$procId" -ErrorAction SilentlyContinue | Sort-Object Name -Descending)
    if ($found.Count -eq 0) { return '' }
    return $found[0].FullName
}

function Add-OrchFleetEventRaw {
    param([string] $Root, [string] $Command, $Fields)
    $store = Read-OrchStore $Root
    if ($store.Health -ne 'ok') { Throw-Orch 5 "store=$($store.Health): fleet writes refused" }
    $events = @($store.Events)
    $seq = 1
    if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
    $event = [ordered]@{ seq = $seq; utc = (Get-OrchUtc); actor = 'fleet'; cmd = $Command }
    if ($null -ne $Fields) { foreach ($k in $Fields.Keys) { $event[$k] = $Fields[$k] } }
    Add-OrchEvent -Root $Root -Event $event
    return $event
}

function Sync-OrchFleetDerived {
    param([string] $Root)
    $store = Read-OrchStore $Root
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    Write-OrchDerived -Root $Root -State $state -Events $store.Events -Health $store.Health -HealthDetail $store.Error
}

function Get-OrchFleetDeps {
    param([string] $Root)
    $map = [ordered]@{}
    $path = Join-Path $Root 'deps.json'
    if (-not [IO.File]::Exists($path)) { return $map }
    try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop }
    catch { Throw-Orch 5 "fleet: deps.json is invalid: $($_.Exception.Message)" }
    if ($null -eq $raw) { return $map }
    foreach ($p in $raw.PSObject.Properties) {
        $areas = @()
        $paths = @()
        if ($p.Value -is [array]) {
            foreach ($item in @($p.Value)) {
                $text = [string]$item
                if ($text -match '[/\\*?]') { $paths += $text } else { $areas += $text }
            }
        }
        elseif ($p.Value -is [string]) { $areas = @([string]$p.Value) }
        elseif ($null -ne $p.Value) {
            if ($null -ne $p.Value.PSObject.Properties['areas']) { $areas = @($p.Value.areas | ForEach-Object { [string]$_ }) }
            if ($null -ne $p.Value.PSObject.Properties['paths']) { $paths = @($p.Value.paths | ForEach-Object { [string]$_ }) }
        }
        $map[[string]$p.Name] = [pscustomobject]@{ areas = @($areas); paths = @($paths) }
    }
    return $map
}

function Get-OrchFleetDependents {
    param([string] $Root, [string] $Area, [string[]] $Paths = @())
    $deps = Get-OrchFleetDeps $Root
    $list = @()
    foreach ($name in @($deps.Keys)) {
        $dep = $deps[$name]
        if (@($dep.areas) -contains $Area) { $list += [string]$name; continue }
        foreach ($g in @($dep.paths)) {
            foreach ($p in @($Paths)) { if (Test-OrchGlobMatch $g $p) { $list += [string]$name; break } }
            if (@($list) -contains [string]$name) { break }
        }
    }
    return @($list | Sort-Object -Unique)
}

function Resolve-OrchFleetLabPath {
    param([string] $Root, $Job)
    if ($null -eq $Job) { return '' }
    $area = [string]$Job.area
    $known = [string]$Job.labRoot
    if (-not [string]::IsNullOrWhiteSpace($known) -and [IO.Directory]::Exists($known)) { return $known }
    $fleet = [string]$Job.fleetRoot
    if (-not [string]::IsNullOrWhiteSpace($fleet)) {
        $p = Join-Path $fleet $area
        if ([IO.Directory]::Exists($p)) { return $p }
    }
    $path = Join-Path $Root 'fleet\labs.json'
    if ([IO.File]::Exists($path)) {
        try {
            $map = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop
            if ($null -ne $map.PSObject.Properties[$area]) {
                $p = [string]$map.$area.lab
                if (-not [string]::IsNullOrWhiteSpace($p) -and [IO.Directory]::Exists($p)) { return $p }
            }
        } catch { }
    }
    $fallback = Join-Path (Get-OrchFleetRoot $null) $area
    if ([IO.Directory]::Exists($fallback)) { return $fallback }
    return ''
}

function Get-OrchFleetRunMap {
    param([string] $Root)
    $map = @{}
    try {
        $owners = Read-OrchOwners $Root
        foreach ($j in @(Get-OrchFleetJobs (Read-OrchFleetState $Root))) {
            if ([int]$j.pid -le 0) { continue }
            $globs = @()
            if ($owners.Contains([string]$j.area)) { $globs = @($owners[[string]$j.area]) }
            $map[[int]$j.pid] = [pscustomobject]@{
                id = [string]$j.id; area = [string]$j.area; lab = [string]$j.labRoot
                ownedGlobs = @($globs).Count; globs = @($globs); taskFile = [string]$j.taskFile
            }
        }
    } catch { }
    return $map
}

function Get-OrchFleetSummary {
    param([string] $Root)
    $config = Read-OrchFleetConfig $Root
    $state = Read-OrchFleetState $Root
    $jobs = @(Get-OrchFleetJobs $state)
    $queued = @($jobs | Where-Object { [string]$_.state -eq 'queued' })
    $running = @($jobs | Where-Object { [string]$_.state -eq 'running' })
    $booking = @($jobs | Where-Object { [string]$_.state -eq 'booking' })
    $refused = @($jobs | Where-Object { [string]$_.state -eq 'refused' -or -not [string]::IsNullOrWhiteSpace([string]$_.lastRefusedReason) })
    $latest = ''
    $latestUtc = ''
    foreach ($j in $refused) {
        $when = [string]$j.refusedUtc
        if ($when -ge $latestUtc) { $latestUtc = $when; $latest = [string]$j.lastRefusedReason }
    }
    return [ordered]@{
        queued = $queued.Count; running = $running.Count; booking = $booking.Count
        refused = $refused.Count; latestReason = $latest
        limits = [ordered]@{
            maxWorkers = [int]$config.maxWorkers; maxHeavy = [int]$config.maxHeavy
            minFreeGB = [int]$config.minFreeGB; maxCpuPct = [int]$config.maxCpuPct
        }
    }
}

function Get-OrchFleetAreaDigestPath {
    param([string] $Root, [string] $Area)
    return (Join-Path (Join-Path $Root 'areas') ($Area + '.md'))
}
