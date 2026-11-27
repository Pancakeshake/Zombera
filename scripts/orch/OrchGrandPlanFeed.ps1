# OrchGrandPlanFeed.ps1 - bounded progress feed into the Grand Orchestrator.
# Reads only the newest messages of each orchestrated chat, keeps a per-chat cursor and
# uses the existing sourceId dedupe. Agent text never becomes user.say or approval.
# Windows PowerShell 5.1 only.

$script:OrchGrandPlanFeedTail = 60
$script:OrchGrandPlanFeedTextMax = 360

function Test-OrchGrandPlanFeedMessage {
    param($Message)
    if ($null -eq $Message) { return $false }
    $from = ([string]$Message.from).ToLowerInvariant()
    if ($from -notin @('deepseek', 'claude', 'codex')) { return $false }
    $hasText = -not [string]::IsNullOrWhiteSpace([string]$Message.text)
    $hasMedia = $false
    foreach ($mediaItem in @($Message.media)) {
        if ($null -ne $mediaItem) { $hasMedia = $true; break }
    }
    if (-not $hasText -and -not $hasMedia) { return $false }
    if ($from -ne 'codex') { return $true }
    $channel = ([string]$Message.channel).ToLowerInvariant()
    $recipient = ([string]$Message.recipient).ToLowerInvariant()
    if ($channel -in @('analysis', 'reasoning', 'tool', 'tool_call', 'thinking', 'hidden')) { return $false }
    if ($recipient -and $recipient -notin @('all', 'user')) { return $false }
    # Final visible answers are useful even with no channel; intermediate progress must be
    # explicitly public/commentary. Analysis/tool items never reach this point.
    if ([bool]$Message.final) { return $true }
    return ($channel -in @('public', 'commentary'))
}

function Get-OrchGrandPlanFeedCandidates {
    param([string] $Root, $Rows, $Cursor)
    $base = Get-OrchThreadsRoot $Root
    if (-not [IO.Directory]::Exists($base)) { return @() }
    $candidates = @()
    $nextCursor = @{}
    if ($null -ne $Cursor -and $null -ne $Cursor.PSObject.Properties['feed']) {
        foreach ($p in @($Cursor.feed.PSObject.Properties)) { $nextCursor[[string]$p.Name] = [string]$p.Value }
    }
    foreach ($dir in @([IO.Directory]::GetDirectories($base))) {
        $name = [IO.Path]::GetFileName($dir)
        if ($name -eq 'grandplan') { continue }
        if ($name -notmatch $script:OrchThreadNamePattern) { continue }
        $tail = @(Read-OrchThreadMessagesTail -Root $Root -Name $name -Last $script:OrchGrandPlanFeedTail)
        if ($tail.Count -eq 0) { continue }
        $title = Get-OrchThreadTitle $Root $name $Rows
        $lastId = [string]$tail[$tail.Count - 1].id
        $lastCursor = ''
        if ($nextCursor.ContainsKey($name)) { $lastCursor = [string]$nextCursor[$name] }
        $startAt = 0
        if (-not [string]::IsNullOrWhiteSpace($lastCursor)) {
            for ($i = 0; $i -lt $tail.Count; $i++) {
                if ([string]$tail[$i].id -eq $lastCursor) { $startAt = $i + 1; break }
            }
        }
        for ($i = $startAt; $i -lt $tail.Count; $i++) {
            $m = $tail[$i]
            if (-not (Test-OrchGrandPlanFeedMessage $m)) { continue }
            $provider = ([string]$m.from).ToLowerInvariant()
            $snippet = [string]$m.text
            if ($snippet.Length -gt $script:OrchGrandPlanFeedTextMax) { $snippet = $snippet.Substring(0, $script:OrchGrandPlanFeedTextMax).TrimEnd() + '...' }
            $candidates += [pscustomobject]@{
                SourceId = 'thread:' + [string]$m.id
                Provider = $provider; SourceChat = $name; SourceTitle = $title
                SourceUtc = [string]$m.utc; Text = $snippet
                Ref = $name; RunDir = [string]$m.runDir; Media = @($m.media)
                Final = [bool]$m.final
            }
        }
        $nextCursor[$name] = $lastId
    }
    $ordered = @($candidates | Sort-Object @{ Expression = { [string]$_.SourceUtc } }, @{ Expression = { [string]$_.SourceId } })
    return [pscustomobject]@{ Candidates = @($ordered); Cursor = $nextCursor }
}

function Add-OrchGrandPlanFeed {
    param([string] $Root, $Candidates)
    $added = 0
    foreach ($c in @($Candidates)) {
        if ($null -eq $c) { continue }
        $snippet = ([string]$c.Text) -replace '\s+', ' '
        $snippet = $snippet.Trim()
        if ($snippet.Length -gt $script:OrchGrandPlanFeedTextMax) { $snippet = $snippet.Substring(0, $script:OrchGrandPlanFeedTextMax) }
        $label = [string]$c.SourceTitle
        if ([string]::IsNullOrWhiteSpace($label)) { $label = [string]$c.SourceChat }
        $text = $label + ' · ' + [string]$c.Provider
        if (-not [string]::IsNullOrWhiteSpace($snippet)) { $text += ': ' + $snippet }
        $extra = @{
            kind = 'feed'; provider = [string]$c.Provider
            sourceChat = [string]$c.SourceChat; sourceTitle = [string]$c.SourceTitle
            sourceUtc = [string]$c.SourceUtc; final = [bool]$c.Final
            media = @($c.Media)
        }
        if (-not [string]::IsNullOrWhiteSpace([string]$c.RunDir)) { $extra['runDir'] = [string]$c.RunDir }
        $r = Add-OrchThreadSystem -Root $Root -Name 'grandplan' -Text $text -SourceId ([string]$c.SourceId) `
            -Ref ([string]$c.Ref) -Extra $extra -DedupeLast 200
        if ([bool]$r.Added) { $added++ }
    }
    return $added
}
