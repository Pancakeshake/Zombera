# OrchAgents.ps1 - the agent address book, agent-actor identity and the stop flag.
# Windows PowerShell 5.1 only. Roster/stop files are not event-store writes: no store lock.

# OrchCommands.ps1 dot-sources this file, so a second pass must be a no-op.
if (Test-Path function:Get-OrchAgentsDir) { return }

# OrchCommands.ps1 itself dot-sources this file: never dot-source it back from here.
# These two helpers are safe (OrchStore does not load this file) and are needed at call time.
if (-not (Test-Path function:Write-OrchTextAtomic)) {
    . (Join-Path $PSScriptRoot 'OrchStoreWrite.ps1')
}
if (-not (Test-Path function:Read-OrchStore)) {
    . (Join-Path $PSScriptRoot 'OrchStore.ps1')
}

function Get-OrchAgentsDir {
    param([string] $Root)
    return (Join-Path $Root 'agents')
}

function Get-OrchAgentRosterPath {
    param([string] $Root)
    return (Join-Path (Get-OrchAgentsDir $Root) 'roster.json')
}

function Get-OrchAgentConfig {
    param([string] $Root)
    $max = 5
    $path = Join-Path (Get-OrchAgentsDir $Root) 'config.json'
    if ([IO.File]::Exists($path)) {
        try {
            $cfg = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop
            $value = 0
            $found = $false
            if ($null -ne $cfg -and [int]::TryParse([string]$cfg.maxResumes, [ref]$value)) {
                $found = $true
                $max = $value
            }
            if ($found -and $max -lt 1) { $max = 1 }
        } catch { }
    }
    return [pscustomobject]@{ MaxResumes = $max }
}

function Get-OrchAgentEntryField {
    param($Entry, [string] $Name)
    if ($null -eq $Entry) { return '' }
    if ($Entry -is [System.Collections.IDictionary]) {
        if ($Entry.Contains($Name)) { return [string]$Entry[$Name] }
        return ''
    }
    $prop = $Entry.PSObject.Properties[$Name]
    if ($null -eq $prop) { return '' }
    return [string]$prop.Value
}

# One normalized shape for every accepted form: object, array entry or plain string.
function ConvertTo-OrchAgentEntry {
    param($Entry, [string] $ForceKind = '')
    if ($null -eq $Entry) { return $null }
    if ($Entry -is [string]) {
        $address = $Entry.Trim()
        if ([string]::IsNullOrWhiteSpace($address)) { return $null }
        $kind = 'agent'
        if ($ForceKind -eq 'claude') { $kind = 'claude' }
        return [pscustomobject]@{ address = $address; role = ''; kind = $kind; lab = '' }
    }
    $address = (Get-OrchAgentEntryField $Entry 'address').Trim()
    if ([string]::IsNullOrWhiteSpace($address)) { return $null }
    $role = [string](Get-OrchAgentEntryField $Entry 'role')
    $lab = [string](Get-OrchAgentEntryField $Entry 'lab')
    $kind = $ForceKind
    if ([string]::IsNullOrWhiteSpace($kind)) { $kind = Get-OrchAgentEntryField $Entry 'kind' }
    $kind = $kind.Trim().ToLowerInvariant()
    if ($kind -ne 'claude') { $kind = 'agent' }
    return [pscustomobject]@{ address = $address; role = $role; kind = $kind; lab = $lab }
}

function Read-OrchAgentRoster {
    param([string] $Root)
    $thread = ''
    $agents = @()
    $claude = @()
    $hasRoster = $false
    $path = Get-OrchAgentRosterPath $Root
    if ([IO.File]::Exists($path)) {
        try {
            $raw = [IO.File]::ReadAllText($path)
            $data = $null
            if (-not [string]::IsNullOrWhiteSpace($raw)) {
                $data = ConvertFrom-Json -InputObject $raw -ErrorAction Stop
            }
            $hasRoster = $true
            if ($null -ne $data -and -not ($data -is [string]) -and
                $null -ne $data.PSObject.Properties['agents']) {
                $thread = [string](Get-OrchAgentEntryField $data 'thread')
                foreach ($item in @($data.agents)) {
                    $entry = ConvertTo-OrchAgentEntry $item
                    if ($null -eq $entry) { continue }
                    if ($entry.kind -eq 'claude') { $claude += $entry } else { $agents += $entry }
                }
                if ($null -ne $data.PSObject.Properties['claude']) {
                    foreach ($item in @($data.claude)) {
                        $entry = ConvertTo-OrchAgentEntry $item 'claude'
                        if ($null -ne $entry) { $claude += $entry }
                    }
                }
            } elseif ($null -ne $data) {
                foreach ($item in @($data)) {
                    $entry = ConvertTo-OrchAgentEntry $item
                    if ($null -eq $entry) { continue }
                    if ($entry.kind -eq 'claude') { $claude += $entry } else { $agents += $entry }
                }
            }
        } catch {
            $hasRoster = $false
            $thread = ''
            $agents = @()
            $claude = @()
        }
    }
    if (-not $hasRoster) {
        $dir = Get-OrchAgentsDir $Root
        if ([IO.Directory]::Exists($dir)) {
            $dirs = @()
            try {
                $dirs = @(Get-ChildItem -LiteralPath $dir -Directory -ErrorAction Stop | Sort-Object Name)
            } catch { $dirs = @() }
            foreach ($d in $dirs) {
                $meta = Join-Path $d.FullName 'agent.json'
                if (-not [IO.File]::Exists($meta)) { continue }
                $role = ''
                $kind = 'agent'
                $lab = $d.FullName
                try {
                    $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($meta)) -ErrorAction Stop
                    $role = [string](Get-OrchAgentEntryField $obj 'role')
                    $metaKind = (Get-OrchAgentEntryField $obj 'kind').Trim().ToLowerInvariant()
                    if ($metaKind -eq 'claude') { $kind = 'claude' }
                    $metaLab = [string](Get-OrchAgentEntryField $obj 'lab')
                    if (-not [string]::IsNullOrWhiteSpace($metaLab)) { $lab = $metaLab }
                } catch { }
                $entry = [pscustomobject]@{ address = $d.Name; role = $role; kind = $kind; lab = $lab }
                if ($kind -eq 'claude') { $claude += $entry } else { $agents += $entry }
            }
        }
    }
    $all = @($agents) + @($claude)
    return [pscustomobject]@{ thread = $thread; agents = @($agents); claude = @($claude); all = @($all) }
}

function Get-OrchAgentEntry {
    param([string] $Root, [string] $Address)
    if ([string]::IsNullOrWhiteSpace($Address)) { return $null }
    $name = $Address.Trim()
    $roster = Read-OrchAgentRoster $Root
    foreach ($entry in @($roster.all)) {
        if ([string]::Equals([string]$entry.address, $name, [StringComparison]::OrdinalIgnoreCase)) { return $entry }
    }
    return $null
}

function Get-OrchAgentKind {
    param([string] $Root, [string] $Address)
    if ([string]::IsNullOrWhiteSpace($Address)) { return '' }
    $entry = Get-OrchAgentEntry -Root $Root -Address $Address
    if ($null -ne $entry) { return [string]$entry.kind }
    $name = $Address.Trim()
    if ($name -match '^[A-Za-z0-9][A-Za-z0-9._-]*$') {
        if ([IO.Directory]::Exists((Join-Path (Get-OrchAgentsDir $Root) $name))) { return 'agent' }
    }
    return ''
}

# True only for a roster address or an agent lab directory. The reserved system names
# are never agent actors, even if a roster accidentally lists one.
function Test-OrchAgentActor {
    param([string] $Root, [string] $Actor)
    if ([string]::IsNullOrWhiteSpace($Actor)) { return $false }
    $name = $Actor.Trim()
    $reserved = @('user', 'user-dashboard', 'grandplan', 'orchestrator', 'cli', 'system', 'manager', 'fleet')
    if ($name -in $reserved) { return $false }
    if ($null -ne (Get-OrchAgentEntry -Root $Root -Address $name)) { return $true }
    if ($name -match '^[A-Za-z0-9][A-Za-z0-9._-]*$') {
        if ([IO.Directory]::Exists((Join-Path (Get-OrchAgentsDir $Root) $name))) { return $true }
    }
    return $false
}

function Assert-OrchNotAgentActor {
    param([string] $Root, [string] $Actor, [string] $What)
    if (Test-OrchAgentActor -Root $Root -Actor $Actor) {
        Throw-Orch 2 "refused: agent $Actor cannot $What"
    }
}

function Get-OrchAgentStopInfo {
    param([string] $Root)
    $flag = Join-Path (Get-OrchAgentsDir $Root) 'stop.flag'
    if ([IO.File]::Exists($flag)) {
        $reason = ''
        try { $reason = ([IO.File]::ReadAllText($flag)).Trim() } catch { }
        if ([string]::IsNullOrWhiteSpace($reason)) { $reason = 'stop flag' }
        $since = ''
        try {
            $since = ([IO.File]::GetLastWriteTimeUtc($flag)).ToString('yyyy-MM-ddTHH:mm:ss.fffZ',
                [Globalization.CultureInfo]::InvariantCulture)
        } catch { }
        return [pscustomobject]@{ Stopped = $true; Reason = $reason; Since = $since }
    }
    try {
        if (Test-Path function:Read-OrchStore) {
            $store = Read-OrchStore $Root
            $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
            foreach ($hold in @($state.holds)) {
                if ([string]$hold.name -eq 'bridge-launch') {
                    return [pscustomobject]@{
                        Stopped = $true
                        Reason = "hold bridge-launch: $([string]$hold.reason)"
                        Since = [string]$hold.since
                    }
                }
            }
        }
    } catch { }
    return [pscustomobject]@{ Stopped = $false; Reason = ''; Since = '' }
}

function Set-OrchAgentStop {
    param([string] $Root, [string] $Reason)
    $dir = Get-OrchAgentsDir $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $path = Join-Path $dir 'stop.flag'
    $text = $Reason
    if ([string]::IsNullOrWhiteSpace($text)) { $text = 'stop flag' }
    Write-OrchTextAtomic -Path $path -Text $text
    return $path
}

function Clear-OrchAgentStop {
    param([string] $Root)
    $path = Join-Path (Get-OrchAgentsDir $Root) 'stop.flag'
    if (-not [IO.File]::Exists($path)) { return $false }
    try {
        [IO.File]::Delete($path)
        return $true
    } catch { return $false }
}

function Get-OrchAgentResumeLimit {
    param([string] $Root)
    $limit = [int](Get-OrchAgentConfig -Root $Root).MaxResumes
    if ($limit -lt 1) { $limit = 1 }
    return $limit
}

function Get-OrchAgentRosterText {
    param([string] $Root, [string] $Address, [string] $Thread = '')
    if ([string]::IsNullOrWhiteSpace($Address)) { return '' }
    $roster = Read-OrchAgentRoster $Root
    $entry = $null
    foreach ($item in @($roster.all)) {
        if ([string]::Equals([string]$item.address, $Address.Trim(), [StringComparison]::OrdinalIgnoreCase)) {
            $entry = $item
            break
        }
    }
    if ($null -eq $entry) { return '' }
    $thread = $Thread.Trim()
    if ([string]::IsNullOrWhiteSpace($thread)) { $thread = ([string]$roster.thread).Trim() }
    if ([string]::IsNullOrWhiteSpace($thread)) { $thread = "$($entry.address)-main" }
    $lines = @(
        '# Agent address book'
        "You are $($entry.address): $($entry.role)."
        "Talk only with: orch msg send <other-address> --thread $thread. One message per turn; do not loop."
        'Never write user.say and never answer a decision. If the user''s words are needed, message orchestrator and stop.'
        'Roster:'
    )
    foreach ($item in @($roster.all)) { $lines += "- $($item.address): $($item.role)" }
    return ($lines -join "`n")
}

function Invoke-OrchAgentsCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch (([string]$Verb).Trim().ToLowerInvariant()) {
        'list' {
            $roster = Read-OrchAgentRoster $Root
            $stop = Get-OrchAgentStopInfo $Root
            $thread = ([string]$roster.thread).Trim()
            $lines = @()
            if ([string]::IsNullOrWhiteSpace($thread)) { $lines += 'thread=(none)' } else { $lines += "thread=$thread" }
            if (@($roster.all).Count -eq 0) { $lines += '(no agents)' } else {
                $lines += 'address kind role lab'
                foreach ($entry in @($roster.all)) {
                    $lines += "$($entry.address) $($entry.kind) $($entry.role) $($entry.lab)"
                }
            }
            if ($stop.Stopped) {
                $lines += "stop=stopped reason=$($stop.Reason) since=$($stop.Since)"
            } else {
                $lines += 'stop=running'
            }
            $data = [ordered]@{
                thread = $thread; agents = @($roster.agents); claude = @($roster.claude); all = @($roster.all)
                stopped = [bool]$stop.Stopped; reason = [string]$stop.Reason; since = [string]$stop.Since
                path = (Get-OrchAgentRosterPath $Root)
            }
            return (New-OrchOutput $lines $data)
        }
        'add' {
            $address = (Require-OrchOpt $parsed 'address').Trim()
            $role = [string](Require-OrchOpt $parsed 'role')
            $kind = Get-OrchOpt $parsed 'kind'
            if ([string]::IsNullOrWhiteSpace($kind)) { $kind = 'agent' }
            $kind = $kind.Trim().ToLowerInvariant()
            if ($kind -notin @('agent', 'claude')) { Throw-Orch 3 'usage: -Kind must be agent|claude' }
            if ([string]::IsNullOrWhiteSpace($address)) { Throw-Orch 3 'usage: -Address is required' }
            $roster = Read-OrchAgentRoster $Root
            $labOpt = Get-OrchOpt $parsed 'lab'
            $lab = ''
            if ($null -ne $labOpt) {
                $lab = [string]$labOpt
            } else {
                foreach ($existing in @($roster.all)) {
                    if ([string]::Equals([string]$existing.address, $address, [StringComparison]::OrdinalIgnoreCase)) {
                        $lab = [string]$existing.lab
                        break
                    }
                }
            }
            $newAgents = @()
            $newClaude = @()
            foreach ($existing in @($roster.all)) {
                if ([string]::Equals([string]$existing.address, $address, [StringComparison]::OrdinalIgnoreCase)) { continue }
                if ([string]$existing.kind -eq 'claude') { $newClaude += $existing } else { $newAgents += $existing }
            }
            $entry = [pscustomobject]@{ address = $address; role = $role; kind = $kind; lab = $lab }
            if ($kind -eq 'claude') { $newClaude += $entry } else { $newAgents += $entry }
            $payload = [ordered]@{
                version = 1; thread = [string]$roster.thread
                agents = @($newAgents); claude = @($newClaude)
            }
            $dir = Get-OrchAgentsDir $Root
            if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
            $path = Get-OrchAgentRosterPath $Root
            $json = ConvertTo-Json -InputObject $payload -Depth 8
            Write-OrchTextAtomic -Path $path -Text ($json + "`n")
            $data = [ordered]@{
                address = $address; role = $role; kind = $kind; lab = $lab
                path = $path; thread = [string]$roster.thread; agents = @($newAgents); claude = @($newClaude)
            }
            return (New-OrchOutput "added $address kind=$kind" $data)
        }
        'stop' {
            $reason = [string](Require-OrchOpt $parsed 'reason')
            $path = Set-OrchAgentStop -Root $Root -Reason $reason
            $info = Get-OrchAgentStopInfo -Root $Root
            $data = [ordered]@{
                stopped = [bool]$info.Stopped; reason = [string]$info.Reason
                since = [string]$info.Since; path = $path
            }
            return (New-OrchOutput "stopped: $reason" $data)
        }
        'start' {
            $cleared = Clear-OrchAgentStop -Root $Root
            $info = Get-OrchAgentStopInfo -Root $Root
            $text = 'started: no stop flag'
            if ($cleared) { $text = 'started: stop flag cleared' }
            if ($info.Stopped) { $text = "$text; still stopped: $($info.Reason)" }
            $data = [ordered]@{
                cleared = [bool]$cleared; stopped = [bool]$info.Stopped
                reason = [string]$info.Reason; since = [string]$info.Since
            }
            return (New-OrchOutput $text $data)
        }
        'tick' {
            if (-not (Test-Path function:Invoke-OrchAgentTick)) {
                Throw-Orch 3 'usage: agents tick is not loaded'
            }
            return (Invoke-OrchAgentTick $Root)
        }
        default { Throw-Orch 3 "usage: unknown agents command '$Verb'" }
    }
}
