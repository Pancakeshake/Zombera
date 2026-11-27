# OrchChatTree.ps1 - one Grand Orchestrator root, spawnedFrom nesting, provider drivers,
# state words, filtering and the fixed per-chat action list. Read-only.
# Windows PowerShell 5.1 only.

$script:OrchChatActionList = @(
    [ordered]@{ action = 'chat-send'; label = 'Send message' },
    [ordered]@{ action = 'chat-handoff'; label = 'Request handoff' },
    [ordered]@{ action = 'chat-pause'; label = 'Pause' },
    [ordered]@{ action = 'chat-resume'; label = 'Resume' }
)

$script:OrchChatProviderNames = @('claude', 'deepseek', 'qwen', 'codex', 'antigravity')

function Get-OrchChatActionList {
    return @($script:OrchChatActionList | ForEach-Object { [ordered]@{ action = [string]$_.action; label = [string]$_.label } })
}

# A Codex desktop row has only one supported control: queued mailbox delivery. Handoff,
# pause and resume are deliberately absent because they would imply a Claude launcher or
# a desktop turn pause that orch cannot perform. Other providers keep the full list.
function Get-OrchChatActionsForDriver {
    param([string] $Driver)
    if (([string]$Driver).ToLowerInvariant() -eq 'codex') {
        return @([ordered]@{ action = 'chat-send'; label = 'Send message' })
    }
    return @(Get-OrchChatActionList)
}

function Get-OrchChatActionsForRow {
    param($Row)
    return @(Get-OrchChatActionsForDriver (Get-OrchChatDriver $Row))
}

function Get-OrchChatSlug {
    param([string] $Name, [string] $Fallback = 'chat')
    $slug = ([string]$Name).ToLowerInvariant()
    $slug = [regex]::Replace($slug, '[^a-z0-9]+', '-').Trim('-')
    if ($slug.Length -gt 40) { $slug = $slug.Substring(0, 40).TrimEnd('-') }
    if ([string]::IsNullOrWhiteSpace($slug)) { $slug = $Fallback }
    return $slug
}

# The row's current driver. Grand Orchestrator is never forced to deepseek: its row or
# model decides, and the default is Claude (today's actual driver).
function Get-OrchChatDriver {
    param($Row)
    $carrier = ''
    $model = ''
    $title = ''
    if ($null -ne $Row) {
        if ($Row -is [System.Collections.IDictionary]) {
            if ($Row.Contains('carrier')) { $carrier = [string]$Row['carrier'] }
            if ($Row.Contains('model')) { $model = [string]$Row['model'] }
            if ($Row.Contains('title')) { $title = [string]$Row['title'] }
        } else {
            if ($null -ne $Row.PSObject.Properties['carrier']) { $carrier = [string]$Row.carrier }
            if ($null -ne $Row.PSObject.Properties['model']) { $model = [string]$Row.model }
            if ($null -ne $Row.PSObject.Properties['title']) { $title = [string]$Row.title }
        }
    }
    $carrier = $carrier.Trim().ToLowerInvariant()
    # Explicit provider wins: a Claude/DeepSeek word only in a title must not relabel it.
    if ($carrier -in @('claude', 'deepseek', 'qwen', 'codex', 'antigravity')) { return $carrier }
    $text = ($carrier + ' ' + $model + ' ' + $title).ToLowerInvariant()
    if ($text -match 'antigravity|gemini-') { return 'antigravity' }
    if ($text -match 'codex|gpt-[0-9]') { return 'codex' }
    if ($text -match 'qwen|local[- ]?model|ollama') { return 'qwen' }
    if ($text -match 'claude|anthropic') { return 'claude' }
    if ($text -match 'deepseek') { return 'deepseek' }
    return 'claude'
}

function Get-OrchChatProviderLabel {
    param([string] $Driver)
    switch (([string]$Driver).ToLowerInvariant()) {
        'deepseek' { return 'DeepSeek' }
        'qwen' { return 'Qwen (local)' }
        'codex' { return 'Codex' }
        'antigravity' { return 'Antigravity' }
        default { return 'Claude' }
    }
}

function Get-OrchChatStateWord {
    param($Row)
    $archived = $false
    if ($null -ne $Row) {
        if ($Row -is [System.Collections.IDictionary]) {
            if ($Row.Contains('isArchived')) { $archived = [bool]$Row['isArchived'] }
        } elseif ($null -ne $Row.PSObject.Properties['isArchived']) { $archived = [bool]$Row.isArchived }
    }
    if ($archived) { return 'archived' }
    $state = ''
    if ($null -ne $Row) {
        if ($Row -is [System.Collections.IDictionary]) { if ($Row.Contains('state')) { $state = [string]$Row['state'] } }
        elseif ($null -ne $Row.PSObject.Properties['state']) { $state = [string]$Row.state }
    }
    $state = $state.ToLowerInvariant()
    if ($state -eq 'working' -or $state -eq 'running') { return 'running' }
    if ($state -eq 'activity' -or $state -eq 'active') { return 'activity' }
    if ($state -eq 'waiting') { return 'waiting' }
    return 'idle'
}

function Get-OrchChatValue {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $p = $Object.PSObject.Properties[$Name]
    if ($null -eq $p) { return $Default }
    return $p.Value
}

function New-OrchChatTreeRootInfo {
    param($RootRow)
    if ($null -ne $RootRow) {
        $copy = [ordered]@{}
        if ($RootRow -is [System.Collections.IDictionary]) {
            foreach ($k in @($RootRow.Keys)) { $copy[[string]$k] = $RootRow[$k] }
        } else {
            foreach ($p in @($RootRow.PSObject.Properties)) { $copy[[string]$p.Name] = $p.Value }
        }
        $copy['name'] = 'grandplan'
        $copy['title'] = 'Grand Orchestrator'
        return $copy
    }
    return [ordered]@{
        name = 'grandplan'; title = 'Grand Orchestrator'; state = 'idle'; carrier = 'claude'
        model = ''; lastUtc = ''; status = ''; sessionId = ''; cliSessionId = ''
        spawnedFrom = ''; spawnedFromId = ''; isArchived = $false; depth = 0; parent = ''
    }
}

# Every chat is a descendant of grandplan. Parent comes from spawnedFrom.sessionId,
# then an explicit fixture parent, then the fixture depth. Missing parents become
# direct children of the root, so there is exactly one top-level node.
function New-OrchChatTree {
    param($Infos)
    $list = @()
    foreach ($item in @($Infos)) { if ($null -ne $item) { $list += ,$item } }
    $rootRow = $null
    foreach ($item in $list) {
        $name = [string](Get-OrchChatValue $item 'name' '')
        if ($name -eq 'grandplan') { $rootRow = $item; break }
    }
    $root = New-OrchChatTreeRootInfo $rootRow
    $nodes = [ordered]@{}
    $nodes['grandplan'] = [ordered]@{
        name = 'grandplan'; title = 'Grand Orchestrator'; parent = ''; depth = 0
        row = $root; driver = (Get-OrchChatDriver $root); state = (Get-OrchChatStateWord $root)
        isArchived = [bool](Get-OrchChatValue $root 'isArchived' $false)
    }
    $index = @{}
    $index['grandplan'] = 'grandplan'
    $index['grand orchestrator'] = 'grandplan'
    foreach ($keyName in @('sessionId', 'cliSessionId')) {
        $key = [string](Get-OrchChatValue $root $keyName '')
        if (-not [string]::IsNullOrWhiteSpace($key)) { $index[$key.ToLowerInvariant()] = 'grandplan' }
    }
    $rootSession = [string](Get-OrchChatValue $root 'sessionId' '')
    $prepared = @()
    foreach ($item in $list) {
        $name = [string](Get-OrchChatValue $item 'name' '')
        if ([string]::IsNullOrWhiteSpace($name) -or $name -eq 'grandplan') { continue }
        if (-not $nodes.Contains($name)) {
            $driverRow = $item
            $nodes[$name] = [ordered]@{
                name = $name; title = [string](Get-OrchChatValue $item 'title' $name); parent = ''; depth = 0
                row = $item; driver = (Get-OrchChatDriver $driverRow); state = (Get-OrchChatStateWord $item)
                isArchived = [bool](Get-OrchChatValue $item 'isArchived' $false)
            }
            $index[$name.ToLowerInvariant()] = $name
            $titleKey = [string](Get-OrchChatValue $item 'title' '')
            if (-not [string]::IsNullOrWhiteSpace($titleKey) -and -not $index.ContainsKey($titleKey.ToLowerInvariant())) {
                $index[$titleKey.ToLowerInvariant()] = $name
            }
            foreach ($keyName in @('sessionId', 'cliSessionId')) {
                $key = [string](Get-OrchChatValue $item $keyName '')
                if (-not [string]::IsNullOrWhiteSpace($key) -and -not $index.ContainsKey($key.ToLowerInvariant())) {
                    $index[$key.ToLowerInvariant()] = $name
                }
            }
        }
        $prepared += ,$item
    }
    foreach ($item in $prepared) {
        $name = [string](Get-OrchChatValue $item 'name' '')
        if (-not $nodes.Contains($name)) { continue }
        $parent = ''
        $spawn = [string](Get-OrchChatValue $item 'spawnedFromId' '')
        if ([string]::IsNullOrWhiteSpace($spawn)) { $spawn = [string](Get-OrchChatValue $item 'spawnedFrom' '') }
        if (-not [string]::IsNullOrWhiteSpace($spawn)) {
            $spawnKey = $spawn.ToLowerInvariant()
            if ($rootSession -and $spawnKey -eq $rootSession.ToLowerInvariant()) { $parent = 'grandplan' }
            elseif ($spawnKey -eq 'grandplan' -or $spawnKey -eq 'grand orchestrator' -or $spawnKey -eq 'local_fef29a97') { $parent = 'grandplan' }
            elseif ($index.ContainsKey($spawnKey)) { $parent = [string]$index[$spawnKey] }
        }
        if ([string]::IsNullOrWhiteSpace($parent)) {
            $explicit = [string](Get-OrchChatValue $item 'parent' '')
            if (-not [string]::IsNullOrWhiteSpace($explicit)) {
                $explicitKey = $explicit.ToLowerInvariant()
                if ($explicitKey -eq 'grandplan' -or $explicitKey -eq 'grand orchestrator') { $parent = 'grandplan' }
                elseif ($index.ContainsKey($explicitKey) -and [string]$index[$explicitKey] -ne $name) { $parent = [string]$index[$explicitKey] }
            }
        }
        if ([string]::IsNullOrWhiteSpace($parent)) {
            $depth = 0
            $rawDepth = Get-OrchChatValue $item 'depth' 0
            if ([int]::TryParse([string]$rawDepth, [ref]$depth) -and $depth -gt 0) {
                $group = [string](Get-OrchChatValue $item 'group' '')
                $candidate = @()
                foreach ($other in $prepared) {
                    if ([string](Get-OrchChatValue $other 'group' '') -ne $group) { continue }
                    $otherDepth = 0
                    $null = [int]::TryParse([string](Get-OrchChatValue $other 'depth' 0), [ref]$otherDepth)
                    if ($otherDepth -lt $depth -and $other -ne $item) { $candidate += ,$other }
                }
                if ($candidate.Count -gt 0) {
                    $parentItem = $candidate[$candidate.Count - 1]
                    $parent = [string](Get-OrchChatValue $parentItem 'name' '')
                }
            }
        }
        if ([string]::IsNullOrWhiteSpace($parent) -or $parent -eq $name -or -not $nodes.Contains($parent)) { $parent = 'grandplan' }
        $nodes[$name].parent = $parent
    }
    # Break any parent cycle by walking up with a seen set.
    foreach ($key in @($nodes.Keys)) {
        if ($key -eq 'grandplan') { continue }
        $seen = @{}
        $walk = $key
        while ($walk -ne '' -and $walk -ne 'grandplan') {
            if ($seen.ContainsKey($walk)) { $nodes[$key].parent = 'grandplan'; break }
            $seen[$walk] = $true
            $walk = [string]$nodes[$walk].parent
        }
    }
    $children = @{}
    foreach ($key in @($nodes.Keys)) {
        if ($key -eq 'grandplan') { continue }
        $parent = [string]$nodes[$key].parent
        if (-not $children.ContainsKey($parent)) { $children[$parent] = @() }
        $children[$parent] += ,$key
    }
    foreach ($key in @($children.Keys)) {
        $children[$key] = @($children[$key] | Sort-Object { [string]$nodes[$_].title })
    }
    $flat = @()
    $emit = $null
    $emit = {
        param([string] $Name, [int] $Depth)
        $node = $nodes[$Name]
        $kid = @()
        if ($children.ContainsKey($Name)) { $kid = @($children[$Name]) }
        $running = 0
        foreach ($childName in @($kid)) {
            if ([string]$nodes[$childName].state -eq 'running') { $running++ }
        }
        $row = [ordered]@{
            name = $node.name; title = $node.title; parent = $node.parent; depth = $Depth
            driver = $node.driver; state = $node.state; isArchived = $node.isArchived
            childCount = $kid.Count; runningChildCount = $running; hasChildren = ($kid.Count -gt 0)
            row = $node.row
        }
        $script:OrchChatTreeFlat += ,$row
        foreach ($childName in @($kid)) { & $emit $childName ($Depth + 1) }
    }
    $script:OrchChatTreeFlat = @()
    & $emit 'grandplan' 0
    return @($script:OrchChatTreeFlat)
}

function Get-OrchChatTreeFilter {
    param($Rows, [string] $Query)
    $all = @()
    foreach ($r in @($Rows)) { if ($null -ne $r) { $all += ,$r } }
    $q = ([string]$Query).Trim().ToLowerInvariant()
    $visible = @{}
    if ([string]::IsNullOrWhiteSpace($q)) {
        foreach ($r in $all) { $visible[[string]$r.name] = $true }
    } else {
        foreach ($r in $all) {
            $hay = (([string]$r.title) + ' ' + ([string]$r.name)).ToLowerInvariant()
            if ($hay.IndexOf($q, [StringComparison]::Ordinal) -ge 0) { $visible[[string]$r.name] = $true }
        }
        # Keep every ancestor of a match visible.
        $byName = @{}
        foreach ($r in $all) { $byName[[string]$r.name] = $r }
        foreach ($name in @($visible.Keys)) {
            $walk = [string]$byName[$name].parent
            $guard = 0
            while (-not [string]::IsNullOrWhiteSpace($walk) -and $guard -lt 100) {
                $visible[$walk] = $true
                if (-not $byName.ContainsKey($walk)) { break }
                $walk = [string]$byName[$walk].parent
                $guard++
            }
        }
        # Showing a matching parent also shows its subtree.
        foreach ($r in $all) {
            if (-not $visible.ContainsKey([string]$r.name)) { continue }
            $walk = [string]$r.parent
            while (-not [string]::IsNullOrWhiteSpace($walk)) {
                $visible[$walk] = $true
                if (-not $byName.ContainsKey($walk)) { break }
                $walk = [string]$byName[$walk].parent
            }
        }
    }
    $out = @()
    foreach ($r in $all) {
        $copy = [ordered]@{}
        foreach ($p in @($r.Keys)) { $copy[[string]$p] = $r[$p] }
        $copy['visible'] = $visible.ContainsKey([string]$r.name)
        $out += ,$copy
    }
    return @($out)
}
