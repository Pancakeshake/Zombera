# OrchChatSearch.ps1 - bounded literal search over public thread messages, recorded jobs
# and their validated lab-relative file links. Read-only; no filesystem crawl, no raw
# output/diff/stdout, no network or model call. Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchChatJobsData)) {
    . (Join-Path $PSScriptRoot 'OrchChatJobs.ps1')
}

$script:OrchChatSearchCache = @{}
$script:OrchChatSearchCacheMax = 24
$script:OrchChatSearchCacheSeconds = 5
$script:OrchChatSearchDefaultLast = 40
$script:OrchChatSearchMaxLast = 50
$script:OrchChatSearchMaxQuery = 120
$script:OrchChatSearchMinQuery = 2
$script:OrchChatSearchMaxThreads = 80
$script:OrchChatSearchMaxTotalMessages = 1200
$script:OrchChatSearchTimeBudgetMs = 2000

function Get-OrchChatSearchProviderLabel {
    param([string] $Provider)
    switch ($Provider) {
        'deepseek' { return 'DeepSeek' }
        'codex' { return 'Codex' }
        'claude' { return 'Claude' }
        'qwen' { return 'Qwen' }
    }
    return 'Provider unavailable'
}

function New-OrchChatSearchEntry {
    param([string] $Sort, [string] $Type, $Result)
    return [pscustomobject]@{ Sort = $Sort; Type = $Type; Result = $Result }
}

function Search-OrchChatData {
    [CmdletBinding()]
    param([string] $Root, [string] $Name, [string] $Query, [int] $Last = 40, [switch] $NoCache)
    if ([string]::IsNullOrWhiteSpace($Name) -or $Name -notmatch '^[a-z0-9][a-z0-9-]{0,39}$') {
        Throw-Orch 3 "chat-search: name must be [a-z0-9-]{1,40}: '$Name'"
    }
    if ($Last -lt 1 -or $Last -gt $script:OrchChatSearchMaxLast) {
        Throw-Orch 3 'chat-search: last must be 1..50'
    }
    $q = ([string]$Query).Trim()
    if ($q.Length -lt $script:OrchChatSearchMinQuery -or $q.Length -gt $script:OrchChatSearchMaxQuery) {
        Throw-Orch 3 'chat-search: query must be 2..120 characters'
    }
    if ($q -match '[\x00-\x1F\x7F]') { Throw-Orch 3 'chat-search: query has a control character' }
    if ([string]::IsNullOrWhiteSpace($Root)) { Throw-Orch 3 'chat-search: root is required' }
    try { $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\') } catch { Throw-Orch 3 'chat-search: root is invalid' }

    $cacheKey = $rootFull.ToLowerInvariant() + '|' + $Name + '|' + $q + '|' + [string]$Last
    if (-not $NoCache) {
        $hit = $script:OrchChatSearchCache[$cacheKey]
        if ($null -ne $hit -and ([DateTime]::UtcNow - [DateTime]$hit.At).TotalSeconds -lt $script:OrchChatSearchCacheSeconds) {
            return $hit.Payload
        }
    }

    $watch = [Diagnostics.Stopwatch]::StartNew()
    $jobsPayload = Get-OrchChatJobsData -Root $rootFull -Name $Name -Last $script:OrchChatSearchMaxLast -NoCache:$NoCache
    $jobs = @($jobsPayload.jobs)
    $limited = [bool]$jobsPayload.limited
    $script:OrchChatResultThreadDirsLimited = $false
    $threads = Get-OrchChatResultThreadDirs -Root $rootFull -Name $Name -MaxThreads $script:OrchChatSearchMaxThreads
    if (@($threads).Count -ge $script:OrchChatSearchMaxThreads -or $script:OrchChatResultThreadDirsLimited) { $limited = $true }
    $perThread = if ($Name -eq 'grandplan') { 60 } else { 200 }
    $messageBytes = if ($Name -eq 'grandplan') { 262144 } else { 1048576 }
    $entries = New-Object 'System.Collections.Generic.List[object]'
    $seen = @{}
    $messageById = @{}
    $totalMessages = 0
    $threadCount = 0

    foreach ($thread in @($threads)) {
        if ($watch.ElapsedMilliseconds -gt $script:OrchChatSearchTimeBudgetMs) { $limited = $true; break }
        $threadCount++
        $read = Read-OrchChatResultMessages -Root $rootFull -Name ([string]$thread.Name) -Last $perThread -MaxBytes $messageBytes
        if ($read.Oversize -or $read.Locked) { $limited = $true }
        if (-not $read.Ok) { continue }
        $messages = @($read.Messages)
        if ($messages.Count -ge $perThread) { $limited = $true }
        foreach ($message in $messages) {
            $totalMessages++
            if ($totalMessages -gt $script:OrchChatSearchMaxTotalMessages) { $limited = $true; break }
            if ($watch.ElapsedMilliseconds -gt $script:OrchChatSearchTimeBudgetMs) { $limited = $true; break }
            $id = [string](Get-OrchChatResultProp $message 'id' '')
            $text = ConvertTo-OrchChatResultPublicText ([string](Get-OrchChatResultProp $message 'text' '')) $script:OrchChatResultMaxMessageText
            if (-not [string]::IsNullOrWhiteSpace($id)) { $messageById[$id] = $message }
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            $from = [string](Get-OrchChatResultProp $message 'from' '')
            $hay = $text + "`n" + $from
            if ($hay.IndexOf($q, [StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
            $key = 'message:' + [string]$thread.Name + ':' + $id
            if ($seen.ContainsKey($key)) { continue }
            $seen[$key] = $true
            $title = 'Message - ' + [string]$thread.Name
            if (-not [string]::IsNullOrWhiteSpace($from)) { $title = $title + ' - ' + (ConvertTo-OrchChatResultPublicText $from 24) }
            $when = [string](Get-OrchChatResultProp $message 'utc' '')
            $entries.Add((New-OrchChatSearchEntry -Sort $when -Type 'message' -Result ([ordered]@{
                id = ConvertTo-OrchChatResultPublicText $key 240
                type = 'message'; threadName = [string]$thread.Name; messageId = $id
                replyMessageId = ''; jobId = ''
                title = ConvertTo-OrchChatResultPublicText $title 120
                snippet = Get-OrchChatResultSnippet -Text $text -Query $q -Max 180
            })))
        }
        if ($totalMessages -gt $script:OrchChatSearchMaxTotalMessages) { break }
    }

    foreach ($job in @($jobs)) {
        if ($watch.ElapsedMilliseconds -gt $script:OrchChatSearchTimeBudgetMs) { $limited = $true; break }
        $provider = [string](Get-OrchChatResultProp $job 'provider' '')
        $model = [string](Get-OrchChatResultProp $job 'model' '')
        $state = [string](Get-OrchChatResultProp $job 'state' 'unknown')
        $replyId = [string](Get-OrchChatResultProp $job 'replyMessageId' '')
        $replyText = ''
        if (-not [string]::IsNullOrWhiteSpace($replyId) -and $messageById.ContainsKey($replyId)) {
            $replyText = ConvertTo-OrchChatResultPublicText ([string](Get-OrchChatResultProp $messageById[$replyId] 'text' '')) $script:OrchChatResultMaxMessageText
        }
        $jobHay = $provider + "`n" + $model + "`n" + $state + "`n" + $replyText
        if ($jobHay.IndexOf($q, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $jobId = [string](Get-OrchChatResultProp $job 'id' '')
            if (-not $seen.ContainsKey($jobId)) {
                $seen[$jobId] = $true
                $providerLabel = Get-OrchChatSearchProviderLabel $provider
                $title = $providerLabel + ' job - ' + $state
                $snippet = Get-OrchChatResultSnippet -Text $replyText -Query $q -Max 180
                if ([string]::IsNullOrWhiteSpace($snippet)) {
                    $bits = @()
                    if (-not [string]::IsNullOrWhiteSpace($providerLabel)) { $bits += $providerLabel }
                    if (-not [string]::IsNullOrWhiteSpace($model)) { $bits += $model }
                    $bits += $state
                    $snippet = ConvertTo-OrchChatResultPublicText ($bits -join ' - ') 180
                }
                $entries.Add((New-OrchChatSearchEntry -Sort ([string](Get-OrchChatResultProp $job 'finishedUtc' '')) -Type 'job' -Result ([ordered]@{
                    id = ConvertTo-OrchChatResultPublicText $jobId 240
                    type = 'job'; threadName = [string](Get-OrchChatResultProp $job 'threadName' $Name)
                    messageId = [string](Get-OrchChatResultProp $job 'messageId' '')
                    replyMessageId = $replyId
                    jobId = $jobId
                    title = ConvertTo-OrchChatResultPublicText $title 120
                    snippet = $snippet
                })))
            }
        }
        $files = Get-OrchChatResultProp $job 'files' $null
        $items = @(Get-OrchChatResultProp $files 'items' @())
        $basis = [string](Get-OrchChatResultProp $files 'basis' '')
        foreach ($item in @($items)) {
            if ($watch.ElapsedMilliseconds -gt $script:OrchChatSearchTimeBudgetMs) { $limited = $true; break }
            $path = [string](Get-OrchChatResultProp $item 'path' '')
            $change = [string](Get-OrchChatResultProp $item 'change' '')
            if ([string]::IsNullOrWhiteSpace($path)) { continue }
            $fileHay = $path + "`n" + $change + "`n" + $basis
            if ($fileHay.IndexOf($q, [StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
            $jobId = [string](Get-OrchChatResultProp $job 'id' '')
            $key = 'file:' + $jobId + ':' + $path
            if ($seen.ContainsKey($key)) { continue }
            $seen[$key] = $true
            $snippet = ConvertTo-OrchChatResultPublicText (($change + ' - ' + $basis).Trim(' ', '-')) 120
            $entries.Add((New-OrchChatSearchEntry -Sort ([string](Get-OrchChatResultProp $job 'finishedUtc' '')) -Type 'file' -Result ([ordered]@{
                id = ConvertTo-OrchChatResultPublicText $key 240
                type = 'file'; threadName = [string](Get-OrchChatResultProp $job 'threadName' $Name)
                messageId = [string](Get-OrchChatResultProp $job 'messageId' '')
                replyMessageId = $replyId
                jobId = $jobId
                title = ConvertTo-OrchChatResultPublicText $path 180
                snippet = $snippet
                path = ConvertTo-OrchChatResultPublicText $path 220
            })))
        }
    }

    $ordered = @($entries.ToArray() | Sort-Object -Property @{ Expression = { [string]$_.Sort }; Descending = $true },
        @{ Expression = { [string]$_.Type }; Descending = $false },
        @{ Expression = { [string]$_.Result.id }; Descending = $false })
    if ($ordered.Count -gt $Last) { $ordered = @($ordered[0..($Last - 1)]); $limited = $true }
    $results = @(foreach ($entry in @($ordered)) { $entry.Result })
    $scope = if ($Name -eq 'grandplan') {
        'grandplan - recent public messages across ' + [string]$threadCount + ' chats (bounded, literal case-insensitive)'
    } else {
        $Name + ' - recent public messages in this thread (bounded, literal case-insensitive)'
    }
    $payload = [ordered]@{
        ok = $true; name = $Name; query = $q; generatedUtc = (Get-OrchUtc)
        results = @($results); limited = [bool]$limited; scope = $scope
    }
    if (-not $NoCache) {
        if ($script:OrchChatSearchCache.Count -ge $script:OrchChatSearchCacheMax) { $script:OrchChatSearchCache = @{} }
        $script:OrchChatSearchCache[$cacheKey] = [pscustomobject]@{ At = [DateTime]::UtcNow; Payload = $payload }
    }
    return $payload
}
