# OrchControlDigest.ps1 - Phase 4 Token-Efficient Multi-Agent Context Bus.
# Builds deterministic <= 400-token structured evidence packets for seeds, simulations,
# buildings, and CLI regressions, and auto-routes them to the cheapest capable agent.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchControlWorldData)) { . (Join-Path $PSScriptRoot 'OrchControlSeeds.ps1') }
if (-not (Test-Path function:Get-OrchControlSimsData)) { . (Join-Path $PSScriptRoot 'OrchControlSims.ps1') }
if (-not (Test-Path function:Get-OrchControlDiagData)) { . (Join-Path $PSScriptRoot 'OrchControlDiag.ps1') }
if (-not (Test-Path function:Write-OrchDispatchRequest)) { . (Join-Path $PSScriptRoot 'OrchServeDispatch.ps1') }

function Get-OrchControlDigestHistoryPath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'control') 'digest-history.jsonl')
}

function Read-OrchControlDigestHistory {
    param([string] $Root, [int] $Limit = 20)
    $path = Get-OrchControlDigestHistoryPath $Root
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

function Resolve-OrchControlDigestRoute {
    param([string] $Kind, [string] $RequestedAgent = 'auto')
    $req = ([string]$RequestedAgent).Trim().ToLowerInvariant()
    if ([string]::IsNullOrWhiteSpace($req)) { $req = 'auto' }
    $allowed = @('auto', 'local', 'deepseek', 'claude', 'antigravity-flash-medium', 'antigravity-hydrogen-high', 'antigravity-neon-xhigh')
    if ($req -cnotin $allowed) { Throw-Orch 3 ('control-send-digest: unsupported target "' + $RequestedAgent + '"') }
    if ($req -ne 'auto') {
        $dispatchAgent = if ($req -eq 'claude' -or $req -like 'antigravity-*') { 'claude' } else { 'deepseek' }
        return [pscustomobject]@{ target = $req; dispatchAgent = $dispatchAgent; reason = 'user override' }
    }
    switch ($Kind) {
        'cli-slowdown'   { return [pscustomobject]@{ target = 'deepseek'; dispatchAgent = 'deepseek'; reason = 'auto: mechanical CLI/triage tier (low cost)' } }
        'sim-failure'    { return [pscustomobject]@{ target = 'deepseek'; dispatchAgent = 'deepseek'; reason = 'auto: isolated offline sim fix tier (low cost)' } }
        'building-check' { return [pscustomobject]@{ target = 'antigravity-flash-medium'; dispatchAgent = 'deepseek'; reason = 'auto: 2D geometry/visual check (Flash Medium)' } }
        'world-seed'     { return [pscustomobject]@{ target = 'antigravity-hydrogen-high'; dispatchAgent = 'claude'; reason = 'auto: multi-stage world pipeline fix (Hydrogen High)' } }
        default          { return [pscustomobject]@{ target = 'deepseek'; dispatchAgent = 'deepseek'; reason = 'auto: default low-cost triage' } }
    }
}

function Get-OrchControlTopErrorLines {
    param([string] $LogPath, [int] $MaxLines = 5)
    if ([string]::IsNullOrWhiteSpace($LogPath) -or -not [IO.File]::Exists($LogPath)) { return @() }
    try {
        $tail = @([IO.File]::ReadAllLines($LogPath, [Text.Encoding]::UTF8) | Select-Object -Last 80)
        $sigs = @($tail | Where-Object { $_ -match '(?i)fail|error|exception|assert|mismatch' } | Select-Object -Unique | Select-Object -First $MaxLines |
            ForEach-Object { $s = $_.Trim(); if ($s.Length -gt 120) { $s.Substring(0, 120) } else { $s } })
        return @($sigs)
    } catch { return @() }
}

function New-OrchControlDigestPacket {
    param([string] $Root, [string] $Kind, [string] $TargetId = '', [string] $ProjectRoot = '')
    $packet = [ordered]@{
        schema = 'orch.control.digest/2'; utc = [DateTime]::UtcNow.ToString('o')
        kind = $Kind; targetId = $TargetId
        metrics = [ordered]@{}; topSignals = @(); ownerHints = @(); reproCmd = ''
    }
    if ($Kind -eq 'world-seed') {
        $w = Get-OrchControlWorldData -Root $Root -ProjectRoot $ProjectRoot
        $sel = if ($TargetId) { @($w.seeds | Where-Object { [string]$_.id -ceq $TargetId })[0] } else { $null }
        if ($null -eq $sel -and @($w.seeds).Count -gt 0) { $sel = $w.seeds[0] }
        if ($null -ne $sel) {
            $packet.targetId = [string]$sel.id
            $top = @($sel.steps | Sort-Object ms -Descending | Select-Object -First 4 | ForEach-Object { [string]$_.name + '=' + [string]$_.ms + 'ms' })
            $packet.metrics = [ordered]@{ totalMs = [long]$sel.totalMs; validateClean = [bool]$sel.validateClean; topStages = $top; p3dMs = [long]$w.pipeline3d.totalMs; p3dStatus = [string]$w.pipeline3d.status }
            if (-not [string]::IsNullOrWhiteSpace([string]$sel.validate)) { $packet.topSignals = @([string]$sel.validate) }
        }
        $packet.ownerHints = @('docs/world-builder-pipeline.md', 'Assets/01_Game/02_World/CityPipeline/WorldBuilder/Core/WorldBuildStageRegistry.cs')
        $packet.reproCmd = 'powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-world\city-layout\Run-CityLayout.ps1 -SkipBuild'
    } elseif ($Kind -eq 'sim-failure') {
        $s = Get-OrchControlSimsData -Root $Root -ProjectRoot $ProjectRoot
        $sim = @($s.sims | Where-Object { [string]$_.id -ceq $TargetId })[0]
        if ($null -eq $sim) { Throw-Orch 3 ('control-send-digest: unknown simulation "' + $TargetId + '"') }
        $packet.metrics = [ordered]@{ status = [string]$sim.status; lastMs = [long]$sim.lastMs; deltaMs = $sim.deltaMs; category = [string]$sim.category }
        $packet.topSignals = @(Get-OrchControlTopErrorLines -LogPath ([string]$sim.logPath) -MaxLines 5)
        if ($packet.topSignals.Count -eq 0 -and -not [string]::IsNullOrWhiteSpace([string]$sim.lastNote)) { $packet.topSignals = @([string]$sim.lastNote) }
        $packet.ownerHints = @($sim.ownerHints)
        $packet.reproCmd = if ([string]$sim.kind -eq 'dotnet-test') { 'dotnet test ' + [string]$sim.entry + ' -c Release' } else { 'powershell -NoProfile -ExecutionPolicy Bypass -File ' + [string]$sim.entry }
    } elseif ($Kind -eq 'cli-slowdown') {
        $d = Get-OrchControlDiagData -Root $Root
        $row = @($d.commands.verbs | Where-Object { [string]$_.verb -ceq $TargetId })[0]
        if ($null -eq $row -and @($d.commands.regressions).Count -gt 0) { $row = $d.commands.regressions[0] }
        if ($null -eq $row -and @($d.commands.verbs).Count -gt 0) { $row = $d.commands.verbs[0] }
        if ($null -ne $row) {
            $packet.targetId = [string]$row.verb
            $packet.metrics = [ordered]@{ count = [int]$row.count; failRatePct = [double]$row.failRatePct; p50Ms = [long]$row.p50Ms; p95Ms = [long]$row.p95Ms; baselineP50Ms = [long]$row.baselineP50Ms; driftRatio = [double]$row.driftRatio }
            if (-not [string]::IsNullOrWhiteSpace([string]$row.reason)) { $packet.topSignals = @([string]$row.reason) }
        }
        $packet.ownerHints = @('scripts/orch/OrchUsageCliHistory.ps1', 'scripts/orch/OrchControlDiag.ps1')
        $packet.reproCmd = 'powershell -File scripts\orch.ps1 usage -Json'
    } elseif ($Kind -eq 'building-check') {
        $w = Get-OrchControlWorldData -Root $Root -ProjectRoot $ProjectRoot
        $b = @($w.buildings.items | Where-Object { [string]$_.id -ceq $TargetId })[0]
        if ($null -eq $b) { Throw-Orch 3 ('control-send-digest: unknown building "' + $TargetId + '"') }
        $packet.metrics = [ordered]@{ clean = [bool]$b.clean; overlaps = [int]$b.overlaps; shell = [int]$b.shell; roofs = [int]$b.roofs; partReuse = [int]$b.partReuse }
        $packet.ownerHints = @('tools/offline-world/building-gen-lab/README.md', ('artifacts/offline-world/building-library/layouts/' + $b.id + '.json'))
        $packet.reproCmd = 'dotnet test tools/offline-world/building-lab/tests/BuildingCore.Tests.csproj -c Release'
    } else {
        Throw-Orch 3 ('control-send-digest: unsupported kind "' + $Kind + '"')
    }
    return $packet
}

function Invoke-OrchServeControlSendDigestUnified {
    param($Body, [string] $Root, [string] $ProjectRoot = '')
    $kind = 'world-seed'
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['kind'] -and -not [string]::IsNullOrWhiteSpace([string]$Body.kind)) {
        $kind = ([string]$Body.kind).Trim().ToLowerInvariant()
    }
    $targetId = ''
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['targetId']) { $targetId = ([string]$Body.targetId).Trim() }
    elseif ($null -ne $Body -and $null -ne $Body.PSObject.Properties['seedId']) { $targetId = ([string]$Body.seedId).Trim() }
    $reqAgent = 'auto'
    if ($null -ne $Body -and $null -ne $Body.PSObject.Properties['agent'] -and -not [string]::IsNullOrWhiteSpace([string]$Body.agent)) {
        $reqAgent = ([string]$Body.agent).Trim().ToLowerInvariant()
    }
    $route = Resolve-OrchControlDigestRoute -Kind $kind -RequestedAgent $reqAgent
    $packet = New-OrchControlDigestPacket -Root $Root -Kind $kind -TargetId $targetId -ProjectRoot $ProjectRoot
    $packet['recommendedTarget'] = $route.target
    $packet['routeReason'] = $route.reason

    $evDir = Join-Path $Root 'evidence'
    if (-not [IO.Directory]::Exists($evDir)) { $null = [IO.Directory]::CreateDirectory($evDir) }
    $evId = 'digest-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + ([guid]::NewGuid().ToString('N').Substring(0, 6))
    $evPath = Join-Path $evDir ($evId + '.json')
    $json = ConvertTo-Json -InputObject $packet -Compress -Depth 6
    if ($json.Length -gt 1600) { $json = $json.Substring(0, 1597) + '...' }
    [IO.File]::WriteAllText($evPath, ($json + "`n"), (New-Object Text.UTF8Encoding($false)))

    $estTokens = [int][math]::Ceiling($json.Length / 4.0)
    $msg = ('[ControlDigest ' + $evId + ' -> ' + $route.target + '] ' + $json)
    $written = Write-OrchDispatchRequest -Root $Root -Agent $route.dispatchAgent -Text $msg -Actor 'user-dashboard'

    $histPath = Get-OrchControlDigestHistoryPath $Root
    $hDir = [IO.Path]::GetDirectoryName($histPath)
    if (-not [IO.Directory]::Exists($hDir)) { $null = [IO.Directory]::CreateDirectory($hDir) }
    $hRec = [ordered]@{
        utc = [DateTime]::UtcNow.ToString('o'); digestId = $evId; kind = $kind
        targetId = [string]$packet.targetId; routedTarget = $route.target
        dispatchAgent = $route.dispatchAgent; routeReason = $route.reason
        chars = $json.Length; estTokens = $estTokens; file = $evPath
    }
    [IO.File]::AppendAllText($histPath, ((ConvertTo-Json -InputObject $hRec -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))

    return [ordered]@{
        ok = $true; action = 'control-send-digest'; id = [string]$written.Id
        digestId = $evId; digestFile = $evPath; kind = $kind; targetId = [string]$packet.targetId
        routedTarget = $route.target; routeReason = $route.reason
        chars = $json.Length; estTokens = $estTokens
        message = ('Queued ' + $kind + ' digest (~' + $estTokens + ' tok) -> ' + $route.target)
    }
}
