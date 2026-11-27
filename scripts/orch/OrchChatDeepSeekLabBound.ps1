# OrchChatDeepSeekLabBound.ps1 - lab recency/window selection and the collapsed summary row.
# Windows PowerShell 5.1 only. This partial defines helpers; it performs no I/O.
$script:OrchChatDeepSeekLabDays = 3
$script:OrchChatDeepSeekLabLimit = 60

function Select-OrchChatDeepSeekLabGroups {
    param(
        $Groups, $Candidates = @(), [int] $LabDays = -1, [int] $LabLimit = -1,
        [datetime] $Now = [DateTime]::UtcNow
    )

    $days = $LabDays
    if ($days -eq -1) { $days = [int]$script:OrchChatDeepSeekLabDays }
    if ($days -lt 0) { $days = 0 }

    $limit = $LabLimit
    if ($limit -eq -1) { $limit = [int]$script:OrchChatDeepSeekLabLimit }
    if ($limit -lt 0) { $limit = 0 }

    $allLabs = @($Groups).Count
    $cutoff = $Now.ToUniversalTime().AddDays(-$days)
    $eligible = @()
    $oldIndex = 0
    foreach ($group in @($Groups)) {
        $arrayIndex = $oldIndex
        $oldIndex++
        if ($null -eq $group) { continue }

        $groupIndex = $arrayIndex
        $indexValue = $null
        if ($group -is [System.Collections.IDictionary]) {
            if ($group.Contains('Index')) { $indexValue = $group['Index'] }
        } else {
            $indexProperty = $group.PSObject.Properties['Index']
            if ($null -ne $indexProperty) { $indexValue = $indexProperty.Value }
        }
        if ($null -ne $indexValue) {
            try { $groupIndex = [int]$indexValue } catch { $groupIndex = $arrayIndex }
        }

        $newest = $null
        $anyRunning = $false
        foreach ($item in @($group.Sorted)) {
            if ($null -eq $item) { continue }
            if (-not [bool]$item.Ended) { $anyRunning = $true }
            $date = $item.Date
            if ($null -eq $date) { continue }
            if (-not ($date -is [datetime])) {
                try { $date = [datetime]$date } catch { continue }
            }
            if ($null -eq $newest -or $date -gt $newest) { $newest = $date }
        }

        $recent = $true
        if ($days -gt 0) {
            $recent = $false
            if ($null -ne $newest) { $recent = ($newest -ge $cutoff) }
        }
        if (-not $anyRunning -and -not $recent) { continue }

        $eligible += ,([pscustomobject]@{
            Group = $group; OldIndex = [int]$groupIndex; Newest = $newest
            Running = [bool]$anyRunning; LabRowName = [string]$group.LabRowName
        })
    }

    $sorted = @($eligible | Sort-Object `
        @{ Expression = { if ($_.Running) { 0 } else { 1 } } }, `
        @{ Expression = { if ($null -eq $_.Newest) { [long]0 } else { $_.Newest.Ticks } }; Descending = $true }, `
        @{ Expression = { [string]$_.LabRowName } })

    $keepCount = $sorted.Count
    if ($limit -gt 0 -and $limit -lt $keepCount) { $keepCount = $limit }
    $keptEntries = @()
    if ($keepCount -gt 0) { $keptEntries = @($sorted[0..($keepCount - 1)]) }
    $olderEntries = @()
    if ($keepCount -lt $sorted.Count) { $olderEntries = @($sorted[$keepCount..($sorted.Count - 1)]) }

    $keptGroups = @()
    $newIndexByOld = @{}
    for ($i = 0; $i -lt $keptEntries.Count; $i++) {
        $keptGroups += ,$keptEntries[$i].Group
        $newIndexByOld[[string]$keptEntries[$i].OldIndex] = [int]$i
    }

    $keptCandidates = @()
    foreach ($candidate in @($Candidates)) {
        if ($null -eq $candidate) { continue }
        $candidateIndex = 0
        try { $candidateIndex = [int]$candidate.GroupIndex } catch { continue }
        $key = [string]$candidateIndex
        if (-not $newIndexByOld.ContainsKey($key)) { continue }
        $candidate.GroupIndex = [int]$newIndexByOld[$key]
        $keptCandidates += ,$candidate
    }

    return [pscustomobject]@{
        Groups = @($keptGroups)
        AllLabs = [int]$allLabs
        OlderLabs = [int]$olderEntries.Count
        HiddenLabs = [int]($allLabs - $keptGroups.Count)
        EligibleLabs = [int]$sorted.Count
        KeptLabs = [int]$keptGroups.Count
        LabDays = [int]$days
        LabLimit = [int]$limit
        Candidates = @($keptCandidates)
    }
}

function New-OrchChatDeepSeekLabSummaryRow {
    param([int] $Count)
    return [ordered]@{
        name = 'lab-older'; title = ("$Count older labs"); state = 'idle'
        carrier = 'deepseek'; driver = 'deepseek'; lastUtc = ''; status = ''; parent = ''; depth = 1
        spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''; sessionId = ''; cliSessionId = ''
        model = ''; isArchived = $false; isOlder = $false; readOnly = $true; kind = 'lab-summary'
        thread = ''; run = ''; cwd = ''; pending = $false
    }
}
