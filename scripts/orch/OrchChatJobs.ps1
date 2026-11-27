# OrchChatJobs.ps1 - bounded read-only result-card data for completed/failed agent jobs.
# GET /api/chat-jobs is wired by Root; this file never writes, launches or calls a model.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchChatResultRunEvidence)) {
    . (Join-Path $PSScriptRoot 'OrchChatResultEvidence.ps1')
}

$script:OrchChatJobsCache = @{}
$script:OrchChatJobsCacheMax = 24
$script:OrchChatJobsCacheSeconds = 5
$script:OrchChatJobsDefaultLast = 20
$script:OrchChatJobsMaxLast = 50
$script:OrchChatJobsMaxThreads = 80
$script:OrchChatJobsMaxTotalMessages = 1200
$script:OrchChatJobsTimeBudgetMs = 2000

# Registered labs come only from the state root's handoff files. No caller path, recent
# mtime and no live repo path can become a lab.
function Get-OrchChatResultLabs {
    param([string] $Root)
    $script:OrchChatResultLabsLimited = $false
    $labs = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    $handoff = Join-Path $Root 'handoff'
    if (-not [IO.Directory]::Exists($handoff) -or -not (Test-OrchChatResultSafePath -Root $Root -Path $handoff)) {
        return @()
    }
    $files = New-Object 'System.Collections.Generic.List[string]'
    try {
        foreach ($file in ([IO.DirectoryInfo]$handoff).EnumerateFiles('*.md')) {
            if ($files.Count -ge $script:OrchChatResultMaxLabFileScan) { $script:OrchChatResultLabsLimited = $true; break }
            $files.Add($file.FullName)
        }
    } catch { $script:OrchChatResultLabsLimited = $true; return @() }
    $files = @($files.ToArray() | Sort-Object | Select-Object -First 40)
    foreach ($file in @($files)) {
        if (-not (Test-OrchChatResultSafePath -Root $Root -Path $file)) { continue }
        $read = Read-OrchChatResultLines -Root $Root -Path $file -MaxBytes 65536
        if (-not $read.Ok) { continue }
        $text = ($read.Lines -join "`n")
        foreach ($m in [regex]::Matches($text, '(?i)A:\\ZomberaTemp\\[^\s`"''<>|,;\)\]]+')) {
            $path = ([string]$m.Value).TrimEnd('.', '\')
            if ([string]::IsNullOrWhiteSpace($path)) { continue }
            try { $full = [IO.Path]::GetFullPath($path).TrimEnd('\') } catch { continue }
            if ($seen.ContainsKey($full.ToLowerInvariant())) { continue }
            if (-not [IO.Directory]::Exists($full)) { continue }
            if (-not (Test-OrchChatResultLabPath $Root $full)) { continue }
            $seen[$full.ToLowerInvariant()] = $true
            $labs.Add($full)
        }
    }
    return @($labs.ToArray())
}

function Get-OrchChatResultLabForRun {
    param([string] $Root, $Labs, [string] $RunDir)
    if ([string]::IsNullOrWhiteSpace($RunDir)) { return '' }
    try { $runFull = [IO.Path]::GetFullPath($RunDir).TrimEnd('\') } catch { return '' }
    foreach ($lab in @($Labs)) {
        if ([string]::IsNullOrWhiteSpace($lab)) { continue }
        try { $labFull = [IO.Path]::GetFullPath($lab).TrimEnd('\') } catch { continue }
        if (-not $runFull.StartsWith($labFull + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
        if (Test-OrchChatResultSafePath -Root $labFull -Path $runFull) { return $labFull }
    }
    return ''
}

function Format-OrchChatResultStamp {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    try {
        $when = [DateTime]::Parse($Text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
        return $when.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    } catch { return '' }
}

function Add-OrchChatResultReason {
    param($List, [string] $Reason)
    $text = ConvertTo-OrchChatResultPublicText $Reason 120
    if ([string]::IsNullOrWhiteSpace($text)) { return }
    if (@($List) -contains $text) { return }
    $null = $List.Add($text)
}

function Get-OrchChatResultRetryOriginRow {
    param($Messages, [string] $Id)
    if ([string]::IsNullOrWhiteSpace($Id)) { return $null }
    foreach ($m in @($Messages)) {
        if ([string](Get-OrchChatResultProp $m 'id' '') -cne $Id) { continue }
        # Track C retries only a verified failed worker leaf: the original row is a
        # worker task posted by grandplan. The server still applies every gate.
        if ([string](Get-OrchChatResultProp $m 'from' '') -ceq 'grandplan' -and
            [string](Get-OrchChatResultProp $m 'role' '') -ceq 'worker') { return $m }
        return $null
    }
    return $null
}

function New-OrchChatResultJob {
    param([string] $Root, $Labs, [string] $ThreadName, [string] $ThreadDir, $Message, $Messages)
    $source = [string](Get-OrchChatResultProp $Message 'sourceId' '')
    $replyId = [string](Get-OrchChatResultProp $Message 'id' '')
    $rawText = [string](Get-OrchChatResultProp $Message 'text' '')
    $text = ConvertTo-OrchChatResultPublicText $rawText $script:OrchChatResultMaxMessageText
    $runDir = [string](Get-OrchChatResultProp $Message 'runDir' '')
    $originalId = ''
    $record = $null
    $evidence = $null
    $state = 'unknown'
    $stateReason = 'no terminal bridge record'
    $failureRecord = $false

    $m = [regex]::Match($source, '^(?i)run-failed:(.+)$')
    if ($m.Success) {
        $originalId = $m.Groups[1].Value
        if ($originalId -notmatch $script:OrchChatResultIdPattern) { $originalId = '' }
        if (-not [string]::IsNullOrWhiteSpace($originalId)) {
            $out = Find-OrchChatResultOutRecord -Root $Root -ThreadDir $ThreadDir -RunDir '' -OriginalId $originalId
            if ($null -ne $out) {
                $record = $out.Record
                $recordRun = [string](Get-OrchChatResultProp $record 'runDir' '')
                if (-not [string]::IsNullOrWhiteSpace($recordRun)) { $runDir = $recordRun }
            }
        }
        $state = 'failed'; $stateReason = 'collector recorded a terminal failure'; $failureRecord = $true
    } else {
        $m = [regex]::Match($source, '^(?i)launch-failed:(.+)$')
        if ($m.Success) {
            $originalId = $m.Groups[1].Value
            if ($originalId -notmatch $script:OrchChatResultIdPattern) { $originalId = '' }
            $state = 'failed'; $stateReason = 'launch failed; no bridge run was recorded'; $failureRecord = $true
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($runDir)) {
        $evidence = Get-OrchChatResultRunEvidence -Root $Root -Labs $Labs -ThreadDir $ThreadDir `
            -RunDir $runDir -OriginalId $originalId
        if ([bool]$evidence.ok) {
            if ($null -eq $record) { $record = $evidence.record }
            if ([string]::IsNullOrWhiteSpace($originalId) -and -not [string]::IsNullOrWhiteSpace([string]$evidence.outMessageId)) {
                $originalId = [string]$evidence.outMessageId
            }
            if (-not $failureRecord) {
                $providerHint = [string]$evidence.provider
                if ([string]::IsNullOrWhiteSpace($providerHint)) {
                    $providerHint = [string](Get-OrchChatResultProp $record 'provider' '')
                }
                $terminal = Get-OrchChatResultTerminal -Record $evidence.record -Provider $providerHint
                $state = [string]$terminal.state
                $stateReason = [string]$terminal.reason
            }
            $runDir = [string]$evidence.runDir
        } elseif (-not $failureRecord) {
            $state = 'unknown'; $stateReason = [string]$evidence.reason
        }
    } elseif (-not $failureRecord) {
        return $null
    }

    $provider = Get-OrchChatResultNormalizeProvider ([string](Get-OrchChatResultProp $record 'provider' ''))
    if ([string]::IsNullOrWhiteSpace($provider)) {
        $provider = Get-OrchChatResultNormalizeProvider ([string](Get-OrchChatResultProp $Message 'provider' ''))
    }
    if ([string]::IsNullOrWhiteSpace($provider)) {
        $provider = Get-OrchChatResultNormalizeProvider ([string](Get-OrchChatResultProp $Message 'route' ''))
    }
    if ([string]::IsNullOrWhiteSpace($provider) -and $null -ne $evidence) {
        $provider = Get-OrchChatResultNormalizeProvider ([string]$evidence.provider)
    }
    $model = ConvertTo-OrchChatResultPublicText ([string](Get-OrchChatResultProp $record 'model' '')) 80
    if ([string]::IsNullOrWhiteSpace($model)) {
        $model = ConvertTo-OrchChatResultPublicText ([string](Get-OrchChatResultProp $Message 'model' '')) 80
    }

    $lab = Get-OrchChatResultLabForRun -Root $Root -Labs $Labs -RunDir $runDir
    $files = Get-OrchChatResultFiles -Root $Root -Lab $lab -Record $record -Message $Message
    $tests = Get-OrchChatResultTests -Record $record -Text $rawText
    $usage = Get-OrchChatResultProp $record 'usage' $null
    if ($null -eq $usage) { $usage = Get-OrchChatResultProp $Message 'usage' $null }
    $cost = Get-OrchChatResultCost -Record $record -Message $Message -Usage $usage

    $finished = Format-OrchChatResultStamp ([string](Get-OrchChatResultProp $record 'finishedUtc' ''))
    if ([string]::IsNullOrWhiteSpace($finished)) {
        $finished = Format-OrchChatResultStamp ([string](Get-OrchChatResultProp $Message 'utc' ''))
    }
    if ([string]::IsNullOrWhiteSpace($finished)) {
        $finished = Format-OrchChatResultStamp ([string](Get-OrchChatResultProp $Message 'sourceUtc' ''))
    }

    $runId = ''
    if ($null -ne $evidence -and -not [string]::IsNullOrWhiteSpace([string]$evidence.runId)) {
        $runId = [string]$evidence.runId
    } elseif (-not [string]::IsNullOrWhiteSpace($runDir)) {
        $leaf = [IO.Path]::GetFileName($runDir.TrimEnd('\'))
        if ($leaf -match $script:OrchChatResultRunPattern) { $runId = $leaf }
    }

    $messageId = $replyId
    if ($originalId -match $script:OrchChatResultIdPattern) { $messageId = $originalId }

    $retryEligible = $false
    if ($state -eq 'failed' -and $ThreadName -ne 'grandplan' -and
        $source -match '^(?i)run-failed:' -and $messageId -match $script:OrchChatResultIdPattern) {
        $originRow = Get-OrchChatResultRetryOriginRow $Messages $messageId
        $pending = Join-Path $ThreadDir ('.pending-' + $messageId + '.json')
        if ($null -ne $originRow -and -not [IO.File]::Exists($pending) -and
            -not [string]::IsNullOrWhiteSpace([string](Get-OrchChatResultProp $originRow 'parentMessageId' '')) -and
            -not [string]::IsNullOrWhiteSpace([string](Get-OrchChatResultProp $originRow 'parentClientSendId' ''))) {
            # The collector's terminal failure record must carry the verified retry
            # evidence C re-checks. Our flag is still only a hint.
            $retryEvidence = Get-OrchChatResultProp $Message 'retryEvidence' $null
            if ($null -ne $retryEvidence) {
                $eName = [string](Get-OrchChatResultProp $retryEvidence 'name' '')
                $eMessage = [string](Get-OrchChatResultProp $retryEvidence 'messageId' '')
                $eProvider = [string](Get-OrchChatResultProp $retryEvidence 'provider' '')
                $eWorker = [string](Get-OrchChatResultProp $retryEvidence 'workerId' '')
                $originWorker = [string](Get-OrchChatResultProp $originRow 'workerId' '')
                $eRun = [string](Get-OrchChatResultProp $retryEvidence 'runDir' '')
                $sameRun = $true
                if (-not [string]::IsNullOrWhiteSpace($eRun) -and -not [string]::IsNullOrWhiteSpace($runDir)) {
                    try {
                        $sameRun = ([IO.Path]::GetFullPath($eRun).TrimEnd('\')).Equals(
                            ([IO.Path]::GetFullPath($runDir).TrimEnd('\')), [StringComparison]::OrdinalIgnoreCase)
                    } catch { $sameRun = $false }
                }
                $sameWorker = ($eWorker -ceq $originWorker)
                if ($eName -ceq $ThreadName -and $eMessage -ceq $messageId -and
                    $eProvider -in @('deepseek', 'codex', 'antigravity') -and $sameRun -and $sameWorker) { $retryEligible = $true }
            }
        }
    }

    $reasons = New-Object 'System.Collections.Generic.List[string]'
    if ($state -eq 'unknown') { Add-OrchChatResultReason $reasons $stateReason }
    if (-not [bool]$files.available) {
        if (-not [string]::IsNullOrWhiteSpace([string]$files.reason)) { Add-OrchChatResultReason $reasons ([string]$files.reason) }
        else { Add-OrchChatResultReason $reasons 'changed files not recorded' }
    }
    if (-not [bool]$tests.available) { Add-OrchChatResultReason $reasons 'tests not recorded' }
    if (-not [bool]$cost.available) { Add-OrchChatResultReason $reasons 'cost not recorded' }
    $unavailable = (ConvertTo-OrchChatResultPublicText (($reasons.ToArray()) -join '; ') 240)

    $key = $runId
    if ([string]::IsNullOrWhiteSpace($key)) { $key = $replyId }
    $id = ConvertTo-OrchChatResultPublicText ('job:' + $ThreadName + ':' + $key) 180
    return [ordered]@{
        id = $id
        messageId = $messageId
        replyMessageId = $replyId
        sourceId = ConvertTo-OrchChatResultPublicText $source 240
        threadName = $ThreadName
        provider = $provider
        model = $model
        state = $state
        runId = $runId
        finishedUtc = $finished
        files = [ordered]@{ available = [bool]$files.available; count = [int]$files.count; basis = [string]$files.basis; items = @($files.items) }
        tests = [ordered]@{ available = [bool]$tests.available; summary = [string]$tests.summary; basis = [string]$tests.basis }
        cost = [ordered]@{ available = [bool]$cost.available; value = $cost.value; currency = [string]$cost.currency; estimated = [bool]$cost.estimated; basis = [string]$cost.basis }
        retryEligible = $retryEligible
        unavailableReason = $unavailable
    }
}

function Get-OrchChatJobsData {
    [CmdletBinding()]
    param([string] $Root, [string] $Name, [int] $Last = 20, [switch] $NoCache)
    if ([string]::IsNullOrWhiteSpace($Name) -or $Name -notmatch '^[a-z0-9][a-z0-9-]{0,39}$') {
        Throw-Orch 3 "chat-jobs: name must be [a-z0-9-]{1,40}: '$Name'"
    }
    if ($Last -lt 1 -or $Last -gt $script:OrchChatJobsMaxLast) {
        Throw-Orch 3 'chat-jobs: last must be 1..50'
    }
    if ([string]::IsNullOrWhiteSpace($Root)) { Throw-Orch 3 'chat-jobs: root is required' }
    try { $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\') } catch { Throw-Orch 3 'chat-jobs: root is invalid' }
    $cacheKey = $rootFull.ToLowerInvariant() + '|' + $Name + '|' + [string]$Last
    if (-not $NoCache) {
        $hit = $script:OrchChatJobsCache[$cacheKey]
        if ($null -ne $hit -and ([DateTime]::UtcNow - [DateTime]$hit.At).TotalSeconds -lt $script:OrchChatJobsCacheSeconds) {
            return $hit.Payload
        }
    }

    $script:OrchChatResultThreadDirsLimited = $false
    $script:OrchChatResultOutFilesLimited = $false
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $labs = Get-OrchChatResultLabs $rootFull
    $threads = Get-OrchChatResultThreadDirs -Root $rootFull -Name $Name -MaxThreads $script:OrchChatJobsMaxThreads
    $limited = @($threads).Count -ge $script:OrchChatJobsMaxThreads -or $script:OrchChatResultThreadDirsLimited -or $script:OrchChatResultLabsLimited
    $perThread = if ($Name -eq 'grandplan') { 60 } else { [Math]::Min(400, [Math]::Max(200, $Last * 8)) }
    $messageBytes = if ($Name -eq 'grandplan') { 262144 } else { 1048576 }
    $jobs = New-Object 'System.Collections.Generic.List[object]'
    $seen = @{}
    $totalMessages = 0
    foreach ($thread in @($threads)) {
        if ($watch.ElapsedMilliseconds -gt $script:OrchChatJobsTimeBudgetMs) { $limited = $true; break }
        $read = Read-OrchChatResultMessages -Root $rootFull -Name ([string]$thread.Name) -Last $perThread -MaxBytes $messageBytes
        if ($read.Oversize -or $read.Locked) { $limited = $true }
        if (-not $read.Ok) { continue }
        $messages = @($read.Messages)
        if ($messages.Count -ge $perThread) { $limited = $true }
        foreach ($message in $messages) {
            $totalMessages++
            if ($totalMessages -gt $script:OrchChatJobsMaxTotalMessages) { $limited = $true; break }
            if ($watch.ElapsedMilliseconds -gt $script:OrchChatJobsTimeBudgetMs) { $limited = $true; break }
            if (-not (Test-OrchChatResultJobMessage $message)) { continue }
            $job = New-OrchChatResultJob -Root $rootFull -Labs $labs -ThreadName ([string]$thread.Name) `
                -ThreadDir ([string]$thread.Path) -Message $message -Messages $messages
            if ($null -eq $job) { continue }
            $dedupe = [string]$job.id
            if ($seen.ContainsKey($dedupe)) { continue }
            $seen[$dedupe] = $true
            $jobs.Add($job)
        }
        if ($totalMessages -gt $script:OrchChatJobsMaxTotalMessages) { break }
    }
    if ($script:OrchChatResultOutFilesLimited) { $limited = $true }
    $all = @($jobs.ToArray() | Sort-Object -Property @{ Expression = { [string]$_.finishedUtc }; Descending = $true }, @{ Expression = { [string]$_.id }; Descending = $false })
    if ($all.Count -gt $Last) { $all = @($all[0..($Last - 1)]); $limited = $true }
    $payload = [ordered]@{
        ok = $true; name = $Name; generatedUtc = (Get-OrchUtc)
        limited = [bool]$limited; jobs = @($all)
    }
    if (-not $NoCache) {
        if ($script:OrchChatJobsCache.Count -ge $script:OrchChatJobsCacheMax) { $script:OrchChatJobsCache = @{} }
        $script:OrchChatJobsCache[$cacheKey] = [pscustomobject]@{ At = [DateTime]::UtcNow; Payload = $payload }
    }
    return $payload
}
