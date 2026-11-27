# OrchDispatchCompareRebuild.ps1 - rebuild the compare summary from recorded per-task files.
# It makes no ranker call and reads no tasks except the rebuilt record set. It writes only
# summary.json and summary.txt under the resolved compare root. Windows PowerShell 5.1 only.

# Read test-state\compare\per-task\*.json, then put one record per task in task order.
# With tasks.json, a record must match index + task text (+ expected when expected is set);
# the record named by its own "file" field wins a tie. Without tasks.json the records are
# grouped by index and one per index is chosen by file name, then newest last-write time.
function Get-OrchDispatchCompareRebuiltRecordSet {
    param([string] $CompareRoot)

    $perTaskDir = Join-Path $CompareRoot 'per-task'
    if (-not [IO.Directory]::Exists($perTaskDir)) {
        Stop-OrchDispatchCompareUsage "rebuild: per-task directory not found: $perTaskDir"
    }
    $perTaskDir = [IO.Path]::GetFullPath($perTaskDir)

    $entries = @()
    try {
        $files = @(Get-ChildItem -LiteralPath $perTaskDir -Filter '*.json' -File -ErrorAction Stop |
            Sort-Object -Property Name)
    } catch { $files = @() }
    foreach ($file in $files) {
        try {
            $record = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($file.FullName)) -ErrorAction Stop
        } catch { continue }
        $entries += [pscustomobject]@{
            Record = $record
            Name = [string]$file.Name
            LastWriteTimeUtc = $file.LastWriteTimeUtc
        }
    }

    $tasksPath = Join-Path $CompareRoot 'tasks.json'
    $tasksFullPath = ''
    $chosen = @()

    if ([IO.File]::Exists($tasksPath)) {
        $tasksFullPath = [IO.Path]::GetFullPath($tasksPath)
        try {
            $parsedTasks = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($tasksFullPath)) -ErrorAction Stop
        } catch {
            Stop-OrchDispatchCompareUsage "rebuild: tasks.json is not valid JSON: $($_.Exception.Message)"
        }
        if ($parsedTasks -is [Array]) { $taskItems = @($parsedTasks) }
        elseif ($null -ne (Get-OrchDispatchCompareValue $parsedTasks 'tasks')) {
            $taskItems = @((Get-OrchDispatchCompareValue $parsedTasks 'tasks'))
        } else { $taskItems = @($parsedTasks) }

        for ($i = 0; $i -lt $taskItems.Count; $i++) {
            $taskItem = $taskItems[$i]
            $taskText = ([string](Get-OrchDispatchCompareValue $taskItem 'task')).Trim()
            $taskExpected = ([string](Get-OrchDispatchCompareValue $taskItem 'expected')).Trim()
            $taskNumber = $i + 1

            $sameIndex = @()
            foreach ($entry in $entries) {
                $entryIndex = 0
                if (-not [int]::TryParse([string](Get-OrchDispatchCompareValue $entry.Record 'index'), [ref]$entryIndex)) { continue }
                if ($entryIndex -eq $taskNumber) { $sameIndex += $entry }
            }

            $matched = @()
            foreach ($entry in $sameIndex) {
                $entryTask = ([string](Get-OrchDispatchCompareValue $entry.Record 'task')).Trim()
                if (-not [string]::Equals($entryTask, $taskText, [StringComparison]::Ordinal)) { continue }
                if ($taskExpected -ne '') {
                    $entryExpected = ([string](Get-OrchDispatchCompareValue $entry.Record 'expected')).Trim()
                    if (-not [string]::Equals($entryExpected, $taskExpected, [StringComparison]::Ordinal)) { continue }
                }
                $matched += $entry
            }
            # The index-only fallback is only used when the full task/expected match found nothing.
            if ($matched.Count -eq 0) { $matched = @($sameIndex) }
            if ($matched.Count -eq 0) {
                Stop-OrchDispatchCompareUsage "rebuild: no per-task record for task $taskNumber"
            }

            $selected = $null
            foreach ($entry in $matched) {
                $ownFile = [string](Get-OrchDispatchCompareValue $entry.Record 'file')
                if ([string]::Equals($entry.Name, $ownFile, [StringComparison]::OrdinalIgnoreCase)) {
                    $selected = $entry
                    break
                }
            }
            if ($null -eq $selected) { $selected = $matched[0] }
            $chosen += $selected.Record
        }
    } else {
        $groups = @{}
        foreach ($entry in $entries) {
            $entryIndex = -1
            if (-not [int]::TryParse([string](Get-OrchDispatchCompareValue $entry.Record 'index'), [ref]$entryIndex)) { continue }
            if (-not $groups.ContainsKey($entryIndex)) { $groups[$entryIndex] = @() }
            $groups[$entryIndex] = @($groups[$entryIndex]) + @($entry)
        }
        foreach ($entryIndex in @($groups.Keys | Sort-Object)) {
            $group = @($groups[$entryIndex])
            $preferred = @()
            foreach ($entry in $group) {
                $ownFile = [string](Get-OrchDispatchCompareValue $entry.Record 'file')
                if ([string]::Equals($entry.Name, $ownFile, [StringComparison]::OrdinalIgnoreCase)) {
                    $preferred += $entry
                }
            }
            if ($preferred.Count -eq 0) { $preferred = $group }
            $selected = @($preferred | Sort-Object -Property `
                @{ Expression = { $_.LastWriteTimeUtc }; Descending = $true },
                @{ Expression = { $_.Name }; Descending = $false })[0]
            $chosen += $selected.Record
        }
    }

    return [pscustomobject][ordered]@{
        Records = @($chosen)
        TasksPath = $tasksFullPath
        PerTaskDir = $perTaskDir
        Count = $chosen.Count
    }
}

# Pure summariser: no ranker, no task file, only the records in $RecordSet. The schema and
# recommendation order match OrchDispatchCompare.ps1 exactly.
function Get-OrchDispatchCompareRebuiltSummary {
    param($RecordSet, [string] $Root, [string] $CompareRoot)

    $records = @(Get-OrchDispatchCompareValue $RecordSet 'Records')
    $taskCount = $records.Count
    $tasksPath = [string](Get-OrchDispatchCompareValue $RecordSet 'TasksPath')
    $perTaskDir = [string](Get-OrchDispatchCompareValue $RecordSet 'PerTaskDir')
    if ([string]::IsNullOrWhiteSpace($perTaskDir)) { $perTaskDir = Join-Path $CompareRoot 'per-task' }

    $handoffRoot = ''
    if (Test-Path function:Get-OrchDispatchHandoffRoot) {
        $handoffRoot = [string](Get-OrchDispatchHandoffRoot -Root $Root)
    }

    $stats = @{}
    foreach ($rankerName in @('qwen', 'flash')) {
        $pickCount = 0
        $hitCount = 0
        $checksPassed = 0
        $totalTokens = [long]0
        $times = @()
        $errorCount = 0
        $errorTasks = @()

        for ($i = 0; $i -lt $taskCount; $i++) {
            $record = $records[$i]
            $ranker = Get-OrchDispatchCompareValue $record $rankerName
            $pick = [string](Get-OrchDispatchCompareValue $ranker 'pick')
            if (-not [string]::IsNullOrWhiteSpace($pick)) { $pickCount++ }
            if ([bool](Get-OrchDispatchCompareValue $ranker 'hit')) { $hitCount++ }
            if ([bool](Get-OrchDispatchCompareValue $ranker 'checksPassed')) { $checksPassed++ }

            $timeRaw = Get-OrchDispatchCompareValue $ranker 'timeMs'
            if ($null -ne $timeRaw) { $times += @($timeRaw) }

            $tokenValue = [long]0
            if ([long]::TryParse([string](Get-OrchDispatchCompareValue $ranker 'tokens'), [ref]$tokenValue)) {
                $totalTokens = [long]$totalTokens + [long]$tokenValue
            }

            $okRaw = Get-OrchDispatchCompareValue $ranker 'ok'
            $errorText = [string](Get-OrchDispatchCompareValue $ranker 'error')
            if ((-not [bool]$okRaw) -or (-not [string]::IsNullOrWhiteSpace($errorText))) {
                $errorCount++
                $recordIndex = 0
                if (-not [int]::TryParse([string](Get-OrchDispatchCompareValue $record 'index'), [ref]$recordIndex)) {
                    $recordIndex = $i + 1
                }
                $errorTasks += $recordIndex
            }
        }

        $hitRate = 0.0
        if ($taskCount -gt 0) { $hitRate = [math]::Round(([double]$hitCount * 100.0) / $taskCount, 1) }
        $median = [double](Get-OrchDispatchMedian -Values @($times))
        $stats[$rankerName] = [ordered]@{
            pickCount = $pickCount
            hitCount = $hitCount
            hitRate = $hitRate
            checksPassed = $checksPassed
            checksTotal = $taskCount
            medianRaw = [double]$median
            medianTimeMs = [math]::Round([double]$median, 1)
            totalTokens = [long]$totalTokens
            errorCount = $errorCount
            errors = @($errorTasks)
        }
    }

    $compared = 0
    $agreed = 0
    $perTaskRows = @()
    for ($i = 0; $i -lt $taskCount; $i++) {
        $record = $records[$i]
        $qwenRecord = Get-OrchDispatchCompareValue $record 'qwen'
        $flashRecord = Get-OrchDispatchCompareValue $record 'flash'
        $qwenPick = [string](Get-OrchDispatchCompareValue $qwenRecord 'pick')
        $flashPick = [string](Get-OrchDispatchCompareValue $flashRecord 'pick')
        $bothProduced = ((-not [string]::IsNullOrWhiteSpace($qwenPick)) -and
            (-not [string]::IsNullOrWhiteSpace($flashPick)))
        $comparedRaw = Get-OrchDispatchCompareValue $record 'compared'
        if ($null -eq $comparedRaw) { $isCompared = $bothProduced } else { $isCompared = [bool]$comparedRaw }
        if ($isCompared) { $compared++ }
        $agree = [bool](Get-OrchDispatchCompareValue $record 'agree')
        if ($agree) { $agreed++ }

        $rowIndex = 0
        if (-not [int]::TryParse([string](Get-OrchDispatchCompareValue $record 'index'), [ref]$rowIndex)) {
            $rowIndex = $i + 1
        }
        $perTaskRows += [ordered]@{
            index = $rowIndex
            task = [string](Get-OrchDispatchCompareValue $record 'task')
            expected = [string](Get-OrchDispatchCompareValue $record 'expected')
            file = [string](Get-OrchDispatchCompareValue $record 'file')
            agree = $agree
            qwenPick = $qwenPick
            flashPick = $flashPick
            qwenHit = [bool](Get-OrchDispatchCompareValue $qwenRecord 'hit')
            flashHit = [bool](Get-OrchDispatchCompareValue $flashRecord 'hit')
        }
    }

    $agreementPercent = 0.0
    if ($compared -gt 0) {
        $agreementPercent = [math]::Round(([double]$agreed * 100.0) / $compared, 1)
    }

    $qwenStats = $stats['qwen']
    $flashStats = $stats['flash']
    $recommended = 'qwen'
    if ([int]$flashStats['hitCount'] -gt [int]$qwenStats['hitCount']) { $recommended = 'flash' }
    elseif ([int]$flashStats['hitCount'] -eq [int]$qwenStats['hitCount']) {
        if ([int]$flashStats['checksPassed'] -gt [int]$qwenStats['checksPassed']) { $recommended = 'flash' }
        elseif ([int]$flashStats['checksPassed'] -eq [int]$qwenStats['checksPassed'] -and
            [double]$flashStats['medianRaw'] -lt [double]$qwenStats['medianRaw']) { $recommended = 'flash' }
    }

    $qwenSummary = [ordered]@{
        pickCount = [int]$qwenStats['pickCount']; hitCount = [int]$qwenStats['hitCount']
        hitRate = [double]$qwenStats['hitRate']; checksPassed = [int]$qwenStats['checksPassed']
        checksTotal = [int]$qwenStats['checksTotal']; medianTimeMs = [double]$qwenStats['medianTimeMs']
        totalTokens = [long]$qwenStats['totalTokens']; errorCount = [int]$qwenStats['errorCount']
        errors = @($qwenStats['errors'])
    }
    $flashSummary = [ordered]@{
        pickCount = [int]$flashStats['pickCount']; hitCount = [int]$flashStats['hitCount']
        hitRate = [double]$flashStats['hitRate']; checksPassed = [int]$flashStats['checksPassed']
        checksTotal = [int]$flashStats['checksTotal']; medianTimeMs = [double]$flashStats['medianTimeMs']
        totalTokens = [long]$flashStats['totalTokens']; errorCount = [int]$flashStats['errorCount']
        errors = @($flashStats['errors'])
    }

    $summary = [ordered]@{
        generatedUtc = ([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture))
        tasks = $taskCount
        tasksFile = $tasksPath
        handoffRoot = $handoffRoot
        max = $taskCount
        compared = $compared
        agreed = $agreed
        agreementPercent = $agreementPercent
        agreement = $agreementPercent
        recommended = $recommended
        ranker = [ordered]@{ qwen = $qwenSummary; flash = $flashSummary }
        qwen = $qwenSummary
        flash = $flashSummary
        hit = [ordered]@{ qwen = [double]$qwenStats['hitRate']; flash = [double]$flashStats['hitRate'] }
        hitCount = [ordered]@{ qwen = [int]$qwenStats['hitCount']; flash = [int]$flashStats['hitCount'] }
        checks = [ordered]@{ qwen = [int]$qwenStats['checksPassed']; flash = [int]$flashStats['checksPassed'] }
        medianTimeMs = [ordered]@{
            qwen = [double]$qwenStats['medianTimeMs']; flash = [double]$flashStats['medianTimeMs']
        }
        tokens = [ordered]@{ qwen = [long]$qwenStats['totalTokens']; flash = [long]$flashStats['totalTokens'] }
        errors = [ordered]@{ qwen = [int]$qwenStats['errorCount']; flash = [int]$flashStats['errorCount'] }
        perTask = @($perTaskRows)
        perTaskDir = $perTaskDir
        summaryPath = (Join-Path $CompareRoot 'summary.txt')
        summaryJsonPath = (Join-Path $CompareRoot 'summary.json')
    }
    return $summary
}

# Rebuild only the two summary files. real-run.log is read for the side-by-side report, but
# the comparison itself uses only the normal summary lines, so trailing report lines do not
# change match=yes|no.
function Invoke-OrchDispatchCompareRebuild {
    param($Parsed, [string] $Root)

    if (-not (Test-Path function:Get-OrchDispatchCompareOutputRoot)) {
        Stop-OrchDispatchCompareUsage 'rebuild: Get-OrchDispatchCompareOutputRoot is not loaded (OrchDispatchCompareOutput.ps1)'
    }
    $outDir = Get-OrchDispatchCompareOption $Parsed 'outdir'
    $compareRoot = [string](Get-OrchDispatchCompareOutputRoot -Root $Root -OutDir $outDir)
    if ([string]::IsNullOrWhiteSpace($compareRoot)) {
        Stop-OrchDispatchCompareUsage 'rebuild: compare output root is empty'
    }
    $compareRoot = [IO.Path]::GetFullPath($compareRoot)

    $recordSet = Get-OrchDispatchCompareRebuiltRecordSet -CompareRoot $compareRoot
    $summary = Get-OrchDispatchCompareRebuiltSummary -RecordSet $recordSet -Root $Root -CompareRoot $compareRoot

    $summaryLines = @(Format-OrchDispatchCompareSummary -Summary $summary)
    $lines = @($summaryLines)
    $lines += ''
    $lines += 'rebuilt vs real-run.log'

    $realPath = Join-Path $compareRoot 'real-run.log'
    if (-not [IO.File]::Exists($realPath)) {
        $lines += 'real-run.log: (absent)'
    } else {
        $realLines = @()
        $realText = [IO.File]::ReadAllText($realPath)
        foreach ($realLine in ($realText -split "\r?\n")) {
            if ([string]::IsNullOrWhiteSpace($realLine)) { continue }
            $realLines += $realLine
        }
        $maxLines = [math]::Max($realLines.Count, $summaryLines.Count)
        for ($i = 0; $i -lt $maxLines; $i++) {
            $realLine = ''
            if ($i -lt $realLines.Count) { $realLine = [string]$realLines[$i] }
            $builtLine = ''
            if ($i -lt $summaryLines.Count) { $builtLine = [string]$summaryLines[$i] }
            $lines += ("  {0,-34} | {1}" -f $realLine, $builtLine)
        }
        $match = ($realLines.Count -eq $summaryLines.Count)
        if ($match) {
            for ($i = 0; $i -lt $realLines.Count; $i++) {
                if (-not [string]::Equals([string]$realLines[$i], [string]$summaryLines[$i],
                    [StringComparison]::Ordinal)) {
                    $match = $false
                    break
                }
            }
        }
        if ($match) { $lines += 'match=yes' } else { $lines += 'match=no' }
    }

    $summaryPath = Join-Path $compareRoot 'summary.txt'
    $summaryJsonPath = Join-Path $compareRoot 'summary.json'
    # summary.txt keeps the normal ten-line shape; the side-by-side block is console output.
    Write-OrchDispatchCompareTextFile $summaryJsonPath ((ConvertTo-Json -InputObject $summary -Depth 12) + "`n")
    Write-OrchDispatchCompareTextFile $summaryPath (($summaryLines -join "`n") + "`n")
    return (New-OrchDispatchCompareOutput -Text $lines -Data $summary)
}
