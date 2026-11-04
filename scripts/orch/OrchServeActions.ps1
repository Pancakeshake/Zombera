# OrchServeActions.ps1 - the fixed dashboard action table. No shell and no free-form command.
# Each action uses the existing orch functions (store lock, events, holds, dispatch inbox)
# and appends its event with actor=user-dashboard.
# Windows PowerShell 5.1 only.

function New-OrchServeParsed {
    param([string[]] $Positionals = @(), [hashtable] $Options = @{})
    return [pscustomobject]@{ Positionals = @($Positionals); Options = $Options }
}

function Invoke-OrchServeClick {
    param([string] $Words, [string] $Action, [string] $Root)
    # SAFETY 3: record the user's own button press. The words are a fixed label from
    # this script, never a string supplied by the request.
    $parsed = New-OrchServeParsed @() @{ words = $Words; action = $Action }
    return (Invoke-UserClick $parsed $Root 'user-dashboard')
}

function Invoke-OrchServePause {
    param([string] $Root)
    $actor = 'user-dashboard'
    $click = Invoke-OrchServeClick 'Pause all' 'pause' $Root
    $set = @()
    $already = @()
    foreach ($name in @('bridge-launch', 'blender', 'commits')) {
        $state = (Get-OrchReadState $Root).State
        if (Test-OrchHoldSet $state $name) { $already += $name; continue }
        try {
            $parsed = New-OrchServeParsed @($name) @{ reason = 'paused from dashboard' }
            $null = Invoke-HoldSet $parsed $Root $actor
            $set += $name
        } catch {
            if ($_.Exception.Message -match 'already set') { $already += $name }
            else { throw }
        }
    }
    $after = (Get-OrchReadState $Root).State
    return [ordered]@{
        ok = $true; action = 'pause'; actor = $actor
        set = @($set); already = @($already); clickSeq = [int]$click.Data.seq
        holds = @($after.holds); note = 'stops new runs; running ones finish'
    }
}

function Invoke-OrchServeResume {
    param([string] $Root)
    $actor = 'user-dashboard'
    $click = Invoke-OrchServeClick 'Resume' 'resume' $Root
    $state = (Get-OrchReadState $Root).State
    $cleared = @()
    $kept = @()
    foreach ($h in @($state.holds)) {
        $name = [string]$h.name
        if ([string]$h.actor -ceq $actor) {
            try {
                # The hold this dashboard set is lifted by the user.click recorded above.
                $parsed = New-OrchServeParsed @($name) @{ userseq = [string]$click.Data.seq }
                $null = Invoke-HoldClear $parsed $Root $actor
                $cleared += $name
            } catch {
                if ($_.Exception.Message -notmatch 'not set') { throw }
            }
        } else {
            $kept += [ordered]@{ name = $name; actor = [string]$h.actor; reason = [string]$h.reason }
        }
    }
    $keptText = (@($kept | ForEach-Object { "$($_.name) (set by $($_.actor))" }) -join ', ')
    $after = (Get-OrchReadState $Root).State
    return [ordered]@{
        ok = $true; action = 'resume'; actor = $actor; clickSeq = [int]$click.Data.seq
        cleared = @($cleared); kept = @($kept); keptText = $keptText; holds = @($after.holds)
    }
}

function Invoke-OrchServeDispatch {
    param($Body, [string] $Root)
    $agent = ([string]$Body.agent).ToLowerInvariant()
    $text = [string]$Body.text
    # SAFETY 3: text is stored as data. It is never passed to a shell or launcher.
    if ($agent -notin @('deepseek', 'claude')) { Throw-Orch 3 'dispatch: agent must be deepseek|claude' }
    if ([string]::IsNullOrWhiteSpace($text)) { Throw-Orch 3 'dispatch: text is required' }
    if ($text.Length -gt 4000) { Throw-Orch 3 'dispatch: text is limited to 4000 characters' }
    $written = Write-OrchDispatchRequest -Root $Root -Agent $agent -Text $text -Actor 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'dispatch'; id = $written.Id; agent = $agent
        queued = $true; message = 'queued for GrandPlan'; file = $written.Path
    }
}

# Resolve a retry name against the known run folders, never by joining request text.
function Resolve-OrchServeRetryRun {
    param([string] $Run, [string] $Root)
    if ([string]::IsNullOrWhiteSpace($Run)) { Throw-Orch 3 'retry: run is required' }
    # A run folder name is timestamp-pid only. Reject any path shape, including ..\
    if ($Run -notmatch '^\d{8}-\d{6}-\d+$') { Throw-Orch 3 'retry: run must be a run folder name' }
    $folder = $null
    foreach ($candidate in @(Get-OrchUsageRunFolders $Root)) {
        if ([IO.Path]::GetFileName([string]$candidate) -ceq $Run) { $folder = [string]$candidate; break }
    }
    if ($null -eq $folder) { Throw-Orch 3 "retry: run '$Run' is not a known run" }
    $meta = Get-OrchUsageRunMeta $folder
    if ($meta.HasSummary -and $null -eq $meta.Exit) { Throw-Orch 2 "retry: run '$Run' has no exit code" }
    if ($meta.HasSummary -and [int]$meta.Exit -eq 0) { Throw-Orch 2 "retry: run '$Run' completed" }
    if (-not $meta.HasSummary -and (Test-OrchUsageLiveMarker $meta.Pid 'Invoke-DeepSeek')) {
        Throw-Orch 2 "retry: run '$Run' is still running"
    }
    $now = Get-Date
    $when = $meta.Start
    if ($when -eq [DateTime]::MinValue) {
        try { $when = ([IO.DirectoryInfo]$folder).LastWriteTime } catch { $when = $now }
    }
    if (-not $meta.HasSummary -and $when -lt $now.AddHours(-24)) {
        Throw-Orch 2 "retry: run '$Run' is not listed as stopped"
    }
    if ($meta.HasSummary -and $when -lt $now.AddHours(-12)) {
        Throw-Orch 2 "retry: run '$Run' is not listed as failed"
    }
    return [pscustomobject]@{ Folder = $folder; Meta = $meta }
}

function Invoke-OrchServeRetry {
    param($Body, [string] $Root)
    $run = [string]$Body.run
    $resolved = Resolve-OrchServeRetryRun $run $Root
    $text = Read-OrchUsageFirstLine (Join-Path $resolved.Folder 'task.txt') 4000
    if ([string]::IsNullOrWhiteSpace($text)) { $text = 'retry of ' + $run }
    $written = Write-OrchDispatchRequest -Root $Root -Agent 'deepseek' -Text $text -RetryOf $run -Actor 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'retry'; id = $written.Id; run = $run; agent = 'deepseek'
        queued = $true; message = 'queued for GrandPlan'; text = $text; file = $written.Path
    }
}

function Invoke-OrchServeDecideAnswer {
    param($Body, [string] $Root)
    $id = [string]$Body.id
    if ([string]::IsNullOrWhiteSpace($id)) { Throw-Orch 3 'decisions: id is required' }
    if (-not (Test-OrchProp $Body 'words')) { Throw-Orch 3 'decisions: typed words are required; a button alone cannot answer' }
    $words = [string]$Body.words
    if ([string]::IsNullOrWhiteSpace($words)) { Throw-Orch 3 'decisions: typed words are required; a button alone cannot answer' }
    if ($words.Length -gt 4000) { Throw-Orch 3 'decisions: words are limited to 4000 characters' }
    $say = Invoke-UserSay (New-OrchServeParsed @() @{ words = $words; chat = 'dashboard-decisions' }) $Root 'user-dashboard'
    $userSeq = [int]$say.Data.seq
    $answer = Invoke-DecideAnswer (New-OrchServeParsed @($id) @{ userseq = [string]$userSeq }) $Root 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'decide-answer'; id = $id; userSeq = $userSeq
        words = $words; text = [string]$answer.Text
    }
}

function Invoke-OrchServeRefresh {
    param([string] $Root)
    $now = Get-Date
    if ($script:OrchServeLastRefresh -ne [DateTime]::MinValue -and
        ($now - $script:OrchServeLastRefresh).TotalSeconds -lt 5) {
        return [ordered]@{ ok = $true; action = 'refresh'; result = 'throttled' }
    }
    $written = Update-OrchServePage $Root
    $script:OrchServeLastRefresh = $now
    return [ordered]@{
        ok = $true; action = 'refresh'; result = 'refreshed'; bytes = $written.Bytes
        path = $written.Path; generatedUtc = (Get-OrchUtc)
    }
}

function Invoke-OrchServeAction {
    param([string] $Action, $Body, [string] $Root)
    # SAFETY 3: a fixed action list. Nothing here reads a command, path or script from
    # the request; unknown names are rejected before any store call.
    # SAFETY 4: no action starts the editor, kills a process or deletes a file.
    switch ([string]$Action) {
        'pause' { return (Invoke-OrchServePause $Root) }
        'resume' { return (Invoke-OrchServeResume $Root) }
        'dispatch' { return (Invoke-OrchServeDispatch $Body $Root) }
        'retry' { return (Invoke-OrchServeRetry $Body $Root) }
        'decide-answer' { return (Invoke-OrchServeDecideAnswer $Body $Root) }
        'refresh' { return (Invoke-OrchServeRefresh $Root) }
        default { Throw-Orch 3 "unknown action '$Action'" }
    }
}
