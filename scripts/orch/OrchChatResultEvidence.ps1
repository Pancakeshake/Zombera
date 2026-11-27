# OrchChatResultEvidence.ps1 - terminal bridge evidence, recorded summary, retry records,
# file/test/cost extraction for result cards. Read-only; no diff/stdout/final text is
# exposed. Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchChatResultProp)) {
    . (Join-Path $PSScriptRoot 'OrchChatResultPaths.ps1')
}

function Find-OrchChatResultOutRecord {
    param([string] $Root, [string] $ThreadDir, [string] $RunDir, [string] $OriginalId)
    if ([string]::IsNullOrWhiteSpace($ThreadDir) -or -not [IO.Directory]::Exists($ThreadDir)) { return $null }
    if ([string]::IsNullOrWhiteSpace($RunDir) -and [string]::IsNullOrWhiteSpace($OriginalId)) { return $null }
    if (-not [string]::IsNullOrWhiteSpace($OriginalId) -and $OriginalId -notmatch $script:OrchChatResultIdPattern) { return $null }
    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace($OriginalId)) {
        $path = Join-Path $ThreadDir ('.run-' + $OriginalId + '.out.txt')
        if ([IO.File]::Exists($path)) { $candidates = @($path) }
    } else {
        try {
            $bounded = New-Object 'System.Collections.Generic.List[string]'
            $files = ([IO.DirectoryInfo]$ThreadDir).EnumerateFiles('.run-*.out.txt')
            foreach ($file in $files) {
                if ($bounded.Count -ge $script:OrchChatResultMaxOutFiles) { $script:OrchChatResultOutFilesLimited = $true; break }
                $bounded.Add($file.FullName)
            }
            $candidates = @($bounded.ToArray() |
                Sort-Object { (([IO.FileInfo]$_).LastWriteTimeUtc) } -Descending |
                Select-Object -First $script:OrchChatResultMaxOutFiles)
        } catch { $script:OrchChatResultOutFilesLimited = $true; $candidates = @() }
    }
    foreach ($path in @($candidates)) {
        $messageId = ''
        $leaf = [IO.Path]::GetFileName($path)
        $m = [regex]::Match($leaf, '^\.run-(.+)\.out\.txt$')
        if ($m.Success) { $messageId = $m.Groups[1].Value }
        $record = Read-OrchChatResultJsonLine -Root $Root -Path $path -MaxBytes $script:OrchChatResultMaxRecordBytes
        if ($null -eq $record) { continue }
        $recordRun = [string](Get-OrchChatResultProp $record 'runDir' '')
        if (-not [string]::IsNullOrWhiteSpace($recordRun) -and -not [string]::IsNullOrWhiteSpace($RunDir)) {
            try {
                if (-not ([IO.Path]::GetFullPath($recordRun).TrimEnd('\')).Equals(
                    ([IO.Path]::GetFullPath($RunDir).TrimEnd('\')), [StringComparison]::OrdinalIgnoreCase)) { continue }
            } catch { continue }
        } elseif (-not [string]::IsNullOrWhiteSpace($OriginalId) -and $messageId -ne $OriginalId) {
            continue
        }
        return [pscustomobject]@{ Record = $record; MessageId = $messageId; Path = $path }
    }
    return $null
}

function Get-OrchChatResultRunEvidence {
    param([string] $Root, $Labs, [string] $ThreadDir, [string] $RunDir, [string] $OriginalId)
    $evidence = [ordered]@{
        ok = $false; runDir = ''; runId = ''; record = $null; outRecord = $null
        outMessageId = ''; provider = ''; model = ''; reason = ''
    }
    if (-not (Test-OrchChatResultRunDir -Root $Root -Labs $Labs -RunDir $RunDir)) {
        $evidence.reason = 'run directory is not a registered terminal run'
        return $evidence
    }
    try { $runFull = [IO.Path]::GetFullPath($RunDir).TrimEnd('\') } catch { $evidence.reason = 'run path is invalid'; return $evidence }
    $evidence.ok = $true
    $evidence.runDir = $runFull
    $evidence.runId = [IO.Path]::GetFileName($runFull)
    $runJson = Read-OrchChatResultJsonFile -Root $runFull -Path (Join-Path $runFull 'run.json') -MaxBytes $script:OrchChatResultMaxRecordBytes
    $summary = Read-OrchChatResultLines -Root $runFull -Path (Join-Path $runFull 'summary.txt') -MaxBytes $script:OrchChatResultMaxSummaryBytes
    $summaryRecord = $null
    if ($summary.Ok) { $summaryRecord = Get-OrchChatResultSummaryRecord (($summary.Lines -join "`n")) }
    $out = Find-OrchChatResultOutRecord -Root $Root -ThreadDir $ThreadDir -RunDir $runFull -OriginalId $OriginalId
    if ($null -ne $out) {
        $evidence.outRecord = $out.Record
        $evidence.outMessageId = [string]$out.MessageId
    }
    $merged = [ordered]@{}
    foreach ($source in @($summaryRecord, $runJson, $evidence.outRecord)) {
        if ($null -eq $source) { continue }
        foreach ($name in @('ok', 'exitCode', 'timedOut', 'startHung', 'emptyRun', 'errors', 'slotGuard',
            'liveGuard', 'usage', 'model', 'provider', 'labChanges', 'filesWritten', 'tests',
            'testResults', 'checks', 'cost', 'costUsd', 'total_cost_usd', 'currency', 'costEstimated',
            'finishedUtc', 'sessionId', 'threadId', 'terminal')) {
            $v = Get-OrchChatResultProp $source $name $null
            if ($null -ne $v) { $merged[$name] = $v }
        }
    }
    if ($null -ne $evidence.outRecord) {
        $outRun = [string](Get-OrchChatResultProp $evidence.outRecord 'runDir' '')
        if (-not [string]::IsNullOrWhiteSpace($outRun)) { $merged['runDir'] = $outRun }
    }
    if ($null -eq $runJson -and $null -eq $evidence.outRecord -and $null -eq $summaryRecord) {
        $evidence.reason = 'no terminal bridge record'
        return $evidence
    }
    $evidence.record = $merged
    $evidence.provider = [string](Get-OrchChatResultProp $merged 'provider' '')
    $evidence.model = [string](Get-OrchChatResultProp $merged 'model' '')
    return $evidence
}

function Get-OrchChatResultNormalizeProvider {
    param([string] $Provider)
    $p = ([string]$Provider).Trim().ToLowerInvariant()
    if ($p -in @('deepseek', 'codex', 'claude', 'qwen', 'antigravity')) { return $p }
    return ''
}

function Get-OrchChatResultCost {
    param($Record, $Message, $Usage)
    $candidates = @()
    foreach ($source in @($Record, $Message, $Usage)) {
        if ($null -eq $source) { continue }
        foreach ($pair in @(@('costUsd', 'USD'), @('total_cost_usd', 'USD'), @('cost', ''))) {
            $v = Get-OrchChatResultProp $source $pair[0] $null
            if ($null -ne $v) { $candidates += ,@($v, $pair[1], $source) }
        }
    }
    foreach ($candidate in @($candidates)) {
        $raw = $candidate[0]
        $currency = [string]$candidate[1]
        $source = $candidate[2]
        $number = [decimal]0
        if (-not [decimal]::TryParse([string]$raw, [Globalization.NumberStyles]::Number,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { continue }
        if ($number -lt 0 -or $number -gt 1000000000) { continue }
        if ([string]::IsNullOrWhiteSpace($currency)) {
            $currency = [string](Get-OrchChatResultProp $source 'currency' '')
        }
        $estimated = [bool](Get-OrchChatResultProp $source 'estimated' $false)
        if ($null -ne (Get-OrchChatResultProp $source 'costEstimated' $null)) {
            $estimated = [bool](Get-OrchChatResultProp $source 'costEstimated' $false)
        }
        return [ordered]@{
            available = $true; value = [double]$number; currency = $currency.Trim()
            estimated = $estimated; basis = 'recorded provider cost'
        }
    }
    return [ordered]@{ available = $false; value = $null; currency = ''; estimated = $false; basis = '' }
}

function Get-OrchChatResultTests {
    param($Record, [string] $Text)
    $candidate = Get-OrchChatResultProp $Record 'tests' $null
    if ($null -eq $candidate) { $candidate = Get-OrchChatResultProp $Record 'testResults' $null }
    if ($null -eq $candidate) { $candidate = Get-OrchChatResultProp $Record 'checks' $null }
    if ($null -ne $candidate) {
        $summary = ''
        if ($candidate -is [string]) {
            $summary = [string]$candidate
        } elseif ($candidate -is [System.Collections.IDictionary] -or $candidate -is [pscustomobject]) {
            $summary = [string](Get-OrchChatResultProp $candidate 'summary' '')
            if ([string]::IsNullOrWhiteSpace($summary)) {
                $passed = Get-OrchChatResultProp $candidate 'passed' $null
                $failed = Get-OrchChatResultProp $candidate 'failed' $null
                $total = Get-OrchChatResultProp $candidate 'total' $null
                $parts = @()
                if ($null -ne $passed) { $parts += ([string]$passed + ' passed') }
                if ($null -ne $failed) { $parts += ([string]$failed + ' failed') }
                if ($null -ne $total) { $parts += ([string]$total + ' total') }
                if ($parts.Count -gt 0) { $summary = ($parts -join ', ') }
            }
        } elseif ($candidate -is [System.Collections.IEnumerable]) {
            $passed = 0; $failed = 0; $other = 0
            foreach ($item in @($candidate)) {
                $status = ([string](Get-OrchChatResultProp $item 'status' '')).ToLowerInvariant()
                if ($status -in @('pass', 'passed', 'ok')) { $passed++ }
                elseif ($status -in @('fail', 'failed', 'error')) { $failed++ }
                else { $other++ }
            }
            if (($passed + $failed) -gt 0) { $summary = ([string]$passed + ' passed, ' + [string]$failed + ' failed') }
            elseif ($other -gt 0) { $summary = ([string]$other + ' checked') }
        }
        $summary = ConvertTo-OrchChatResultPublicText $summary 160
        if (-not [string]::IsNullOrWhiteSpace($summary)) {
            return [ordered]@{ available = $true; summary = $summary; basis = 'recorded' }
        }
    }
    $m = [regex]::Match([string]$Text, '(?im)^\s*(?:tests?|test results?|checks?)\s*[:=]\s*(.{1,160})$')
    if ($m.Success) {
        $summary = ConvertTo-OrchChatResultPublicText $m.Groups[1].Value.Trim() 160
        if (-not [string]::IsNullOrWhiteSpace($summary)) {
            return [ordered]@{ available = $true; summary = $summary; basis = 'agent-reported' }
        }
    }
    return [ordered]@{ available = $false; summary = ''; basis = '' }
}

function Get-OrchChatResultFiles {
    param([string] $Root, [string] $Lab, $Record, $Message)
    $result = [ordered]@{ available = $false; count = 0; basis = ''; items = @(); reason = '' }
    $labChanges = Get-OrchChatResultProp $Record 'labChanges' $null
    if ($null -ne $labChanges) {
        $ok = Get-OrchChatResultProp $labChanges 'ok' $null
        if ($null -eq $ok -or [bool]$ok) {
            $count = Get-OrchChatResultProp $labChanges 'count' $null
            if ($null -ne $count) {
                $parsed = 0
                if ([int]::TryParse([string]$count, [ref]$parsed) -and $parsed -ge 0) { $result.count = $parsed }
            }
            $items = @()
            foreach ($line in @(Get-OrchChatResultProp $labChanges 'changes' @())) {
                $m = [regex]::Match([string]$line, '^\s*(added|modified|deleted|renamed)\s+(.+)$')
                if (-not $m.Success) { continue }
                $kind = $m.Groups[1].Value.ToLowerInvariant()
                if ($kind -eq 'renamed') { $kind = 'modified' }
                $link = ConvertTo-OrchChatResultFileLink -Root $Root -Lab $Lab -Path $m.Groups[2].Value -Change $kind
                if ($null -ne $link) { $items += $link }
            }
            if ($items.Count -gt 0) {
                $result.available = $true; $result.basis = 'recorded lab changes'
                $result.items = @($items | Select-Object -First $script:OrchChatResultMaxFileItems)
                if ($result.count -le 0) { $result.count = $items.Count }
                return $result
            }
            if ($result.count -eq 0) {
                $result.available = $true; $result.basis = 'recorded lab changes'
                return $result
            }
            $result.reason = ([string]$result.count + ' changed file(s) recorded; paths were not recorded')
            return $result
        }
    }
    $reported = @(Get-OrchChatResultProp $Record 'filesWritten' @())
    if ($reported.Count -eq 0) { $reported = @(Get-OrchChatResultProp $Message 'filesWritten' @()) }
    $items = @()
    foreach ($path in @($reported)) {
        $link = ConvertTo-OrchChatResultFileLink -Root $Root -Lab $Lab -Path ([string]$path) -Change 'reported'
        if ($null -ne $link) { $items += $link }
    }
    if ($items.Count -gt 0) {
        $result.available = $true; $result.basis = 'agent-reported'; $result.count = $items.Count
        $result.items = @($items | Select-Object -First $script:OrchChatResultMaxFileItems)
        return $result
    }
    if ($reported.Count -gt 0) {
        $result.reason = 'reported file paths were not valid public lab-relative paths'
    }
    return $result
}
