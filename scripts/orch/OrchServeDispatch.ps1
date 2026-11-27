# OrchServeDispatch.ps1 - the dashboard's dispatch inbox: data files, never a launch.
# A request is only queued here; GrandPlan picks it up (orch dispatch list/take).
# Windows PowerShell 5.1 only.

function Get-OrchDispatchInboxPath {
    param([string] $Root)
    # The brief names this path literally under the orch StateRoot.
    return (Join-Path (Join-Path (Join-Path (Join-Path $Root 'artifacts') 'orch') 'dispatch') 'inbox')
}

function Get-OrchDispatchText60 {
    param([string] $Text)
    $text = [string]$Text
    if ($text.Length -gt 60) { return $text.Substring(0, 60) }
    return $text
}

function ConvertTo-OrchDispatchRecord {
    param([string] $Path)
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop
    } catch { return $null }
    $name = [IO.Path]::GetFileNameWithoutExtension($Path)
    $state = 'new'
    if ((Test-OrchProp $obj 'state') -and -not [string]::IsNullOrWhiteSpace([string]$obj.state)) { $state = [string]$obj.state }
    $retry = ''
    if (Test-OrchProp $obj 'retryOf') { $retry = [string]$obj.retryOf }
    $takenBy = ''
    if (Test-OrchProp $obj 'takenBy') { $takenBy = [string]$obj.takenBy }
    $takenUtc = ''
    if (Test-OrchProp $obj 'takenUtc') { $takenUtc = [string]$obj.takenUtc }
    return [pscustomobject]@{
        id = $name; agent = [string]$obj.agent; text = [string]$obj.text
        utc = [string]$obj.utc; state = $state; retryOf = $retry
        takenBy = $takenBy; takenUtc = $takenUtc; path = $Path
    }
}

# Read-only. Missing or unreadable files are skipped, never repaired here.
function Get-OrchDispatchInbox {
    param([string] $Root)
    $dir = Get-OrchDispatchInboxPath $Root
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    $out = @()
    try { $files = @([IO.Directory]::GetFiles($dir, '*.json') | Sort-Object) } catch { return @() }
    foreach ($f in $files) {
        $rec = ConvertTo-OrchDispatchRecord $f
        if ($null -ne $rec) { $out += $rec }
    }
    return @($out)
}

function Get-OrchDispatchSummary {
    param([string] $Root)
    $all = @(Get-OrchDispatchInbox $Root)
    $new = @($all | Where-Object { [string]$_.state -eq 'new' })
    $rows = @()
    foreach ($d in $new) {
        $rows += [ordered]@{ id = [string]$d.id; agent = [string]$d.agent; text = (Get-OrchDispatchText60 $d.text) }
    }
    return [ordered]@{ inboxNew = $new.Count; new = @($rows) }
}

# A dispatch is a JSON data file plus one dispatch.request event. No text is executed.
function Write-OrchDispatchRequest {
    param([string] $Root, [string] $Agent, [string] $Text, [string] $Actor, [string] $RetryOf = '')
    Require-OrchActor $Actor
    if ($Agent -notin @('deepseek', 'claude')) { Throw-Orch 3 'usage: dispatch agent must be deepseek|claude' }
    if ([string]::IsNullOrWhiteSpace($Text)) { Throw-Orch 3 'usage: dispatch text is required' }
    if ($Text.Length -gt 4000) { Throw-Orch 3 'usage: dispatch text is limited to 4000 characters' }
    $work = {
        param($state, $events)
        $dir = Get-OrchDispatchInboxPath $Root
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff', [Globalization.CultureInfo]::InvariantCulture)
        $n = 1
        foreach ($f in @([IO.Directory]::GetFiles($dir, "$stamp-*.json"))) {
            $base = [IO.Path]::GetFileNameWithoutExtension($f)
            $dash = $base.LastIndexOf('-')
            if ($dash -lt 0) { continue }
            $parsed = 0
            if ([int]::TryParse($base.Substring($dash + 1), [ref]$parsed) -and $parsed -ge $n) { $n = $parsed + 1 }
        }
        $id = "$stamp-$n"
        $path = Join-Path $dir ($id + '.json')
        $utc = Get-OrchUtc
        $record = [ordered]@{ id = $id; agent = $Agent; text = $Text; utc = $utc; state = 'new' }
        if (-not [string]::IsNullOrWhiteSpace($RetryOf)) { $record.retryOf = $RetryOf }
        Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $record -Depth 6) + "`n")
        $rel = 'artifacts\orch\dispatch\inbox\' + $id + '.json'
        $draft = [ordered]@{ cmd = 'dispatch.request'; id = $id; agent = $Agent; text = $Text; file = $rel; state = 'new' }
        if (-not [string]::IsNullOrWhiteSpace($RetryOf)) { $draft.retryOf = $RetryOf }
        return $draft
    }.GetNewClosure()
    $result = Invoke-OrchMutation -Root $Root -Actor $Actor -Build $work
    $id = [string]$result.Event.id
    $rel = [string]$result.Event.file
    return [pscustomobject]@{
        Id = $id; Path = (Join-Path $Root $rel); Event = $result.Event
    }
}

function Invoke-OrchDispatchList {
    param([string] $Root)
    $all = @(Get-OrchDispatchInbox $Root)
    $lines = @()
    if ($all.Count -eq 0) { $lines += '(no dispatch requests)' }
    foreach ($d in $all) {
        $retry = ''
        if (-not [string]::IsNullOrWhiteSpace([string]$d.retryOf)) { $retry = ' retryOf=' + [string]$d.retryOf }
        $lines += "$($d.id) state=$($d.state) agent=$($d.agent)$retry $(Get-OrchDispatchText60 $d.text)"
    }
    return (New-OrchOutput $lines ([ordered]@{ inbox = @($all) }))
}

function Invoke-OrchDispatchTake {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $id = Get-OrchOpt $Parsed 'id'
    if ([string]::IsNullOrWhiteSpace($id)) { $id = Get-OrchPositional $Parsed 0 '<id>' }
    $id = Require-OrchValue $id '<id>'
    if ($id -notmatch '^[0-9]{8}-[0-9]{9}-[0-9]+$') {
        Throw-Orch 3 'usage: dispatch id looks like yyyyMMdd-HHmmssfff-n'
    }
    $work = {
        param($state, $events)
        $path = Join-Path (Get-OrchDispatchInboxPath $Root) ($id + '.json')
        if (-not [IO.File]::Exists($path)) { Throw-Orch 2 "refused: dispatch '$id' was not found" }
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        $current = 'new'
        if (Test-OrchProp $obj 'state') { $current = [string]$obj.state }
        if ($current -ne 'new') { Throw-Orch 2 "refused: dispatch '$id' is already $current" }
        $obj | Add-Member -NotePropertyName state -NotePropertyValue 'taken' -Force
        $obj | Add-Member -NotePropertyName takenBy -NotePropertyValue $Actor -Force
        $obj | Add-Member -NotePropertyName takenUtc -NotePropertyValue (Get-OrchUtc) -Force
        Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $obj -Depth 8) + "`n")
        return [ordered]@{ cmd = 'dispatch.take'; id = $id; state = 'taken' }
    }.GetNewClosure()
    $result = Invoke-OrchMutation -Root $Root -Actor $Actor -Build $work
    return (New-OrchOutput "dispatch taken $id by $Actor" ([ordered]@{ id = $id; state = 'taken'; actor = $Actor; event = $result.Event }))
}

function Invoke-OrchDispatchCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root, [string] $Actor)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ([string]$Verb) {
        # T18: the chat-reuse dispatcher. The old inbox verbs stay below.
        'suggest' { return (Invoke-OrchDispatchSuggest $parsed $Root) }
        'send' { return (Invoke-OrchDispatchSend $parsed $Root $Actor) }
        'compare' { return (Invoke-OrchDispatchCompare $parsed $Root) }
        'history' { return (Invoke-OrchDispatchHistory $parsed $Root) }
        'list' { return (Invoke-OrchDispatchList $Root) }
        'take' { return (Invoke-OrchDispatchTake $parsed $Root $Actor) }
        default { Throw-Orch 3 "usage: unknown dispatch command '$Verb'" }
    }
}
