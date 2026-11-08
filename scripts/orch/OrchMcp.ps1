# OrchMcp.ps1 - `orch mcp`: switch the IvanMurzak Unity MCP tool set for one booked slot.
# A flip is an editor call through the existing Invoke-UnityCommand gate; the desired/state/live
# files under <Root>\mcp are the only offline record. `status` and `sets` never call the editor.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchUtc)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Get-OrchLiveRepoRoot)) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
if (-not (Test-Path function:Write-OrchTextAtomic)) { . (Join-Path $PSScriptRoot 'OrchStoreWrite.ps1') }

$script:OrchMcpMinimal = @('ping', 'unity-tool-list', 'tool-set-enabled-state')

# terrain/navigation/particlesystem/lighting/physics/profiler are aliases of rql: those Unity
# packages ship RQL source providers, not their own MCP tools. There is deliberately no
# probuilder/inputsystem/timeline/splines set; those tools are manual-only, and only `all` reaches them.
$script:OrchMcpSets = [ordered]@{
    'minimal' = @('ping', 'unity-tool-list', 'tool-set-enabled-state')
    'rql' = @('rql-query', 'rql-mutate', 'rql-schema')
    'terrain' = @('rql-query', 'rql-mutate', 'rql-schema')
    'navigation' = @('rql-query', 'rql-mutate', 'rql-schema')
    'particlesystem' = @('rql-query', 'rql-mutate', 'rql-schema')
    'lighting' = @('rql-query', 'rql-mutate', 'rql-schema')
    'physics' = @('rql-query', 'rql-mutate', 'rql-schema')
    'profiler' = @('rql-query', 'rql-mutate', 'rql-schema')
    'animation' = @('animation-create', 'animation-get-data', 'animation-modify',
        'animator-create', 'animator-get-data', 'animator-modify')
    'scripts' = @('script-execute', 'script-read', 'script-update-or-create', 'script-delete')
    'screenshots' = @('screenshot-camera', 'screenshot-game-view', 'screenshot-scene-view', 'screenshot-isolated')
    'packages' = @('package-add', 'package-list', 'package-remove', 'package-search')
    'tests' = @('tests-run')
}
$script:OrchMcpSetOrder = @('minimal', 'rql', 'terrain', 'navigation', 'particlesystem', 'lighting',
    'physics', 'profiler', 'animation', 'scripts', 'screenshots', 'packages', 'tests', 'all')
$script:OrchMcpAliases = @('terrain', 'navigation', 'particlesystem', 'lighting', 'physics', 'profiler')

function Get-OrchMcpStateDir {
    param([string] $Root)
    return (Join-Path $Root 'mcp')
}

function Get-OrchMcpStatePath {
    param([string] $Root)
    return (Join-Path (Get-OrchMcpStateDir $Root) 'state.json')
}

function Get-OrchMcpDesiredPath {
    param([string] $Root)
    return (Join-Path (Get-OrchMcpStateDir $Root) 'desired.json')
}

function Get-OrchMcpLivePath {
    param([string] $Root)
    return (Join-Path (Get-OrchMcpStateDir $Root) 'live.json')
}

function New-OrchMcpStateDir {
    param([string] $Root)
    $dir = Get-OrchMcpStateDir $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    return $dir
}

function Read-OrchMcpJson {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return $null }
    $text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    if ([string]::IsNullOrWhiteSpace($text)) { return $null }
    return (ConvertFrom-Json -InputObject $text)
}

function Write-OrchMcpJson {
    param([string] $Path, $Value)
    $dir = Split-Path -Parent $Path
    if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    $text = ConvertTo-Json -InputObject $Value -Depth 8 -Compress
    Write-OrchTextAtomic -Path $Path -Text $text
}

function Get-OrchMcpState {
    param([string] $Root)
    $state = $null
    try { $state = Read-OrchMcpJson (Get-OrchMcpStatePath $Root) } catch { $state = $null }
    if ($null -eq $state) {
        return [pscustomobject]@{ present = $false; slot = ''; sets = @(); utc = ''; pendingReset = $false }
    }
    return [pscustomobject]@{
        present = $true; slot = [string]$state.slot; sets = @($state.sets)
        utc = [string]$state.utc; pendingReset = [bool]$state.pendingReset
    }
}

function ConvertTo-OrchMcpSetNames {
    param([string] $Value)
    $names = New-Object 'System.Collections.Generic.List[string]'
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($part in ([string]$Value -split ',')) {
        $name = ([string]$part).Trim().ToLowerInvariant()
        if ([string]::IsNullOrWhiteSpace($name)) { continue }
        if ($seen.Add($name)) { $names.Add($name) }
    }
    return @($names.ToArray())
}

function Get-OrchMcpKnownSets {
    return ($script:OrchMcpSetOrder -join ', ')
}

function Test-OrchMcpSetKnown {
    param([string] $Name)
    if ($Name -eq 'all') { return $true }
    return $script:OrchMcpSets.Contains([string]$Name)
}

# The union is minimal first, then each requested set. `all` carries no list: the editor enables
# every tool it has, so the union is empty and only the mode matters.
function Resolve-OrchMcpSetIds {
    param([string[]] $Names, [string] $Mode)
    $ids = New-Object 'System.Collections.Generic.List[string]'
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($id in $script:OrchMcpMinimal) { if ($seen.Add([string]$id)) { $ids.Add([string]$id) } }
    if ($Mode -eq 'all') { return @() }
    foreach ($name in @($Names)) {
        $key = ([string]$name).ToLowerInvariant()
        if (-not (Test-OrchMcpSetKnown $key)) {
            Throw-Orch 3 "unknown mcp set '$name'; known sets: $(Get-OrchMcpKnownSets)"
        }
        if ($key -eq 'all') { continue }
        foreach ($id in @($script:OrchMcpSets[$key])) {
            if ($seen.Add([string]$id)) { $ids.Add([string]$id) }
        }
    }
    return @($ids.ToArray())
}

function Get-OrchMcpHead {
    param([string] $Text, [int] $Max = 200)
    $flat = (([string]$Text -replace "`r?`n", ' ')).Trim()
    if ($flat.Length -le $Max) { return $flat }
    return $flat.Substring(0, $Max)
}

# run_script may print the returned string directly or wrap it in a JSON envelope. Accept both,
# but only a line that starts with MCP_OK / MCP_BLOCKED is a verdict.
function Get-OrchMcpResultLine {
    param([string] $Text)
    $trimmed = ([string]$Text).Trim()
    if ($trimmed.Length -gt 0 -and [int]$trimmed[0] -eq 0xFEFF) { $trimmed = $trimmed.Substring(1) }
    if ([string]::IsNullOrWhiteSpace($trimmed)) { return $null }
    $lines = @($trimmed -split "`r?`n")
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        $line = $lines[$i].Trim()
        if ($line.StartsWith('MCP_OK') -or $line.StartsWith('MCP_BLOCKED')) { return $line }
    }
    try {
        $doc = ConvertFrom-Json -InputObject $trimmed
        $value = $null
        if ($null -ne $doc.PSObject.Properties['result']) { $value = $doc.result }
        if ($null -ne $doc.PSObject.Properties['data'] -and $null -ne $doc.data -and
            $null -ne $doc.data.PSObject.Properties['result']) {
            $value = $doc.data.result
            if ($null -ne $value -and $null -ne $value.PSObject.Properties['result']) { $value = $value.result }
        }
        if ($value -isnot [string]) { return $null }
        foreach ($line in ([string]$value -split "`r?`n")) {
            $one = $line.Trim()
            if ($one.StartsWith('MCP_OK') -or $one.StartsWith('MCP_BLOCKED')) { return $one }
        }
    } catch { }
    return $null
}

# Invoke-UnityCommand writes the child's stdout straight to the console. Capture it in-process
# so the caller can read the MCP_OK verdict, then restore the real writer.
function Invoke-OrchMcpEditor {
    param([string[]] $UnityArgs, [string] $Root, [string] $Actor, [string] $Slot,
        [string] $UnityExe, [bool] $Explicit = $true)
    $tokens = @('-Slot', $Slot)
    if (-not [string]::IsNullOrWhiteSpace($UnityExe)) { $tokens += @('-UnityExe', $UnityExe) }
    $tokens += @('-UnityArgs')
    $tokens += @($UnityArgs)
    $writer = New-Object System.IO.StringWriter
    $original = [Console]::Out
    $exit = -1
    try {
        [Console]::SetOut($writer)
        $result = Invoke-UnityCommand -Tokens $tokens -Root $Root -Actor $Actor -Explicit $Explicit
        $exit = [int]$result.Data['exit']
    } finally {
        [Console]::SetOut($original)
    }
    return [pscustomobject]@{ ExitCode = $exit; Output = $writer.ToString() }
}

function New-OrchMcpUnityArgs {
    param([string] $Entry, [object[]] $Items)
    $repo = Get-OrchLiveRepoRoot
    $file = Join-Path $repo 'scripts\orch\recipes\unity\McpToolState.cs'
    $argsJson = ConvertTo-Json -InputObject @($Items) -Compress
    return @('command', 'run_script', '--project-path', $repo, '--file', $file,
        '--entry', $Entry, '--args', $argsJson)
}

function Invoke-OrchMcpApply {
    param([string] $Root, [string] $Actor, [string] $Slot, [string] $Mode,
        [string[]] $Enable, [string[]] $Sets, [string] $UnityExe, [bool] $Explicit = $true)
    $null = New-OrchMcpStateDir $Root
    $desiredPath = Get-OrchMcpDesiredPath $Root
    $livePath = Get-OrchMcpLivePath $Root
    $desired = [ordered]@{ mode = $Mode; enable = @($Enable); slot = $Slot; sets = @($Sets) }
    Write-OrchMcpJson $desiredPath $desired

    $unityArgs = New-OrchMcpUnityArgs 'McpToolState.Apply' @([string]$desiredPath, [string]$livePath)
    $call = Invoke-OrchMcpEditor -UnityArgs $unityArgs -Root $Root -Actor $Actor -Slot $Slot `
        -UnityExe $UnityExe -Explicit $Explicit
    if ($call.ExitCode -ne 0) {
        Throw-Orch $call.ExitCode "mcp apply failed: exit $($call.ExitCode) $(Get-OrchMcpHead $call.Output)"
    }
    $line = Get-OrchMcpResultLine $call.Output
    if ($null -eq $line) { Throw-Orch 1 'mcp apply failed: no MCP_OK result line' }
    if (-not $line.StartsWith('MCP_OK')) { Throw-Orch 1 "mcp apply failed: $line" }

    $state = [ordered]@{ slot = $Slot; sets = @($Sets); utc = (Get-OrchUtc); pendingReset = $false }
    Write-OrchMcpJson (Get-OrchMcpStatePath $Root) $state
    return [pscustomobject]@{ Line = $line; State = $state }
}

function Invoke-OrchMcpStatus {
    param([string] $Root)
    $state = Get-OrchMcpState $Root
    $live = $null
    try { $live = Read-OrchMcpJson (Get-OrchMcpLivePath $Root) } catch { $live = $null }
    $setsText = '(none)'
    if (@($state.sets).Count -gt 0) { $setsText = (@($state.sets) -join ',') }
    $slotText = '(none)'; if (-not [string]::IsNullOrWhiteSpace($state.slot)) { $slotText = $state.slot }
    $utcText = '(none)'; if (-not [string]::IsNullOrWhiteSpace($state.utc)) { $utcText = $state.utc }
    $pending = 'false'; if ($state.pendingReset) { $pending = 'true' }
    $lines = @("sets: $setsText", "slot: $slotText", "utc: $utcText", "pendingReset: $pending")
    if ($null -ne $live) {
        $lines += ('live: enabled {0} / total {1}  enabledTokens={2}  allTokens={3}  utc={4}' -f
            [int]$live.enabled, [int]$live.total, [int]$live.enabledTokens, [int]$live.allTokens, [string]$live.utc)
    } else {
        $lines += 'live: (none)'
    }
    $data = [ordered]@{
        slot = $state.slot; sets = @($state.sets); utc = $state.utc
        pendingReset = [bool]$state.pendingReset; live = $live
    }
    return (New-OrchOutput $lines $data)
}

function Invoke-OrchMcpSetsCommand {
    $lines = @('set  tools')
    foreach ($name in $script:OrchMcpSetOrder) {
        if ($name -eq 'all') {
            $lines += 'all  every tool the editor has (mode all)'
        } elseif ($script:OrchMcpAliases -contains $name) {
            $lines += "$name  alias of rql (package ships RQL sources, not tools)"
        } else {
            $lines += "$name  $(@($script:OrchMcpSets[$name]) -join ', ')"
        }
    }
    $data = [ordered]@{ sets = @($script:OrchMcpSetOrder); minimal = @($script:OrchMcpMinimal) }
    return (New-OrchOutput $lines $data)
}

function Invoke-OrchMcpEnable {
    param([string[]] $Tokens, [string] $Root, [string] $Actor, [bool] $Explicit = $true)
    $parsed = ConvertTo-OrchArgs $Tokens
    if ($parsed.Positionals.Count -lt 1) {
        Throw-Orch 3 'usage: orch mcp enable <set>[,<set>...] -Slot <id> [-UnityExe <path>]'
    }
    $names = @(ConvertTo-OrchMcpSetNames ([string]$parsed.Positionals[0]))
    if ($names.Count -eq 0) { Throw-Orch 3 'usage: orch mcp enable <set>[,<set>...] -Slot <id>' }
    $slot = Get-OrchOpt $parsed 'slot'
    if ([string]::IsNullOrWhiteSpace($slot)) {
        Throw-Orch 3 'usage: -Slot is required and must name the current editor holder'
    }
    foreach ($name in $names) {
        if (-not (Test-OrchMcpSetKnown $name)) {
            Throw-Orch 3 "unknown mcp set '$name'; known sets: $(Get-OrchMcpKnownSets)"
        }
    }
    $mode = 'only'
    if ($names -contains 'all') { $mode = 'all' }
    $enable = @()
    if ($mode -eq 'only') { $enable = @(Resolve-OrchMcpSetIds $names $mode) }
    $unityExe = Get-OrchOpt $parsed 'unityexe'
    $applied = Invoke-OrchMcpApply -Root $Root -Actor $Actor -Slot $slot -Mode $mode `
        -Enable $enable -Sets $names -UnityExe $unityExe -Explicit $Explicit
    $text = "mcp enabled sets=$($names -join ',') slot=$slot`n$($applied.Line)"
    return (New-OrchOutput $text ([ordered]@{
                slot = $slot; sets = @($names); mode = $mode; result = $applied.Line
            }))
}

function Invoke-OrchMcpReset {
    param([string[]] $Tokens, [string] $Root, [string] $Actor, [bool] $Explicit = $true)
    $parsed = ConvertTo-OrchArgs $Tokens
    $slot = Get-OrchOpt $parsed 'slot'
    if ([string]::IsNullOrWhiteSpace($slot)) {
        Throw-Orch 3 'usage: orch mcp reset -Slot <id> [-UnityExe <path>]'
    }
    $unityExe = Get-OrchOpt $parsed 'unityexe'
    $enable = @(Resolve-OrchMcpSetIds @() 'only')
    $applied = Invoke-OrchMcpApply -Root $Root -Actor $Actor -Slot $slot -Mode 'only' `
        -Enable $enable -Sets @() -UnityExe $unityExe -Explicit $Explicit
    $text = "mcp reset to minimal slot=$slot`n$($applied.Line)"
    return (New-OrchOutput $text ([ordered]@{ slot = $slot; sets = @(); mode = 'only'; result = $applied.Line }))
}

function Invoke-OrchMcpDump {
    param([string[]] $Tokens, [string] $Root, [string] $Actor, [bool] $Explicit = $true)
    $parsed = ConvertTo-OrchArgs $Tokens
    $slot = Get-OrchOpt $parsed 'slot'
    if ([string]::IsNullOrWhiteSpace($slot)) {
        Throw-Orch 3 'usage: orch mcp dump -Slot <id> [-UnityExe <path>]'
    }
    $null = New-OrchMcpStateDir $Root
    $livePath = Get-OrchMcpLivePath $Root
    $unityArgs = New-OrchMcpUnityArgs 'McpToolState.Dump' @([string]$livePath)
    $call = Invoke-OrchMcpEditor -UnityArgs $unityArgs -Root $Root -Actor $Actor -Slot $slot `
        -UnityExe (Get-OrchOpt $parsed 'unityexe') -Explicit $Explicit
    if ($call.ExitCode -ne 0) {
        Throw-Orch $call.ExitCode "mcp dump failed: exit $($call.ExitCode) $(Get-OrchMcpHead $call.Output)"
    }
    $line = Get-OrchMcpResultLine $call.Output
    if ($null -eq $line) { Throw-Orch 1 'mcp dump failed: no MCP_OK result line' }
    if (-not $line.StartsWith('MCP_OK')) { Throw-Orch 1 "mcp dump failed: $line" }
    return (New-OrchOutput $line ([ordered]@{ live = $livePath; result = $line }))
}

function Invoke-OrchMcpCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root, [string] $Actor, [bool] $Explicit = $true)
    if ($Verb -eq 'status') { return (Invoke-OrchMcpStatus $Root) }
    if ($Verb -eq 'sets') { return (Invoke-OrchMcpSetsCommand) }
    if ($Verb -eq 'enable') { return (Invoke-OrchMcpEnable $Tokens $Root $Actor $Explicit) }
    if ($Verb -eq 'reset') { return (Invoke-OrchMcpReset $Tokens $Root $Actor $Explicit) }
    if ($Verb -eq 'dump') { return (Invoke-OrchMcpDump $Tokens $Root $Actor $Explicit) }
    Throw-Orch 3 "usage: unknown mcp command '$Verb'; use status|sets|enable|reset|dump"
}

function Set-OrchMcpPendingReset {
    param([string] $Slot, [string] $Root)
    try {
        $state = Get-OrchMcpState $Root
        $slot = $state.slot
        if ([string]::IsNullOrWhiteSpace($slot)) { $slot = $Slot }
        $utc = $state.utc
        if ([string]::IsNullOrWhiteSpace($utc)) { $utc = Get-OrchUtc }
        $next = [ordered]@{ slot = $slot; sets = @($state.sets); utc = $utc; pendingReset = $true }
        Write-OrchMcpJson (Get-OrchMcpStatePath $Root) $next
    } catch { }
}

# Release hook: the editor work happens before Invoke-QueueRelease takes its mutation lock.
# It never throws; a failed reset is recorded as pendingReset and reported in one line.
function Invoke-OrchMcpReleaseHook {
    param([string] $Slot, [string] $Root, [string] $Actor, [string] $UnityExe = '', [bool] $Explicit = $true)
    try {
        $state = Get-OrchMcpState $Root
        if (-not $state.present) { return $null }
        if ([string]$state.slot -cne [string]$Slot) { return $null }
        if (@($state.sets).Count -eq 0) { return $null }
        $enable = @(Resolve-OrchMcpSetIds @() 'only')
        $null = Invoke-OrchMcpApply -Root $Root -Actor $Actor -Slot $Slot -Mode 'only' `
            -Enable $enable -Sets @() -UnityExe $UnityExe -Explicit $Explicit
        return 'mcp reset to minimal'
    } catch {
        Set-OrchMcpPendingReset $Slot $Root
        $script:OrchResultExit = $null
        return ("mcp reset FAILED for {0}: {1}; run 'orch mcp reset -Slot <next>' in the next slot" -f
            $Slot, $_.Exception.Message)
    }
}
