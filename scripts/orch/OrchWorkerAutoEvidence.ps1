# OrchWorkerAutoEvidence.ps1 - bounded, read-only calibration evidence for Worker Auto.
# Input is ONLY <StateRoot>\assignments\assignments.json task metadata and the T25c flat
# <StateRoot>\assignments\trials.jsonl ledger. A task consents to calibration only when it has
# routingTaskType set to one of the three existing buckets and evidenceKind='measured'.
# No test-state import, catalog/expected.json import, notes exposure, network or key read.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Read-OrchWorkerAutoJsonLines)) {
    . (Join-Path $PSScriptRoot 'OrchWorkerAutoJson.ps1')
}
$script:OrchWorkerAutoEvidenceMaxAgeSeconds = 604800   # 7 days
$script:OrchWorkerAutoSyntheticPattern =
    '(?i)(?:^|[^a-z])(?:synthetic|fake|seam|not[-_ ]?run|manual|unscored)(?:[^a-z]|$)'

function Get-OrchWorkerAutoConsentedTasks {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'assignments') 'assignments.json'
    $file = Read-OrchWorkerAutoJson -Root $Root -Path $path -MaxBytes $script:OrchWorkerAutoAssignmentsMaxBytes
    if (-not $file.ok) { return [pscustomobject]@{ ok = $false; tasks = @(); reason = 'assignments metadata ' + $file.reason } }
    $tasksMember = Get-OrchWorkerAutoMember $file.value 'tasks'
    if (-not $tasksMember.present) { return [pscustomobject]@{ ok = $true; tasks = @(); reason = '' } }
    $tasks = @()
    foreach ($task in @($tasksMember.value)) {
        if ($null -eq $task) { continue }
        $idMember = Get-OrchWorkerAutoMember $task 'id'
        $typeMember = Get-OrchWorkerAutoMember $task 'routingTaskType'
        $evidenceMember = Get-OrchWorkerAutoMember $task 'evidenceKind'
        if (-not $idMember.present -or $idMember.value -isnot [string]) { continue }
        if (-not $typeMember.present -or $typeMember.value -isnot [string]) { continue }
        if (-not $evidenceMember.present -or $evidenceMember.value -isnot [string]) { continue }
        $id = ([string]$idMember.value).Trim()
        $type = ([string]$typeMember.value).Trim().ToLowerInvariant()
        $kind = ([string]$evidenceMember.value).Trim().ToLowerInvariant()
        if ([string]::IsNullOrWhiteSpace($id) -or $id.Length -gt 200) { continue }
        if (@('small-classification-summary','fully-specified-implementation','reasoning-review') -notcontains $type) { continue }
        if ($kind -ne 'measured') { continue }
        $flagged = $false
        foreach ($marker in @('synthetic','fake','seam')) {
            $member = Get-OrchWorkerAutoMember $task $marker
            if (-not $member.present) { continue }
            if ($member.value -is [bool] -and [bool]$member.value) { $flagged = $true; break }
            if ($member.value -is [string] -and -not [string]::IsNullOrWhiteSpace([string]$member.value)) { $flagged = $true; break }
        }
        if ($flagged) { continue }
        $minScore = 0.8
        $minMember = Get-OrchWorkerAutoMember $task 'minScore'
        if ($minMember.present) {
            $parsed = ConvertTo-OrchWorkerAutoNumber $minMember.value 0.000001 1.0
            if ($parsed.ok) { $minScore = [double]$parsed.value }
        }
        $tasks += [pscustomobject]@{ id = $id; routingTaskType = $type; evidenceKind = $kind; minScore = $minScore }
    }
    return [pscustomobject]@{ ok = $true; tasks = @($tasks); reason = '' }
}

function Get-OrchWorkerAutoIdentityMap {
    param($Candidates)
    $map = @{}
    foreach ($candidate in @($Candidates)) {
        if ($null -eq $candidate) { continue }
        $id = [string]$candidate.id
        switch ($id) {
            'luna' { $map[$id] = [pscustomobject]@{ agent = 'codex'; model = 'gpt-6.2-astra' } }; 'sol' { $map[$id] = [pscustomobject]@{ agent = 'codex'; model = 'gpt-6.2-astra' } }
            'local' { $map[$id] = [pscustomobject]@{ agent = 'local'; model = 'qwen2.5-coder:7b' } }
            'deepseek' { $model = [string]$candidate.model; if (-not [string]::IsNullOrWhiteSpace($model)) { $map[$id] = [pscustomobject]@{ agent = 'deepseek'; model = $model } } }
            'antigravity' { $model = [string]$candidate.model; if ([string]::IsNullOrWhiteSpace($model)) { $model = 'gemini-4-hydrogen-high' }; $map[$id] = [pscustomobject]@{ agent = 'antigravity'; model = $model } }
        }
    }
    return $map
}

function Test-OrchWorkerAutoTrialRecord {
    param($Record, $Task, $IdentityMap, [DateTime] $NowUtc)
    $fail = { param($Category) [pscustomobject]@{ ok = $false; category = $Category; row = $null } }
    if ($null -eq $Record -or $Record -is [string] -or $Record -is [ValueType]) { return (& $fail 'invalid') }
    $taskId = Get-OrchWorkerAutoMember $Record 'taskId'
    $agent = Get-OrchWorkerAutoMember $Record 'agent'
    $model = Get-OrchWorkerAutoMember $Record 'model'
    $trialId = Get-OrchWorkerAutoMember $Record 'trialId'
    $sampleId = Get-OrchWorkerAutoMember $Record 'sampleId'
    $utc = Get-OrchWorkerAutoMember $Record 'utc'
    $ok = Get-OrchWorkerAutoMember $Record 'ok'
    $score = Get-OrchWorkerAutoMember $Record 'score'
    $scorer = Get-OrchWorkerAutoMember $Record 'scorer'
    $notes = Get-OrchWorkerAutoMember $Record 'notes'
    foreach ($member in @($taskId, $agent, $model, $trialId, $sampleId, $utc, $scorer)) {
        if (-not $member.present -or $member.value -isnot [string]) { return (& $fail 'invalid') }
    }
    if (-not $ok.present -or $ok.value -isnot [bool]) { return (& $fail 'invalid') }
    if ([string]$taskId.value -ine [string]$Task.id) { return (& $fail 'other-task') }
    $agentText = ([string]$agent.value).Trim()
    $modelText = ([string]$model.value).Trim()
    $trialText = ([string]$trialId.value).Trim()
    $sampleText = ([string]$sampleId.value).Trim()
    $scorerText = ([string]$scorer.value).Trim()
    if ($agentText.Length -lt 1 -or $agentText.Length -gt 120 -or
        $modelText.Length -lt 1 -or $modelText.Length -gt 120 -or
        $trialText.Length -lt 1 -or $trialText.Length -gt 200 -or
        $sampleText.Length -lt 1 -or $sampleText.Length -gt 200 -or
        $scorerText.Length -lt 1 -or $scorerText.Length -gt 80) { return (& $fail 'invalid') }
    $workerId = $null
    foreach ($key in @($IdentityMap.Keys)) {
        $identity = $IdentityMap[$key]
        if ([string]$identity.agent -ieq $agentText -and [string]$identity.model -ieq $modelText) { $workerId = [string]$key; break }
    }
    if ([string]::IsNullOrWhiteSpace($workerId)) { return (& $fail 'identity') }
    $notesText = ''
    if ($notes.present -and $null -ne $notes.value) {
        if ($notes.value -isnot [string]) { return (& $fail 'invalid') }
        $notesText = [string]$notes.value
    }
    foreach ($marker in @('synthetic','fake','seam','notRun','not_run','manual','unscored')) {
        $member = Get-OrchWorkerAutoMember $Record $marker
        if (-not $member.present) { continue }
        if ($member.value -is [bool] -and [bool]$member.value) { return (& $fail 'synthetic') }
        if ($member.value -is [string] -and -not [string]::IsNullOrWhiteSpace([string]$member.value)) { return (& $fail 'synthetic') }
    }
    $rowKind = Get-OrchWorkerAutoMember $Record 'evidenceKind'
    if ($rowKind.present) {
        if ($rowKind.value -isnot [string]) { return (& $fail 'invalid') }
        if (([string]$rowKind.value).Trim() -ine 'measured') { return (& $fail 'synthetic') }
    }
    $provenance = @{}
    foreach ($name in @('sourceCommit','catalogSha','promptWrapperVersion','profile','effort')) {
        $member = Get-OrchWorkerAutoMember $Record $name
        if (-not $member.present -or $null -eq $member.value) { $provenance[$name] = ''; continue }
        if ($member.value -isnot [string]) { return (& $fail 'invalid') }
        $value = ([string]$member.value).Trim()
        if ($value.Length -gt 200) { return (& $fail 'invalid') }
        $provenance[$name] = $value
    }
    if ($workerId -in @('luna','sol') -and $provenance['effort'] -ne '' -and $provenance['effort'] -ine $(if ($workerId -eq 'sol') { 'high' } else { 'medium' })) { return (& $fail 'incompatible') }
    $haystack = $notesText + ' ' + $trialText + ' ' + $sampleText + ' ' + $scorerText
    if ([regex]::IsMatch($haystack, $script:OrchWorkerAutoSyntheticPattern)) { return (& $fail 'synthetic') }
    $scorerLower = $scorerText.ToLowerInvariant()
    if (@('none','manual','unscored','not-run','notrun') -contains $scorerLower) { return (& $fail 'unscored') }
    if ($scorerLower -match '(?i)(manual|unavailable|unscored|none|not[-_ ]?run|not[-_ ]?scor|error)') { return (& $fail 'unscored') }
    $when = ConvertTo-OrchWorkerAutoUtc $utc.value
    if ($null -eq $when) { return (& $fail 'stale') }
    if (-not (Test-OrchWorkerAutoFreshUtc -When $when -NowUtc $NowUtc -MaxAgeSeconds $script:OrchWorkerAutoEvidenceMaxAgeSeconds)) {
        return (& $fail 'stale')
    }
    $scored = $null
    if ($score.present -and $null -ne $score.value) {
        $parsedScore = ConvertTo-OrchWorkerAutoNumber $score.value 0 1
        if (-not $parsedScore.ok) { return (& $fail 'invalid') }
        $scored = [double]$parsedScore.value
    }
    if ([bool]$ok.value -and $null -eq $scored) { return (& $fail 'unscored') }
    $metrics = @{}
    foreach ($name in @('inputTokens','outputTokens','cacheReadTokens')) {
        $member = Get-OrchWorkerAutoMember $Record $name
        if (-not $member.present -or $null -eq $member.value) { $metrics[$name] = $null; continue }
        $parsed = ConvertTo-OrchWorkerAutoInteger $member.value 1000000000000
        if (-not $parsed.ok) { return (& $fail 'invalid') }
        $metrics[$name] = [long]$parsed.value
    }
    $costMember = Get-OrchWorkerAutoMember $Record 'costUsd'
    $cost = $null
    if ($costMember.present -and $null -ne $costMember.value) {
        $parsed = ConvertTo-OrchWorkerAutoNumber $costMember.value 0 1000000000
        if (-not $parsed.ok) { return (& $fail 'invalid') }
        $cost = [double]$parsed.value
    }
    $wallMember = Get-OrchWorkerAutoMember $Record 'wallMs'
    $wall = $null
    if ($wallMember.present -and $null -ne $wallMember.value) {
        $parsed = ConvertTo-OrchWorkerAutoNumber $wallMember.value 0 1000000000
        if (-not $parsed.ok) { return (& $fail 'invalid') }
        $wall = [double]$parsed.value
    }
    return [pscustomobject]@{ ok = $true; category = ''; row = [pscustomobject]@{
        taskId = [string]$Task.id; trialId = $trialText; workerId = $workerId; agent = $agentText; model = $modelText
        sampleId = $sampleText; scorer = $scorerLower; utc = $when; runOk = [bool]$ok.value
        score = $scored; costUsd = $cost; wallMs = $wall; provenance = $provenance
    } }
}

function Get-OrchWorkerAutoMedian {
    param($Values)
    $nums = @()
    foreach ($value in @($Values)) {
        if ($null -ne $value) { $nums += [double]$value }
    }
    if ($nums.Count -eq 0) { return $null }
    $sorted = @($nums | Sort-Object)
    $mid = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 1) { return [double]$sorted[$mid] }
    return (([double]$sorted[$mid - 1] + [double]$sorted[$mid]) / 2.0)
}

function Get-OrchWorkerAutoOrderIndex {
    param([string] $Id, $Order)
    $index = 0
    foreach ($candidate in @($Order)) { if ([string]$candidate -ceq $Id) { return $index }; $index++ }
    return 99
}

function Get-OrchWorkerAutoTier {
    param([string] $Id, $Allowance)
    if ($null -ne $Allowance -and $Allowance.ContainsKey($Id)) { return [int]$Allowance[$Id].tier }
    return 0
}

# A metric is usable only when every qualified candidate has complete coverage; a partial
# median must not create a pairwise ordering cycle.
function Get-OrchWorkerAutoMetricCoverage {
    param($Stats)
    $cost = $true; $wall = $true; $count = 0
    foreach ($stat in @($Stats)) {
        $count++
        if ($null -eq $stat.medianCostUsd) { $cost = $false }
        if ($null -eq $stat.medianWallMs) { $wall = $false }
    }
    if ($count -eq 0) { $cost = $false; $wall = $false }
    return [pscustomobject]@{ cost = $cost; wall = $wall }
}

function Select-OrchWorkerAutoBest {
    param($Stats, $Order, $Allowance)
    $coverage = Get-OrchWorkerAutoMetricCoverage $Stats
    $best = $null
    foreach ($stat in @($Stats)) {
        if ($null -eq $best) { $best = $stat; continue }
        $tierA = Get-OrchWorkerAutoTier ([string]$stat.id) $Allowance
        $tierB = Get-OrchWorkerAutoTier ([string]$best.id) $Allowance
        if ($tierA -lt $tierB) { $best = $stat; continue }
        if ($tierA -gt $tierB) { continue }
        if ($coverage.cost) {
            if ([double]$stat.medianCostUsd -lt ([double]$best.medianCostUsd - 1e-12)) { $best = $stat; continue }
            if ([double]$stat.medianCostUsd -gt ([double]$best.medianCostUsd + 1e-12)) { continue }
        }
        if ($coverage.wall) {
            if ([double]$stat.medianWallMs -lt ([double]$best.medianWallMs - 1e-9)) { $best = $stat; continue }
            if ([double]$stat.medianWallMs -gt ([double]$best.medianWallMs + 1e-9)) { continue }
        }
        $orderA = Get-OrchWorkerAutoOrderIndex ([string]$stat.id) $Order
        $orderB = Get-OrchWorkerAutoOrderIndex ([string]$best.id) $Order
        if ($orderA -lt $orderB) { $best = $stat; continue }
        if ($orderA -gt $orderB) { continue }
        if ([string]::CompareOrdinal([string]$stat.id, [string]$best.id) -lt 0) { $best = $stat }
    }
    return $best
}

function Get-OrchWorkerAutoRankingCriterion {
    param($Winner, $Stats, $Allowance)
    if (@($Stats).Count -lt 2) { return 'none' }
    $criteria = @(); $remaining = @($Stats)
    $minTier = 99
    foreach ($stat in $remaining) {
        $tier = Get-OrchWorkerAutoTier ([string]$stat.id) $Allowance
        if ($tier -lt $minTier) { $minTier = $tier }
    }
    $tierSet = @($remaining | Where-Object { (Get-OrchWorkerAutoTier ([string]$_.id) $Allowance) -eq $minTier })
    if ($tierSet.Count -lt $remaining.Count) { $criteria += 'allowance-conservation'; $remaining = $tierSet }
    $coverage = Get-OrchWorkerAutoMetricCoverage $Stats
    if ($coverage.cost -and $remaining.Count -gt 1) {
        $minCost = [double]::MaxValue
        foreach ($stat in $remaining) { if ([double]$stat.medianCostUsd -lt $minCost) { $minCost = [double]$stat.medianCostUsd } }
        $costSet = @($remaining | Where-Object { [double]$_.medianCostUsd -le ($minCost + 1e-12) })
        if ($costSet.Count -lt $remaining.Count) { $criteria += 'comparable-cost'; $remaining = $costSet }
    }
    if ($coverage.wall -and $remaining.Count -gt 1) {
        $minWall = [double]::MaxValue
        foreach ($stat in $remaining) { if ([double]$stat.medianWallMs -lt $minWall) { $minWall = [double]$stat.medianWallMs } }
        $wallSet = @($remaining | Where-Object { [double]$_.medianWallMs -le ($minWall + 1e-9) })
        if ($wallSet.Count -lt $remaining.Count) { $criteria += 'comparable-runtime'; $remaining = $wallSet }
    }
    if ($remaining.Count -gt 1 -or $criteria.Count -eq 0) { $criteria += 'task-policy-order' }
    return ($criteria -join '+')
}

function Get-OrchWorkerAutoNewestTrialId {
    param($Rows)
    $best = ''
    $bestUtc = [DateTime]::MinValue
    foreach ($row in @($Rows)) {
        $stamp = [DateTime]$row.utc
        if ($stamp -gt $bestUtc -or
            ($stamp -eq $bestUtc -and ($best -eq '' -or [string]::CompareOrdinal([string]$row.trialId, $best) -lt 0))) {
            $bestUtc = $stamp
            $best = [string]$row.trialId
        }
    }
    return [pscustomobject]@{ trialId = $best; utc = $bestUtc }
}

function Format-OrchWorkerAutoSafeLabel {
    param([string] $Value, [string] $Fallback)
    $text = ([string]$Value).Trim()
    if ($text -match '^[A-Za-z0-9][A-Za-z0-9._:-]{0,63}$') { return $text }
    return $Fallback
}

function Get-OrchWorkerAutoCommonSamples {
    param($ByCandidate)
    $common = $null
    foreach ($id in @($ByCandidate.Keys)) {
        $set = @{}
        foreach ($row in @($ByCandidate[$id])) { $set[[string]$row.sampleId] = $true }
        if ($null -eq $common) { $common = $set; continue }
        $next = @{}
        foreach ($sample in @($common.Keys)) { if ($set.ContainsKey($sample)) { $next[$sample] = $true } }
        $common = $next
    }
    return $common
}

function Get-OrchWorkerAutoCandidateStats {
    param([string] $Id, $Rows, $Common, [double] $MinScore)
    $seen = @{}
    $runs = 0; $okCount = 0; $scoredCount = 0; $scoreSum = 0.0
    $costs = @(); $walls = @(); $duplicates = 0; $costCount = 0; $wallCount = 0
    foreach ($row in @($Rows)) {
        if (-not $Common.ContainsKey([string]$row.sampleId)) { continue }
        if ($seen.ContainsKey([string]$row.sampleId)) { $duplicates++; continue }
        $seen[[string]$row.sampleId] = $true
        $runs++
        if ([bool]$row.runOk) { $okCount++ }
        if ($null -ne $row.score) { $scoreSum += [double]$row.score; $scoredCount++ }
        if ($null -ne $row.costUsd) { $costs += [double]$row.costUsd; $costCount++ }
        if ($null -ne $row.wallMs) { $walls += [double]$row.wallMs; $wallCount++ }
    }
    $okRate = 0.0
    if ($runs -gt 0) { $okRate = [double]$okCount / [double]$runs }
    $meanScore = $null
    if ($scoredCount -gt 0) { $meanScore = $scoreSum / [double]$scoredCount }
    $medianCost = $null
    if ($runs -gt 0 -and $costCount -eq $runs) { $medianCost = Get-OrchWorkerAutoMedian $costs }
    $medianWall = $null
    if ($runs -gt 0 -and $wallCount -eq $runs) { $medianWall = Get-OrchWorkerAutoMedian $walls }
    $qualified = ($runs -gt 0 -and $scoredCount -gt 0 -and $okRate -ge 0.9 -and
        $null -ne $meanScore -and [double]$meanScore -ge $MinScore)
    return [pscustomobject]@{
        duplicates = $duplicates
        stat = [pscustomobject]@{
            id = $Id; runs = $runs; okCount = $okCount; okRate = $okRate; scored = $scoredCount
            meanScore = $meanScore; medianCostUsd = $medianCost; medianWallMs = $medianWall
            costCoverage = $costCount; wallCoverage = $wallCount; qualified = $qualified; duplicates = $duplicates
        }
    }
}

function Get-OrchWorkerAutoTaskComparison {
    param($Task, $TaskRows, $Order, $Allowance)
    $newest = Get-OrchWorkerAutoNewestTrialId $TaskRows
    if ([string]::IsNullOrWhiteSpace($newest.trialId)) { return $null }
    $trialRows = @($TaskRows | Where-Object { [string]$_.trialId -ceq [string]$newest.trialId })
    if ($trialRows.Count -eq 0) { return $null }
    foreach ($name in @('sourceCommit','catalogSha','promptWrapperVersion')) {
        $values = @{}
        foreach ($row in $trialRows) { $values[[string]$row.provenance[$name]] = $true }
        if ($values.Keys.Count -gt 1) { return $null }
    }
    $byCandidate = @{}
    foreach ($row in $trialRows) {
        $id = [string]$row.workerId
        if (-not $byCandidate.ContainsKey($id)) { $byCandidate[$id] = New-Object System.Collections.ArrayList }
        [void]$byCandidate[$id].Add($row)
    }
    if ($byCandidate.Keys.Count -lt 1) { return $null }
    $profileSeen = @{}; $effortSeen = @{}
    foreach ($row in $trialRows) {
        $id = [string]$row.workerId
        $profile = [string]$row.provenance['profile']; $effort = [string]$row.provenance['effort']
        if ($profileSeen.ContainsKey($id) -and $profileSeen[$id] -cne $profile) { return $null }
        if ($effortSeen.ContainsKey($id) -and $effortSeen[$id] -cne $effort) { return $null }
        $profileSeen[$id] = $profile; $effortSeen[$id] = $effort
    }
    $scorers = @{}
    foreach ($row in $trialRows) { $scorers[[string]$row.scorer] = $true }
    if ($scorers.Keys.Count -ne 1) { return $null }
    $common = Get-OrchWorkerAutoCommonSamples -ByCandidate $byCandidate
    if ($null -eq $common -or $common.Count -eq 0) { return $null }
    $stats = @()
    $duplicates = 0
    foreach ($id in @($byCandidate.Keys)) {
        $computed = Get-OrchWorkerAutoCandidateStats -Id ([string]$id) -Rows @($byCandidate[$id]) `
            -Common $common -MinScore ([double]$Task.minScore)
        $stats += $computed.stat
        $duplicates += [int]$computed.duplicates
    }
    $qualifiedStats = @($stats | Where-Object { [bool]$_.qualified })
    $winner = $null
    $criterion = 'none'
    if ($qualifiedStats.Count -gt 0) {
        $winner = Select-OrchWorkerAutoBest -Stats $qualifiedStats -Order $Order -Allowance $Allowance
        $criterion = Get-OrchWorkerAutoRankingCriterion -Winner $winner -Stats $qualifiedStats -Allowance $Allowance
    }
    return [pscustomobject]@{
        taskId = [string]$Task.id; trialId = [string]$newest.trialId; latestUtc = $newest.utc
        samples = [int]$common.Count; scorer = [string]@($scorers.Keys)[0]
        minScore = [double]$Task.minScore; stats = @($stats)
        winner = $(if ($null -ne $winner) { [string]$winner.id } else { '' })
        winnerStats = $winner; criterion = $criterion; duplicates = $duplicates
        qualified = @($qualifiedStats | ForEach-Object { [string]$_.id })
        evaluated = @($stats | ForEach-Object { [string]$_.id })
        belowFloor = @($stats | Where-Object { -not [bool]$_.qualified } | ForEach-Object { [string]$_.id })
    }
}

function Get-OrchWorkerAutoBenchmark {
    param([string] $Root, [string] $TaskType, $Candidates, $Order, $Allowance, [DateTime] $NowUtc)
    $empty = { param($State, $Reason) [pscustomobject]@{
        state = $State; winner = ''; taskId = ''; trialId = ''; samples = 0; scorer = ''
        minScore = 0.8; stats = @{}; reason = $Reason; duplicates = 0
        qualified = @(); evaluated = @(); belowFloor = @(); criterion = 'none'
    } }
    if (@($Candidates).Count -eq 0) { return (& $empty 'no-comparable' 'no eligible candidates') }
    $consent = Get-OrchWorkerAutoConsentedTasks -Root $Root
    if (-not $consent.ok) { return (& $empty 'unavailable' 'benchmark metadata unavailable') }
    $tasks = @($consent.tasks | Where-Object { [string]$_.routingTaskType -ieq $TaskType })
    if ($tasks.Count -eq 0) { return (& $empty 'no-consent' 'no mapped measured benchmark evidence for this task type') }
    $lines = Read-OrchWorkerAutoJsonLines -Root $Root -Path (Join-Path (Join-Path $Root 'assignments') 'trials.jsonl')
    if (-not $lines.ok) { return (& $empty 'unavailable' ('benchmark ledger ' + $lines.reason)) }
    $identity = Get-OrchWorkerAutoIdentityMap $Candidates
    $taskById = @{}
    foreach ($task in $tasks) {
        $key = ([string]$task.id).ToLowerInvariant()
        if (-not $taskById.ContainsKey($key)) { $taskById[$key] = $task }
    }
    $records = @()
    foreach ($line in @($lines.rows)) {
        $taskIdMember = Get-OrchWorkerAutoMember $line 'taskId'
        if (-not $taskIdMember.present -or $taskIdMember.value -isnot [string]) { continue }
        $key = ([string]$taskIdMember.value).Trim().ToLowerInvariant()
        if (-not $taskById.ContainsKey($key)) { continue }
        $tested = Test-OrchWorkerAutoTrialRecord -Record $line -Task $taskById[$key] -IdentityMap $identity -NowUtc $NowUtc
        if ($tested.ok) { $records += $tested.row }
    }
    if ($records.Count -eq 0) { return (& $empty 'no-comparable' 'no comparable benchmark evidence for this task type') }
    $results = @()
    $evaluations = @()
    foreach ($task in @($taskById.Values)) {
        $taskRows = @($records | Where-Object { [string]$_.taskId -ieq [string]$task.id })
        if ($taskRows.Count -eq 0) { continue }
        $comparison = Get-OrchWorkerAutoTaskComparison -Task $task -TaskRows $taskRows -Order $Order -Allowance $Allowance
        if ($null -eq $comparison) { continue }
        $evaluations += $comparison
        if (@($comparison.qualified).Count -gt 0) { $results += $comparison }
    }
    if ($taskById.Count -gt 1 -and ($evaluations.Count -lt $taskById.Count -or @($evaluations | Where-Object { @($_.qualified).Count -eq 0 }).Count -gt 0)) {
        return (& $empty 'inconclusive' 'mapped benchmark evidence did not qualify every consented task; use task policy order') }
    if ($results.Count -eq 0) {
        if ($evaluations.Count -eq 0) {
            return (& $empty 'no-comparable' 'no comparable benchmark evidence for this task type')
        }
        $latest = $evaluations[0]
        foreach ($evaluation in @($evaluations)) {
            if ($evaluation.latestUtc -gt $latest.latestUtc -or
                ($evaluation.latestUtc -eq $latest.latestUtc -and
                 [string]::CompareOrdinal([string]$evaluation.taskId, [string]$latest.taskId) -lt 0)) { $latest = $evaluation }
        }
        $statMap = @{}
        foreach ($stat in @($latest.stats)) { $statMap[[string]$stat.id] = $stat }
        $unqualifiedReason = 'benchmark evidence exists but no candidate met the quality floors'
        if (@($latest.stats).Count -eq 1) { $unqualifiedReason = 'the single measured candidate did not meet the quality floors' }
        return [pscustomobject]@{
            state = 'unqualified'; winner = ''; taskId = [string]$latest.taskId; trialId = [string]$latest.trialId
            samples = [int]$latest.samples; scorer = [string]$latest.scorer; minScore = [double]$latest.minScore
            stats = $statMap; reason = $unqualifiedReason
            duplicates = [int]$latest.duplicates; qualified = @(); criterion = 'none'
            evaluated = @($latest.evaluated); belowFloor = @($latest.belowFloor)
        }
    }
    $winners = @($results | ForEach-Object { [string]$_.winner } | Sort-Object -Unique)
    if ($winners.Count -gt 1) { return (& $empty 'ambiguous' 'mapped measured benchmark evidence disagrees on the winner') }
    $chosen = $results[0]
    $win = $chosen.winnerStats
    $scoreText = 'n/a'
    if ($null -ne $win.meanScore) { $scoreText = ([double]$win.meanScore).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }
    $rateText = ([double]$win.okRate).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
    $floorText = ([double]$chosen.minScore).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
    $taskLabel = Format-OrchWorkerAutoSafeLabel ([string]$chosen.taskId) 'benchmark-task'
    $trialLabel = Format-OrchWorkerAutoSafeLabel ([string]$chosen.trialId) 'benchmark-trial'
    $scorerLabel = 'other-scorer'
    if (@('exact-normalized','json-format','topics-truth') -contains [string]$chosen.scorer) { $scorerLabel = [string]$chosen.scorer }
    $candidateCount = @($chosen.stats).Count
    $criterion = [string]$chosen.criterion
    if ([string]::IsNullOrWhiteSpace($criterion)) { $criterion = 'task-policy-order' }
    if ($candidateCount -eq 1) { $prefix = 'single measured candidate, no head-to-head comparison; ranking=none; ' }
    else { $prefix = 'ranking=' + $criterion + '; ' }
    $reason = $prefix + 'task ' + $taskLabel + ' trial ' + $trialLabel + ', ' + [string]$chosen.samples +
        ' common samples, scorer ' + $scorerLabel + ', floors score>=' + $floorText +
        ' success>=0.90; ' + $chosen.winner + ' score=' + $scoreText + ' success=' + $rateText
    if ([int]$chosen.duplicates -gt 0) { $reason += '; ' + [string]$chosen.duplicates + ' duplicate sample rows ignored' }
    $statMap = @{}
    foreach ($stat in @($chosen.stats)) { $statMap[[string]$stat.id] = $stat }
    return [pscustomobject]@{
        state = 'qualified'; winner = [string]$chosen.winner; taskId = [string]$chosen.taskId
        trialId = [string]$chosen.trialId; samples = [int]$chosen.samples; scorer = [string]$chosen.scorer
        minScore = [double]$chosen.minScore; stats = $statMap; reason = $reason; duplicates = [int]$chosen.duplicates
        criterion = $criterion
        qualified = @($chosen.qualified); evaluated = @($chosen.evaluated); belowFloor = @($chosen.belowFloor)
    }
}
