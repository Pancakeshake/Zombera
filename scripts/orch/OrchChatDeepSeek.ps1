# OrchChatDeepSeek.ps1 - read-only DeepSeek chat rows from orch threads, fleet jobs and
# bridge runs. Nothing here writes, launches a process or calls a provider.
# Windows PowerShell 5.1 only. Every .NET file call gets a path rooted under the caller's
# absolute $Root.
if (-not (Test-Path function:Get-OrchChatValue)) { . (Join-Path $PSScriptRoot 'OrchChatTree.ps1') }
if (-not (Test-Path function:Get-OrchThreadSnippet)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Get-OrchThreadBridgeRuns)) { . (Join-Path $PSScriptRoot 'OrchThreadsDelegations.ps1') }
if (-not (Test-Path function:Get-OrchThreadPending)) { . (Join-Path $PSScriptRoot 'OrchThreadsTurns.ps1') }
if (-not (Test-Path function:Get-OrchFleetQueueChat)) { . (Join-Path $PSScriptRoot 'OrchFleetBooking.ps1') }
if (-not (Test-Path function:Get-OrchChatDeepSeekLabRows)) { . (Join-Path $PSScriptRoot 'OrchChatDeepSeekLabs.ps1') }
if (-not (Test-Path function:New-OrchChatDeepSeekRow)) { . (Join-Path $PSScriptRoot 'OrchChatDeepSeekRow.ps1') }
$script:OrchChatDeepSeekThreadPattern = '^[a-z0-9][a-z0-9-]{0,39}$'
$script:OrchChatDeepSeekUtcFormat = 'yyyy-MM-ddTHH:mm:ss.fffZ'

# Same reader as OrchChatTree/Get-OrchChatValue, plus a fallback for standalone loads.
function Get-OrchChatDeepSeekField {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if (Test-Path function:Get-OrchChatValue) {
        try { return (Get-OrchChatValue -Object $Object -Name $Name -Default $Default) } catch { }
    }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $Default }
    return $property.Value
}
# A field may be a plain string or an object naming a chat/session. Strings win, then the
# conventional keys, so both `owner: "hud"` and `owner: {name: "hud"}` work.
function ConvertTo-OrchChatDeepSeekText {
    param($Value)
    if ($null -eq $Value) { return '' }
    if ($Value -is [string]) { return ([string]$Value).Trim() }
    if ($Value -is [System.Collections.IDictionary]) {
        foreach ($key in @('name', 'sessionId', 'cliSessionId', 'title', 'id')) {
            if (-not $Value.Contains($key)) { continue }
            $text = ConvertTo-OrchChatDeepSeekText $Value[$key]
            if (-not [string]::IsNullOrWhiteSpace($text)) { return $text }
        }
        return ''
    }
    foreach ($key in @('name', 'sessionId', 'cliSessionId', 'title', 'id')) {
        $property = $Value.PSObject.Properties[$key]
        if ($null -eq $property) { continue }
        $text = ConvertTo-OrchChatDeepSeekText $property.Value
        if (-not [string]::IsNullOrWhiteSpace($text)) { return $text }
    }
    if (@($Value.PSObject.Properties).Count -gt 0 -and -not ($Value -is [ValueType])) { return '' }
    return ([string]$Value).Trim()
}
# First existing row whose name/title/session id equals the value. Returns the row name.
function Find-OrchChatDeepSeekRow {
    param($Rows, $Value, [switch] $NameTitleOnly, [string] $SkipName = '')
    $text = ConvertTo-OrchChatDeepSeekText $Value
    if ([string]::IsNullOrWhiteSpace($text)) { return '' }
    $keys = $(if ($NameTitleOnly) { @('name', 'title') } else { @('name', 'title', 'sessionId', 'cliSessionId', 'address') })
    foreach ($row in @($Rows)) {
        if ($null -eq $row) { continue }
        $rowName = [string](Get-OrchChatDeepSeekField $row 'name' '')
        if (-not [string]::IsNullOrWhiteSpace($SkipName) -and $rowName -ieq $SkipName) { continue }
        foreach ($key in @($keys)) {
            $candidate = [string](Get-OrchChatDeepSeekField $row $key '')
            if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
            if ($candidate -ieq $text) { return $rowName }
        }
    }
    return ''
}
function Find-OrchChatDeepSeekRowIndexed {
    param($Index, $Rows, $Value, [string] $SkipName = '')
    if ($null -ne $Index) {
        $hit = Find-OrchChatDeepSeekIndexedParent -Index $Index -Value $Value
        if ($hit -ieq $SkipName) { return '' }
        return $hit
    }
    return (Find-OrchChatDeepSeekRow -Rows $Rows -Value $Value -SkipName $SkipName)
}

function Get-OrchChatDeepSeekSlug {
    param([string] $Text)
    $slug = ([string]$Text).ToLowerInvariant()
    $slug = [regex]::Replace($slug, '[^a-z0-9]+', '-').Trim('-')
    return $slug
}

# JSON-lines reader; a bad line is skipped, a missing file is empty, nothing throws.
function Read-OrchChatDeepSeekJsonLines {
    param([string] $Path, [string] $Contains = '')
    $list = @()
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return @() }
    try {
        foreach ($line in @([IO.File]::ReadLines($Path, [Text.Encoding]::UTF8))) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            # A caller that needs one event kind must not pay ConvertFrom-Json for every line.
            if (-not [string]::IsNullOrWhiteSpace($Contains) -and $line.IndexOf($Contains, [StringComparison]::Ordinal) -lt 0) { continue }
            try { $object = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { continue }
            if ($null -ne $object) { $list += ,$object }
        }
    } catch { return @() }
    return @($list)
}
function Read-OrchChatDeepSeekJsonObject {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop) }
    catch { return $null }
}
function ConvertTo-OrchChatDeepSeekDate {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    try {
        return ([DateTime]::Parse($Text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind)).ToUniversalTime()
    } catch { return $null }
}
function Format-OrchChatDeepSeekUtc {
    param($Value)
    if ($Value -is [DateTime]) {
        return ([DateTime]$Value).ToUniversalTime().ToString($script:OrchChatDeepSeekUtcFormat, [Globalization.CultureInfo]::InvariantCulture)
    }
    $text = [string]$Value
    $date = ConvertTo-OrchChatDeepSeekDate $text
    if ($null -eq $date) { return $text }
    return $date.ToString($script:OrchChatDeepSeekUtcFormat, [Globalization.CultureInfo]::InvariantCulture)
}
# Read-only bridge owner: cursor attributions, then the run address, then task/summary
# evidence. The cursor is only read; the writing run-attribution reader is never used.
function Get-OrchChatDeepSeekBridgeParent {
    param($Run, $Rows, $Attributions, [string] $SkipName = '')
    if ($null -eq $Run) { return '' }
    $path = [string](Get-OrchChatDeepSeekField $Run 'Path' '')
    $runName = [string](Get-OrchChatDeepSeekField $Run 'Name' '')
    $taskFile = [string](Get-OrchChatDeepSeekField $Run 'TaskFile' '')
    # Explicit address wins over heuristic cursor/text attribution.
    $address = [string](Get-OrchChatDeepSeekField $Run 'Address' '')
    if (-not [string]::IsNullOrWhiteSpace($address)) {
        $hit = Find-OrchChatDeepSeekRow -Rows $Rows -Value $address -SkipName $SkipName
        if ($hit -ne '') { return $hit }
    }
    foreach ($key in @($path, $runName, $taskFile)) {
        if ([string]::IsNullOrWhiteSpace($key)) { continue }
        if ($null -eq $Attributions -or -not $Attributions.ContainsKey([string]$key)) { continue }
        $hit = Find-OrchChatDeepSeekRow -Rows $Rows -Value ([string]$Attributions[[string]$key]) -SkipName $SkipName
        if ($hit -ne '') { return $hit }
    }
    $text = [string](Get-OrchChatDeepSeekField $Run 'Task' '') + "`n" + [string](Get-OrchChatDeepSeekField $Run 'Summary' '')
    if ([string]::IsNullOrWhiteSpace($text)) { return '' }
    foreach ($row in @($Rows)) {
        if ($null -eq $row) { continue }
        $rowName = [string](Get-OrchChatDeepSeekField $row 'name' '')
        if ([string]::IsNullOrWhiteSpace($rowName)) { continue }
        if (-not [string]::IsNullOrWhiteSpace($SkipName) -and $rowName -ieq $SkipName) { continue }
        foreach ($key in @('name', 'title', 'sessionId', 'cliSessionId')) {
            $candidate = [string](Get-OrchChatDeepSeekField $row $key '')
            if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
            if ($text.IndexOf($candidate, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $rowName }
        }
    }
    return ''
}
# DeepSeek threads, fleet jobs and finished bridge runs as ordered rows. This is the one
# public reader; the caller caps/renders rows and reports $result.omitted.
function Get-OrchChatDeepSeekRows {
    param(
        [string] $Root, $Rows = @(), [int] $Max = 80,
        [datetime] $Now = [DateTime]::UtcNow, [switch] $IncludeOlder,
        $ChatIndex = $null, $BridgeRuns = $null
    )
    if (-not [string]::IsNullOrWhiteSpace($Root)) { try { $Root = [IO.Path]::GetFullPath($Root) } catch { } }
    if ([string]::IsNullOrWhiteSpace($Root)) { return [pscustomobject]@{ rows = @(); omitted = 0; total = 0 } }
    $allRows = @()
    foreach ($row in @($Rows)) { if ($null -ne $row) { $allRows += ,$row } }
    if ($null -eq $ChatIndex -and (Test-Path function:New-OrchChatDeepSeekChatIndex)) {
        try { $ChatIndex = New-OrchChatDeepSeekChatIndex -Rows $allRows } catch { $ChatIndex = $null }
    }

    # Bridge cursor attributions are shared by bridge rows and thread runDir fields.
    $attributions = @{}
    $cursor = Read-OrchChatDeepSeekJsonObject (Join-Path $Root 'threads\delegation-cursor.json')
    if ($null -ne $cursor) {
        $map = Get-OrchChatDeepSeekField $cursor 'attributions' $null
        if ($null -ne $map -and $map -isnot [string]) {
            if ($map -is [System.Collections.IDictionary]) {
                foreach ($key in @($map.Keys)) { $attributions[[string]$key] = [string]$map[$key] }
            } else {
                foreach ($property in @($map.PSObject.Properties)) {
                    $attributions[[string]$property.Name] = [string]$property.Value
                }
            }
        }
    }

    # Bridge runs: a run directory is a finished run, so its row is idle.
    $bridgeRunList = @()
    $useBridgeRows = ($PSBoundParameters.ContainsKey('BridgeRuns') -and $null -ne $BridgeRuns)
    if ($useBridgeRows) {
        $bridgeRunList = @($BridgeRuns)
    } elseif (Test-Path function:Get-OrchThreadBridgeRuns) {
        try { $bridgeRunList = @(Get-OrchThreadBridgeRuns -Root $Root) } catch { $bridgeRunList = @() }
    }
    $bridgeOwnerByKey = @{}
    $bridgeRows = @()
    $bridgeSuppressed = 0
    $bridgeBuild = @($bridgeRunList)
    if ($useBridgeRows -and $IncludeOlder -and $Max -gt 0 -and $Max -le 200 -and $bridgeRunList.Count -gt $Max) {
        $rankedBridge = @($bridgeRunList | Sort-Object @{ Expression = {
            $value = Get-OrchChatDeepSeekField $_ 'Start' $null
            if ($value -is [DateTime]) { return ([DateTime]$value).Ticks }
            $date = ConvertTo-OrchChatDeepSeekDate ([string]$value)
            if ($null -eq $date) { return [long]0 }
            return $date.Ticks
        } } -Descending)
        $bridgeSuppressed = $bridgeRunList.Count - $Max
        $bridgeBuild = @($rankedBridge[0..($Max - 1)])
    }
    foreach ($run in @($bridgeBuild)) {
        if ($null -eq $run) { continue }
        $runName = [string](Get-OrchChatDeepSeekField $run 'Name' '')
        $runPath = [string](Get-OrchChatDeepSeekField $run 'Path' '')
        $taskFile = [string](Get-OrchChatDeepSeekField $run 'TaskFile' '')
        $parent = ''
        $address = [string](Get-OrchChatDeepSeekField $run 'Address' '')
        if ($null -ne $ChatIndex -and (Test-Path function:Find-OrchChatDeepSeekIndexedParent)) {
            foreach ($key in @($runPath, $runName, $taskFile)) {
                if ([string]::IsNullOrWhiteSpace($key) -or $null -eq $attributions -or -not $attributions.ContainsKey([string]$key)) { continue }
                $parent = Find-OrchChatDeepSeekIndexedParent -Index $ChatIndex -Value ([string]$attributions[[string]$key])
                if ($parent -ne '') { break }
            }
            if ($parent -eq '') { $parent = Find-OrchChatDeepSeekIndexedParent -Index $ChatIndex -Value $address -AllowToken }
            if ($parent -eq '' -and (Test-Path function:Find-OrchChatDeepSeekIndexedTextParent)) {
                $text = [string](Get-OrchChatDeepSeekField $run 'Task' '') + "`n" + [string](Get-OrchChatDeepSeekField $run 'Summary' '')
                $parent = Find-OrchChatDeepSeekIndexedTextParent -Index $ChatIndex -Text $text
            }
        } else {
            $parent = Get-OrchChatDeepSeekBridgeParent -Run $run -Rows $allRows -Attributions $attributions
        }
        foreach ($key in @($runPath, $runName, $taskFile)) {
            if ([string]::IsNullOrWhiteSpace($key)) { continue }
            $bridgeOwnerByKey[[string]$key] = $parent
            $bridgeOwnerByKey[([string]$key).TrimEnd('\')] = $parent
        }
        $title = ''
        if (Test-Path function:Get-OrchThreadTaskSnippet) {
            try { $title = [string](Get-OrchThreadTaskSnippet ([string](Get-OrchChatDeepSeekField $run 'Task' ''))) } catch { $title = '' }
        }
        if ([string]::IsNullOrWhiteSpace($title)) { $title = 'bridge run ' + $runName }
        $provider = ([string](Get-OrchChatDeepSeekField $run 'Provider' 'deepseek')).Trim().ToLowerInvariant()
        if ($provider -notin @('deepseek', 'codex')) { $provider = 'deepseek' }
        $bridgeRows += (New-OrchChatDeepSeekRow -Name ('run-' + $runName) -Title $title -State 'idle' `
            -LastUtc (Format-OrchChatDeepSeekUtc (Get-OrchChatDeepSeekField $run 'Start' $null)) `
            -Parent $parent -Kind 'bridge' -Run $runPath -Now $Now -ReadOnly $true -Carrier $provider)
    }
    # Orch threads whose file says deepseek at least once.
    $threadRows = @()
    $threadsDir = Join-Path $Root 'threads'
    $directories = @()
    if ([IO.Directory]::Exists($threadsDir)) {
        try { $directories = @([IO.Directory]::GetDirectories($threadsDir)) } catch { $directories = @() }
    }
    $delegations = $null
    foreach ($dir in @($directories)) {
        $name = ''
        try { $name = [IO.Path]::GetFileName($dir) } catch { continue }
        if ($name -notmatch $script:OrchChatDeepSeekThreadPattern) { continue }
        if ($name -eq 'grandplan') { continue }
        $threadPath = Join-Path $dir 'thread.jsonl'
        if (-not [IO.File]::Exists($threadPath)) { continue }
        $messages = @(Read-OrchChatDeepSeekJsonLines $threadPath)
        $isDeepSeek = $false
        foreach ($message in @($messages)) {
            if ([string]$message.from -eq 'deepseek' -or [string]$message.route -eq 'deepseek') { $isDeepSeek = $true; break }
        }
        if (-not $isDeepSeek) { continue }

        $title = ''
        foreach ($message in @($messages)) {
            if ([string]$message.from -ne 'deepseek') { continue }
            $text = [string]$message.text
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            $line = ''
            foreach ($candidate in @($text -split "`r?`n")) {
                $trimmed = $candidate.Trim()
                if (-not [string]::IsNullOrWhiteSpace($trimmed)) { $line = $trimmed; break }
            }
            $line = [regex]::Replace($line, '^#+\s*', '').Trim()
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            if ($line.Length -gt 70) { $line = $line.Substring(0, 70) }
            $title = $line.Trim()
            break
        }
        if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }

        $lastUtc = ''
        if ($messages.Count -gt 0) { $lastUtc = [string]$messages[$messages.Count - 1].utc }
        if ([string]::IsNullOrWhiteSpace($lastUtc)) {
            try { $lastUtc = ([IO.DirectoryInfo]$dir).LastWriteTimeUtc.ToString($script:OrchChatDeepSeekUtcFormat, [Globalization.CultureInfo]::InvariantCulture) } catch { $lastUtc = '' }
        }

        $pending = $false
        if (Test-Path function:Get-OrchThreadPending) {
            try { $pending = [bool](Get-OrchThreadPending -Root $Root -Name $name) } catch { $pending = $false }
        }
        $state = 'idle'
        if ($pending) { $state = 'running' }

        $parent = ''
        foreach ($message in @($messages)) {
            foreach ($fieldName in @('owner', 'chat', 'parent', 'launchedBy', 'spawnedFrom')) {
                $value = Get-OrchChatDeepSeekField $message $fieldName $null
                $hit = Find-OrchChatDeepSeekRowIndexed -Index $ChatIndex -Rows $allRows -Value $value -SkipName $name
                if ($hit -ne '') { $parent = $hit; break }
            }
            if ($parent -ne '') { break }
        }
        if ($parent -eq '') {
            foreach ($message in @($messages)) {
                $hit = Find-OrchChatDeepSeekRowIndexed -Index $ChatIndex -Rows $allRows -Value ([string]$message.from) -SkipName $name
                if ($hit -ne '') { $parent = $hit; break }
            }
        }
        if ($parent -eq '') {
            foreach ($message in @($messages)) {
                $runDir = [string]$message.runDir
                if ([string]::IsNullOrWhiteSpace($runDir)) { continue }
                $owner = ''
                if ($bridgeOwnerByKey.ContainsKey($runDir)) { $owner = [string]$bridgeOwnerByKey[$runDir] }
                elseif ($bridgeOwnerByKey.ContainsKey($runDir.TrimEnd('\'))) { $owner = [string]$bridgeOwnerByKey[$runDir.TrimEnd('\')] }
                if ([string]::IsNullOrWhiteSpace($owner) -or $owner -ieq $name) { continue }
                $parent = $owner
                break
            }
        }
        if ($parent -eq '') {
            if ($null -eq $delegations) {
                $delegations = @()
                if (Test-Path function:Get-OrchThreadDelegations) {
                    try { $delegations = @(Get-OrchThreadDelegations -Root $Root -Limit 200) } catch { $delegations = @() }
                }
            }
            foreach ($delegation in @($delegations)) {
                $to = [string](Get-OrchChatDeepSeekField $delegation 'to' '')
                if ($to -ine $name -and $to -ine $title) { continue }
                $hit = Find-OrchChatDeepSeekRowIndexed -Index $ChatIndex -Rows $allRows -Value ([string](Get-OrchChatDeepSeekField $delegation 'from' '')) -SkipName $name
                if ($hit -ne '') { $parent = $hit; break }
            }
        }

        $threadRows += (New-OrchChatDeepSeekRow -Name $name -Title $title -State $state -LastUtc $lastUtc `
            -Parent $parent -Kind 'thread' -Thread $name -Pending $pending -Now $Now -ReadOnly $false)
    }
    # Fleet jobs: deepseek kind/provider, plus legacy jobs that carry neither field.
    $fleetRows = @()
    $fleetState = Read-OrchChatDeepSeekJsonObject (Join-Path $Root 'fleet\state.json')
    $jobs = @()
    if ($null -ne $fleetState) { $jobs = @(Get-OrchChatDeepSeekField $fleetState 'jobs' @()) }
    $fleetEvents = $null
    foreach ($job in @($jobs)) {
        if ($null -eq $job) { continue }
        $kind = [string](Get-OrchChatDeepSeekField $job 'kind' '')
        $routeProvider = [string](Get-OrchChatDeepSeekField $job 'routeProvider' '')
        $isDeepSeek = ($kind -ieq 'deepseek') -or ($routeProvider -ieq 'deepseek')
        $legacy = [string]::IsNullOrWhiteSpace($kind) -and [string]::IsNullOrWhiteSpace($routeProvider)
        if (-not $isDeepSeek -and -not $legacy) { continue }

        $id = [string](Get-OrchChatDeepSeekField $job 'id' '')
        $area = [string](Get-OrchChatDeepSeekField $job 'area' '')
        $name = 'fleet-' + $id
        $rawState = ([string](Get-OrchChatDeepSeekField $job 'state' '')).ToLowerInvariant()
        $state = 'idle'
        if ($rawState -eq 'starting' -or $rawState -eq 'running') { $state = 'running' }        $lastUtc = ''
        foreach ($key in @('finishedUtc', 'startedUtc', 'created')) {
            $value = [string](Get-OrchChatDeepSeekField $job $key '')
            if (-not [string]::IsNullOrWhiteSpace($value)) { $lastUtc = $value; break }
        }

        $parent = ''
        foreach ($fieldName in @('queueChat', 'ownerChat', 'chat', 'owner')) {
            $hit = Find-OrchChatDeepSeekRow -Rows $allRows -Value (Get-OrchChatDeepSeekField $job $fieldName $null) -SkipName $name
            if ($hit -ne '') { $parent = $hit; break }
        }
        if ($parent -eq '') {
            if ($null -eq $fleetEvents) {
                $fleetEvents = @(Read-OrchChatDeepSeekJsonLines (Join-Path $Root 'events.jsonl') 'fleet.queue-notified')
            }
            foreach ($event in @($fleetEvents)) {
                if ($null -eq $event) { continue }
                if ([string](Get-OrchChatDeepSeekField $event 'cmd' '') -ne 'fleet.queue-notified') { continue }
                if ([string](Get-OrchChatDeepSeekField $event 'id' '') -ne $id) { continue }
                $hit = Find-OrchChatDeepSeekRow -Rows $allRows -Value (Get-OrchChatDeepSeekField $event 'chat' $null) -SkipName $name
                if ($hit -ne '') { $parent = $hit; break }
            }
        }
        if ($parent -eq '') {
            $queueChat = ''
            if (Test-Path function:Get-OrchFleetQueueChat) {
                try { $queueChat = [string](Get-OrchFleetQueueChat -Root $Root) } catch { $queueChat = '' }
            }
            $hit = Find-OrchChatDeepSeekRow -Rows $allRows -Value $queueChat -SkipName $name
            if ($hit -ne '') { $parent = $hit }
        }
        if ($parent -eq '' -and -not [string]::IsNullOrWhiteSpace($area)) {
            $areaSlug = Get-OrchChatDeepSeekSlug $area
            foreach ($row in @($allRows)) {
                $rowName = [string](Get-OrchChatDeepSeekField $row 'name' '')
                if ([string]::IsNullOrWhiteSpace($rowName)) { continue }
                $nameSlug = Get-OrchChatDeepSeekSlug $rowName
                $titleSlug = Get-OrchChatDeepSeekSlug ([string](Get-OrchChatDeepSeekField $row 'title' ''))
                if (($nameSlug.Length -gt 0 -and $nameSlug.IndexOf($areaSlug, [StringComparison]::Ordinal) -ge 0) -or
                    ($titleSlug.Length -gt 0 -and $titleSlug.IndexOf($areaSlug, [StringComparison]::Ordinal) -ge 0)) {
                    $parent = $rowName
                    break
                }
            }
        }

        $fleetRows += (New-OrchChatDeepSeekRow -Name $name -Title ('fleet ' + $area + ' ' + $id) -State $state `
            -LastUtc $lastUtc -Parent $parent -Kind 'fleet' -Now $Now -ReadOnly $true)
    }

    # Older idle rows are hidden unless asked for; running rows always stay.
    $deepRows = @(@($threadRows) + @($fleetRows) + @($bridgeRows))
    $kept = @()
    foreach ($row in @($deepRows)) {
        $older = [bool](Get-OrchChatDeepSeekField $row 'isOlder' $false)
        $state = [string](Get-OrchChatDeepSeekField $row 'state' '')
        if ($IncludeOlder -or -not $older -or $state -eq 'running') { $kept += ,$row }
    }
    $total = $kept.Count + [int]$bridgeSuppressed

    $ranked = @()
    foreach ($row in @($kept)) {
        $state = [string](Get-OrchChatDeepSeekField $row 'state' '')
        $rank = 1
        if ($state -eq 'running') { $rank = 0 }        $date = ConvertTo-OrchChatDeepSeekDate ([string](Get-OrchChatDeepSeekField $row 'lastUtc' ''))
        $ticks = [long]0
        if ($null -ne $date) { $ticks = $date.Ticks }
        $ranked += [pscustomobject]@{
            Row = $row; Rank = $rank; Ticks = $ticks
            Name = [string](Get-OrchChatDeepSeekField $row 'name' '')
        }
    }
    $sorted = @($ranked |
        Sort-Object @{ Expression = { [int]$_.Rank } },
            @{ Expression = { [long]$_.Ticks }; Descending = $true },
            @{ Expression = { [string]$_.Name } } |
        ForEach-Object { $_.Row })

    $cap = $Max
    if ($cap -le 0) { $cap = 1 }
    $rowsOut = @()
    if ($sorted.Count -gt 0) { $rowsOut = @($sorted[0..([Math]::Min($cap, $sorted.Count) - 1)]) }
    $omitted = [Math]::Max(0, $total - $rowsOut.Count)
    return [pscustomobject]@{ rows = @($rowsOut); omitted = [int]$omitted; total = [int]$total }
}

# Add the DeepSeek rows to the page's existing chat infos and hang unattributed work from
# one synthetic "DeepSeek fleet" node. Input infos are copied as-is and never reordered.
function Add-OrchChatDeepSeekInfos {
    param([string] $Root, $Infos, [int] $Max = 80, [int] $LabRunLimit = -1, [int] $TextLimit = -1, [int] $LabDays = -1, [int] $LabLimit = -1)
    if (-not [string]::IsNullOrWhiteSpace($Root)) { try { $Root = [IO.Path]::GetFullPath($Root) } catch { } }
    $inputInfos = @()
    foreach ($info in @($Infos)) { if ($null -ne $info) { $inputInfos += ,$info } }
    $chatIndex = $null
    if (Test-Path function:New-OrchChatDeepSeekChatIndex) {
        try { $chatIndex = New-OrchChatDeepSeekChatIndex -Rows $inputInfos } catch { $chatIndex = $null }
    }
    $labData = $null
    if (Test-Path function:Get-OrchChatDeepSeekLabData) {
        try { $labData = Get-OrchChatDeepSeekLabData -Root $Root } catch { $labData = $null }
    }
    $bridgeRuns = $null
    if ($null -ne $labData) { $bridgeRuns = @($labData.BridgeRuns) }
    $read = [pscustomobject]@{ rows = @(); omitted = 0; total = 0 }
    if (Test-Path function:Get-OrchChatDeepSeekRows) {
        $p = @{ Root = $Root; Rows = $inputInfos; IncludeOlder = $true; Max = $Max }
        if ($null -ne $chatIndex) { $p['ChatIndex'] = $chatIndex }
        if ($null -ne $bridgeRuns) { $p['BridgeRuns'] = $bridgeRuns }
        try { $read = Get-OrchChatDeepSeekRows @p } catch { }
    }
    $labRead = [pscustomobject]@{ rows = @(); omitted = 0; total = 0; labs = 0; stats = $null }
    if (Test-Path function:Get-OrchChatDeepSeekLabRows) {
        try { $labRead = Get-OrchChatDeepSeekLabRows -Root $Root -Rows $inputInfos -IncludeOlder -RunLimit $LabRunLimit -TextLimit $TextLimit -LabDays $LabDays -LabLimit $LabLimit -Data $labData } catch { }
    }
    $deepRows = @($read.rows) + @($labRead.rows)
    $total = [int]$read.total + [int]$labRead.total
    $omitted = [Math]::Max(0, [int]$read.omitted + [int]$labRead.omitted)
    if (Test-Path function:Merge-OrchChatDeepSeekInfos) {
        return (Merge-OrchChatDeepSeekInfos -InputInfos $inputInfos -DeepRows $deepRows -Total $total -Omitted $omitted -LabStats $labRead.stats)
    }
    return [pscustomobject]@{ infos = @($inputInfos + $deepRows); omitted = $omitted; total = $total }
}
