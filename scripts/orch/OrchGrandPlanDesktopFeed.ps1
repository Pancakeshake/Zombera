# OrchGrandPlanDesktopFeed.ps1 - desktop chat rows -> bounded GrandPlan feed candidates.
# Consumes ALREADY discovered normalized rows (row.messages) from Get-OrchThreadRows /
# Get-OrchChatRows. It never scans rollouts, transcripts or the media filesystem for
# message text, and it never writes the feed or its cursor itself.
#
# Contract with the existing owner:
#   $d = Get-OrchGrandPlanDesktopFeedCandidates -Root $Root -Rows $rows -Cursor $cursor
#   $n = Add-OrchGrandPlanFeed -Root $Root -Candidates @($d.Candidates)
#   $feed = Merge-OrchGrandPlanDesktopFeedCursor -FeedCursor $feed -DesktopCursor $d.DesktopCursor
#   Write-OrchGrandPlanCursor -Root $Root -LastEventSeq $maxSeq -Feed $feed
# Persist the cursor only after Add-OrchGrandPlanFeed returns without throwing.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Test-OrchGrandPlanFeedMessage)) {
    . (Join-Path $PSScriptRoot 'OrchGrandPlanFeed.ps1')
}
if (-not (Test-Path function:Get-OrchLiveRepoRoot)) {
    . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1')
}
if (-not (Test-Path function:Test-OrchChatMediaId)) {
    . (Join-Path $PSScriptRoot 'OrchChatMedia.ps1')
}

$script:OrchGrandPlanDesktopMaxRows = 60
$script:OrchGrandPlanDesktopMaxMessages = 12
$script:OrchGrandPlanDesktopMaxCandidates = 200
$script:OrchGrandPlanDesktopMaxMedia = 4
$script:OrchGrandPlanDesktopMaxMediaChecks = 128
$script:OrchGrandPlanDesktopMaxText = 360
$script:OrchGrandPlanDesktopMaxCursorSessions = 64
$script:OrchGrandPlanDesktopCursorPrefix = 'desktop:'
$script:OrchGrandPlanDesktopPrunedBeforeKey = 'desktop!prunedBeforeUtc'
$script:OrchGrandPlanDesktopNamePattern = '^[a-z0-9][a-z0-9-]{0,39}$'
$script:OrchGrandPlanDesktopProviders = @('codex', 'claude', 'deepseek')

function Get-OrchGrandPlanDesktopValue {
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

function Get-OrchGrandPlanDesktopProvider {
    param($Row)
    foreach ($field in @('carrier', 'driver', 'kind')) {
        $value = ([string](Get-OrchGrandPlanDesktopValue $Row $field '')).ToLowerInvariant()
        if ($value -in $script:OrchGrandPlanDesktopProviders) { return $value }
    }
    return ''
}

function Test-OrchGrandPlanDesktopUnderRepo {
    param([string] $Path, [string] $RepoRoot)
    if ([string]::IsNullOrWhiteSpace($Path) -or [string]::IsNullOrWhiteSpace($RepoRoot)) { return $false }
    try { $p = [IO.Path]::GetFullPath($Path).TrimEnd('\') } catch { $p = ([string]$Path).TrimEnd('\') }
    $root = ([string]$RepoRoot).TrimEnd('\')
    return ($p.Equals($root, [StringComparison]::OrdinalIgnoreCase) -or
        $p.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase))
}

function Copy-OrchGrandPlanDesktopMap {
    param($Node)
    $map = [ordered]@{}
    if ($null -eq $Node) { return $map }
    if ($Node -is [System.Collections.IDictionary]) {
        foreach ($key in @($Node.Keys)) { $map[[string]$key] = [string]$Node[$key] }
        return $map
    }
    foreach ($p in @($Node.PSObject.Properties)) { $map[[string]$p.Name] = [string]$p.Value }
    return $map
}

function Get-OrchGrandPlanDesktopCursorFeed {
    param($Cursor)
    if ($null -eq $Cursor) { return $null }
    if ($Cursor -is [System.Collections.IDictionary]) {
        if ($Cursor.Contains('feed')) { return $Cursor['feed'] }
        return $null
    }
    $p = $Cursor.PSObject.Properties['feed']
    if ($null -ne $p) { return $p.Value }
    return $null
}

function Get-OrchGrandPlanDesktopText {
    param([string] $Text, [int] $Max)
    $t = ([string]$Text).Replace([string][char]0, '').Trim()
    if ($t.Length -gt $Max) { $t = $t.Substring(0, $Max).TrimEnd() + '...' }
    return $t
}

function ConvertTo-OrchGrandPlanDesktopStamp {
    param($Value)
    if ($Value -is [DateTime]) { return ([DateTime]$Value).ToUniversalTime() }
    $text = [string]$Value
    if ([string]::IsNullOrWhiteSpace($text)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse($text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

function Format-OrchGrandPlanDesktopStamp {
    param([DateTime] $Value)
    if ($Value -eq [DateTime]::MinValue) { return '' }
    return $Value.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function New-OrchGrandPlanDesktopPlaceholder {
    param([string] $Reason, [string] $Alt = '', [long] $Bytes = 0, [string] $Mime = '')
    return [ordered]@{
        id = ''; kind = 'image'; placeholder = $true
        reason = (Get-OrchGrandPlanDesktopText $Reason 40)
        mime = (Get-OrchGrandPlanDesktopText $Mime 40); bytes = [long]$Bytes
        alt = (Get-OrchGrandPlanDesktopText $Alt 200); caption = ''
        source = ''; sourceKind = ''
    }
}

# Media is metadata only. Existing staged rows already contain the opaque content hash;
# this helper re-validates the id shape, the bounded registered metadata and the blob
# length. It never resolves a raw path/URL and never reads image bytes.
function Get-OrchGrandPlanDesktopMedia {
    param([string] $Root, $Media, $Budget)
    $out = @()
    $raw = @($Media)
    $limit = [Math]::Min($raw.Count, ($script:OrchGrandPlanDesktopMaxMedia * 4))
    for ($i = 0; $i -lt $limit; $i++) {
        if ($out.Count -ge $script:OrchGrandPlanDesktopMaxMedia) { break }
        $item = $raw[$i]
        if ($null -eq $item) { continue }
        $alt = [string](Get-OrchGrandPlanDesktopValue $item 'alt' '')
        $isPlaceholder = [bool](Get-OrchGrandPlanDesktopValue $item 'placeholder' $false)
        if ($isPlaceholder) {
            $reason = [string](Get-OrchGrandPlanDesktopValue $item 'reason' 'missing')
            if ([string]::IsNullOrWhiteSpace($reason)) { $reason = 'missing' }
            $phBytes = [long](Get-OrchGrandPlanDesktopValue $item 'bytes' 0)
            $phMime = [string](Get-OrchGrandPlanDesktopValue $item 'mime' '')
            $out += (New-OrchGrandPlanDesktopPlaceholder $reason $alt $phBytes $phMime)
            continue
        }
        $id = ([string](Get-OrchGrandPlanDesktopValue $item 'id' '')).ToLowerInvariant()
        if (-not (Test-OrchChatMediaId $id)) {
            $out += (New-OrchGrandPlanDesktopPlaceholder 'unregistered' $alt 0 '')
            continue
        }
        if ($null -eq $Budget -or [int]$Budget.Remaining -le 0) {
            $out += (New-OrchGrandPlanDesktopPlaceholder 'unverified' $alt 0 '')
            continue
        }
        $Budget.Remaining = [int]$Budget.Remaining - 1
        $meta = $null
        if (Test-Path function:Get-OrchChatMediaMeta) {
            $meta = Get-OrchChatMediaMeta -Root $Root -Id $id
        }
        if ($null -eq $meta) {
            $out += (New-OrchGrandPlanDesktopPlaceholder 'unregistered' $alt 0 '')
            continue
        }
        $metaId = ([string](Get-OrchGrandPlanDesktopValue $meta 'id' '')).ToLowerInvariant()
        $mime = [string](Get-OrchGrandPlanDesktopValue $meta 'mime' '')
        $ext = [string](Get-OrchGrandPlanDesktopValue $meta 'ext' '')
        $bytes = [long](Get-OrchGrandPlanDesktopValue $meta 'bytes' 0)
        if ($metaId -ne $id -or $mime -notin @('image/png', 'image/jpeg', 'image/webp', 'image/gif') -or
            $ext -notin @('png', 'jpg', 'webp', 'gif') -or $bytes -le 0 -or $bytes -gt (4 * 1024 * 1024)) {
            $out += (New-OrchGrandPlanDesktopPlaceholder 'unsupported' $alt $bytes $mime)
            continue
        }
        $blob = Get-OrchChatMediaBlobPath -Root $Root -Id $id -Ext $ext
        $blobDir = Get-OrchChatMediaBlobDir -Root $Root
        if (-not (Test-OrchChatMediaRealPath $blob $blobDir) -or -not [IO.File]::Exists($blob)) {
            $out += (New-OrchGrandPlanDesktopPlaceholder 'missing' $alt $bytes $mime)
            continue
        }
        $length = [long]([IO.FileInfo]$blob).Length
        if ($length -ne $bytes) {
            $out += (New-OrchGrandPlanDesktopPlaceholder 'mismatch' $alt $bytes $mime)
            continue
        }
        $out += [ordered]@{
            id = $id; kind = 'image'; placeholder = $false; reason = ''
            mime = $mime; bytes = $bytes
            alt = (Get-OrchGrandPlanDesktopText ([string](Get-OrchGrandPlanDesktopValue $meta 'alt' $alt)) 200)
            caption = (Get-OrchGrandPlanDesktopText ([string](Get-OrchGrandPlanDesktopValue $meta 'caption' '')) 300)
            source = (Get-OrchGrandPlanDesktopText ([string](Get-OrchGrandPlanDesktopValue $meta 'source' '')) 40)
            sourceKind = (Get-OrchGrandPlanDesktopText ([string](Get-OrchGrandPlanDesktopValue $meta 'sourceKind' '')) 40)
        }
    }
    return @($out)
}

# Reuse the existing privacy gate for every text-bearing message. An image-only public
# update is additionally accepted only through the same codex gate with a probe text, so
# no analysis/tool/private item can slip through because its text is empty.
function Test-OrchGrandPlanDesktopVisibleMessage {
    param($Message, [string] $Provider, [int] $MediaCount)
    if ($null -eq $Message) { return $false }
    $from = ([string](Get-OrchGrandPlanDesktopValue $Message 'from' '')).ToLowerInvariant()
    if ($from -ne $Provider) { return $false }
    $text = [string](Get-OrchGrandPlanDesktopValue $Message 'text' '')
    if (-not [string]::IsNullOrWhiteSpace($text)) {
        return [bool](Test-OrchGrandPlanFeedMessage $Message)
    }
    if ($Provider -ne 'codex' -or $MediaCount -le 0) { return $false }
    $probe = [pscustomobject]@{
        from = 'codex'; text = '[image]'
        channel = [string](Get-OrchGrandPlanDesktopValue $Message 'channel' '')
        recipient = [string](Get-OrchGrandPlanDesktopValue $Message 'recipient' '')
        final = [bool](Get-OrchGrandPlanDesktopValue $Message 'final' $false)
    }
    return [bool](Test-OrchGrandPlanFeedMessage $probe)
}

function Add-OrchGrandPlanDesktopSkip {
    param($List, $Counts, [string] $Reason, $Row, [string] $MessageId = '')
    $Counts['Skipped'] = [int]$Counts['Skipped'] + 1
    $key = 'Skipped' + $Reason
    if ($Counts.Contains($key)) { $Counts[$key] = [int]$Counts[$key] + 1 }
    else { $Counts[$key] = 1 }
    if ($null -ne $List -and $List.Count -lt 20) {
        $List.Add([pscustomobject]@{
            Reason = $Reason
            SessionId = [string](Get-OrchGrandPlanDesktopValue $Row 'sessionId' '')
            MessageId = [string]$MessageId
            SourceChat = [string](Get-OrchGrandPlanDesktopValue $Row 'name' '')
        }) | Out-Null
    }
}

# Read-only candidate builder. Returns candidates compatible with Add-OrchGrandPlanFeed,
# a full feed cursor map (existing local keys preserved), and the desktop-only keys.
function Get-OrchGrandPlanDesktopFeedCandidates {
    param([string] $Root, $Rows, $Cursor = $null, [int] $MaxCursorSessions = 0)
    $counts = [ordered]@{
        AvailableRows = 0; Rows = 0; RowsWithMessages = 0; Messages = 0
        Candidates = 0; Deduped = 0; Media = 0; Skipped = 0; Truncated = $false
        PrunedHistory = 0; PrunedSessions = 0; RetainedSessions = 0
    }
    $skipped = New-Object 'System.Collections.Generic.List[object]'
    $feed = Get-OrchGrandPlanDesktopCursorFeed $Cursor
    $feedMap = Copy-OrchGrandPlanDesktopMap $feed
    $prunedBeforeText = ''
    if ($feedMap.Contains($script:OrchGrandPlanDesktopPrunedBeforeKey)) {
        $prunedBeforeText = [string]$feedMap[$script:OrchGrandPlanDesktopPrunedBeforeKey]
    }
    $prunedBefore = ConvertTo-OrchGrandPlanDesktopStamp $prunedBeforeText
    $desktopCursor = [ordered]@{}
    foreach ($key in @($feedMap.Keys)) {
        if (([string]$key).StartsWith($script:OrchGrandPlanDesktopCursorPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            $desktopCursor[[string]$key] = [string]$feedMap[$key]
        }
    }
    $workingCursor = [ordered]@{}
    foreach ($key in @($desktopCursor.Keys)) { $workingCursor[[string]$key] = [string]$desktopCursor[$key] }
    $seenSessionKeys = New-Object 'System.Collections.Generic.List[string]'
    $maxSeenStamp = [DateTime]::MinValue

    $repoRoot = 'A:\Zombera'
    if (Test-Path function:Get-OrchLiveRepoRoot) { $repoRoot = Get-OrchLiveRepoRoot }
    $rowList = @($Rows)
    $counts.AvailableRows = $rowList.Count
    $rowLimit = [Math]::Min($rowList.Count, $script:OrchGrandPlanDesktopMaxRows)
    $candidates = @()
    $seen = @{}
    $budget = @{ Remaining = [int]$script:OrchGrandPlanDesktopMaxMediaChecks }
    $currentSessionId = ''

    :rowLoop for ($ri = 0; $ri -lt $rowLimit; $ri++) {
        $row = $rowList[$ri]
        $counts.Rows = [int]$counts.Rows + 1
        if ($null -eq $row) { Add-OrchGrandPlanDesktopSkip $skipped $counts 'null-row' $row; continue }
        $currentSessionId = [string](Get-OrchGrandPlanDesktopValue $row 'sessionId' '')
        $name = [string](Get-OrchGrandPlanDesktopValue $row 'name' '')
        if ($name -ieq 'grandplan') { Add-OrchGrandPlanDesktopSkip $skipped $counts 'grandplan-self' $row; continue }
        $provider = Get-OrchGrandPlanDesktopProvider $row
        if ([string]::IsNullOrWhiteSpace($provider)) {
            Add-OrchGrandPlanDesktopSkip $skipped $counts 'unknown-provider' $row; continue
        }
        if ([bool](Get-OrchGrandPlanDesktopValue $row 'isArchived' $false)) {
            Add-OrchGrandPlanDesktopSkip $skipped $counts 'archived' $row; continue
        }
        $cwd = [string](Get-OrchGrandPlanDesktopValue $row 'cwd' '')
        if ([string]::IsNullOrWhiteSpace($cwd) -or -not (Test-OrchGrandPlanDesktopUnderRepo $cwd $repoRoot)) {
            Add-OrchGrandPlanDesktopSkip $skipped $counts 'off-project' $row; continue
        }
        if ([string]::IsNullOrWhiteSpace($name) -or $name -notmatch $script:OrchGrandPlanDesktopNamePattern) {
            Add-OrchGrandPlanDesktopSkip $skipped $counts 'invalid-source-chat' $row; continue
        }
        if ([string]::IsNullOrWhiteSpace($currentSessionId)) {
            Add-OrchGrandPlanDesktopSkip $skipped $counts 'missing-session-id' $row; continue
        }
        if ($currentSessionId.Length -gt 200 -or $currentSessionId -match '[\x00-\x1f]') {
            Add-OrchGrandPlanDesktopSkip $skipped $counts 'invalid-session-id' $row; continue
        }
        $messages = @(Get-OrchGrandPlanDesktopValue $row 'messages' @())
        if ($messages.Count -eq 0) {
            Add-OrchGrandPlanDesktopSkip $skipped $counts 'no-messages' $row; continue
        }
        $counts.RowsWithMessages = [int]$counts.RowsWithMessages + 1
        $take = [Math]::Min($messages.Count, $script:OrchGrandPlanDesktopMaxMessages)
        $slice = @($messages[($messages.Count - $take)..($messages.Count - 1)])
        $cursorKey = $script:OrchGrandPlanDesktopCursorPrefix + $currentSessionId
        if (-not $seenSessionKeys.Contains($cursorKey)) { $seenSessionKeys.Add($cursorKey) }
        $hasCursor = $desktopCursor.Contains($cursorKey)
        $useWatermark = (-not $hasCursor) -and ($prunedBefore -ne [DateTime]::MinValue)
        $lastCursor = ''
        if ($hasCursor) { $lastCursor = [string]$desktopCursor[$cursorKey] }
        $startAt = 0
        if (-not [string]::IsNullOrWhiteSpace($lastCursor)) {
            for ($si = 0; $si -lt $slice.Count; $si++) {
                if ([string](Get-OrchGrandPlanDesktopValue $slice[$si] 'id' '') -ceq $lastCursor) {
                    $startAt = $si + 1
                    break
                }
            }
        }
        $rowLastEligible = $lastCursor
        for ($mi = $startAt; $mi -lt $slice.Count; $mi++) {
            $message = $slice[$mi]
            $counts.Messages = [int]$counts.Messages + 1
            $messageId = [string](Get-OrchGrandPlanDesktopValue $message 'id' '')
            if ([string]::IsNullOrWhiteSpace($messageId)) {
                Add-OrchGrandPlanDesktopSkip $skipped $counts 'missing-message-id' $row ''
                continue
            }
            if ($messageId.Length -gt 200 -or $messageId -match '[\x00-\x1f]') {
                Add-OrchGrandPlanDesktopSkip $skipped $counts 'invalid-message-id' $row $messageId
                continue
            }
            $rawMedia = @(Get-OrchGrandPlanDesktopValue $message 'media' @())
            if (-not (Test-OrchGrandPlanDesktopVisibleMessage $message $provider $rawMedia.Count)) {
                Add-OrchGrandPlanDesktopSkip $skipped $counts 'invisible' $row $messageId
                continue
            }
            $messageStamp = ConvertTo-OrchGrandPlanDesktopStamp (Get-OrchGrandPlanDesktopValue $message 'utc' '')
            if ($messageStamp -gt $maxSeenStamp) { $maxSeenStamp = $messageStamp }
            if ($useWatermark -and $messageStamp -le $prunedBefore) {
                $rowLastEligible = $messageId
                $counts.PrunedHistory = [int]$counts.PrunedHistory + 1
                Add-OrchGrandPlanDesktopSkip $skipped $counts 'pruned-history' $row $messageId
                continue
            }
            $sourceId = $script:OrchGrandPlanDesktopCursorPrefix + $currentSessionId + ':' + $messageId
            if ($seen.ContainsKey($sourceId)) {
                $counts.Deduped = [int]$counts.Deduped + 1
                $rowLastEligible = $messageId
                continue
            }
            $bodyText = Get-OrchGrandPlanDesktopText ([string](Get-OrchGrandPlanDesktopValue $message 'text' '')) $script:OrchGrandPlanDesktopMaxText
            $media = @(Get-OrchGrandPlanDesktopMedia -Root $Root -Media $rawMedia -Budget $budget)
            if ([string]::IsNullOrWhiteSpace($bodyText) -and @($media).Count -eq 0) {
                Add-OrchGrandPlanDesktopSkip $skipped $counts 'missing-media' $row $messageId
                continue
            }
            $text = $bodyText
            if ([string]::IsNullOrWhiteSpace($text)) { $text = '[image]' }
            $title = [string](Get-OrchGrandPlanDesktopValue $row 'title' '')
            if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
            $candidates += [pscustomobject]@{
                SourceId = $sourceId
                Provider = $provider
                SourceChat = $name
                SourceTitle = $title
                SourceUtc = [string](Get-OrchGrandPlanDesktopValue $message 'utc' '')
                Text = $text
                Ref = $name
                RunDir = ''
                Media = @($media)
                Final = [bool](Get-OrchGrandPlanDesktopValue $message 'final' $false)
            }
            $seen[$sourceId] = $true
            $rowLastEligible = $messageId
            $counts.Candidates = [int]$counts.Candidates + 1
            $counts.Media = [int]$counts.Media + @($media).Count
            if ($counts.Candidates -ge $script:OrchGrandPlanDesktopMaxCandidates) {
                $counts.Truncated = $true
                if (-not [string]::IsNullOrWhiteSpace($rowLastEligible)) { $workingCursor[$cursorKey] = $rowLastEligible }
                break rowLoop
            }
        }
        if (-not [string]::IsNullOrWhiteSpace($rowLastEligible)) {
            $workingCursor[$cursorKey] = $rowLastEligible
        }
    }

    $ordered = @($candidates | Sort-Object @{ Expression = { [string]$_.SourceUtc } }, @{ Expression = { [string]$_.SourceId } })
    $maxCursor = $(if ($MaxCursorSessions -gt 0) { $MaxCursorSessions } else { [int]$script:OrchGrandPlanDesktopMaxCursorSessions })
    if ($maxCursor -lt 1) { $maxCursor = 1 }
    $retained = [ordered]@{}
    foreach ($key in @($seenSessionKeys)) {
        if ($retained.Count -ge $maxCursor) { break }
        if ($workingCursor.Contains($key) -and -not $retained.Contains($key)) {
            $retained[[string]$key] = [string]$workingCursor[$key]
        }
    }
    foreach ($key in @($workingCursor.Keys)) {
        if ($retained.Count -ge $maxCursor) { break }
        if (-not $retained.Contains([string]$key)) { $retained[[string]$key] = [string]$workingCursor[$key] }
    }
    $evicted = 0
    foreach ($key in @($workingCursor.Keys)) {
        if (-not $retained.Contains([string]$key)) { $evicted++ }
    }
    if ($evicted -gt 0) {
        $evictionStamp = [DateTime]::UtcNow
        if ($maxSeenStamp -gt $evictionStamp) { $evictionStamp = $maxSeenStamp }
        if ($prunedBefore -eq [DateTime]::MinValue -or $evictionStamp -gt $prunedBefore) {
            $prunedBefore = $evictionStamp
        }
    }
    if ($prunedBefore -ne [DateTime]::MinValue) { $prunedBeforeText = Format-OrchGrandPlanDesktopStamp $prunedBefore }
    else { $prunedBeforeText = '' }
    $counts.PrunedSessions = $evicted
    $counts.RetainedSessions = $retained.Count

    $nextCursor = [ordered]@{}
    foreach ($key in @($feedMap.Keys)) {
        $textKey = [string]$key
        if ($textKey.StartsWith($script:OrchGrandPlanDesktopCursorPrefix, [StringComparison]::OrdinalIgnoreCase) -or
            $textKey -eq $script:OrchGrandPlanDesktopPrunedBeforeKey) { continue }
        $nextCursor[$textKey] = [string]$feedMap[$key]
    }
    foreach ($key in @($retained.Keys)) { $nextCursor[[string]$key] = [string]$retained[$key] }
    if (-not [string]::IsNullOrWhiteSpace($prunedBeforeText)) {
        $nextCursor[$script:OrchGrandPlanDesktopPrunedBeforeKey] = $prunedBeforeText
    }
    $desktopOnly = [ordered]@{}
    foreach ($key in @($nextCursor.Keys)) {
        $textKey = [string]$key
        if ($textKey.StartsWith($script:OrchGrandPlanDesktopCursorPrefix, [StringComparison]::OrdinalIgnoreCase) -or
            $textKey -eq $script:OrchGrandPlanDesktopPrunedBeforeKey) {
            $desktopOnly[$textKey] = [string]$nextCursor[$key]
        }
    }
    return [pscustomobject]@{
        Candidates = @($ordered)
        Cursor = [pscustomobject]$nextCursor
        DesktopCursor = [pscustomobject]$desktopOnly
        Counts = [pscustomobject]$counts
        Skipped = @($skipped.ToArray())
    }
}

# Merge the local thread-feed cursor with the desktop-only keys. Desktop keys are
# namespaced ("desktop:") and can never collide with a thread name.
function Merge-OrchGrandPlanDesktopFeedCursor {
    param($FeedCursor, $DesktopCursor)
    $merged = [ordered]@{}
    if ($null -ne $FeedCursor -and $null -ne $FeedCursor.PSObject.Properties['Cursor']) { $FeedCursor = $FeedCursor.Cursor }
    $localMap = Copy-OrchGrandPlanDesktopMap $FeedCursor
    foreach ($key in @($localMap.Keys)) {
        $textKey = [string]$key
        if ($null -ne $DesktopCursor -and
            ($textKey.StartsWith($script:OrchGrandPlanDesktopCursorPrefix, [StringComparison]::OrdinalIgnoreCase) -or
             $textKey.StartsWith('desktop!', [StringComparison]::OrdinalIgnoreCase))) { continue }
        $merged[$textKey] = [string]$localMap[$key]
    }
    if ($null -ne $DesktopCursor) {
        if ($null -ne $DesktopCursor.PSObject.Properties['Cursor']) { $DesktopCursor = $DesktopCursor.Cursor }
        $desktopMap = Copy-OrchGrandPlanDesktopMap $DesktopCursor
        foreach ($key in @($desktopMap.Keys)) { $merged[[string]$key] = [string]$desktopMap[$key] }
    }
    return [pscustomobject]$merged
}
