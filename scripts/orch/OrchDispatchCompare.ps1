# OrchDispatchCompare.ps1 - Qwen vs Flash ranker comparison for the T18 dispatcher.
# Reads tasks and the handoff copy, runs both rankers once per task, writes only
# test-state\compare\*.json|txt. It never sends, launches, records or mutates state.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchDispatchCompareOutputRoot)) {
    . (Join-Path $PSScriptRoot 'OrchDispatchCompareOutput.ps1')
}

function Get-OrchDispatchCompareValue {
    param($Node, [string] $Name)
    if ($null -eq $Node) { return $null }
    if ($Node -is [System.Collections.IDictionary]) {
        if ($Node.Contains($Name)) { return $Node[$Name] }
        return $null
    }
    $prop = $Node.PSObject.Properties[$Name]
    if ($null -ne $prop) { return $prop.Value }
    return $null
}

function Stop-OrchDispatchCompareUsage {
    param([string] $Message)
    if ($null -ne (Get-Command Throw-Orch -ErrorAction SilentlyContinue)) { Throw-Orch 3 $Message }
    throw $Message
}

# Call a seam by name but pass only the parameters that seam declares, so tests can
# replace a ranker or a lookup with a smaller fake without binding errors.
function Invoke-OrchDispatchCompareSeam {
    param([string] $Command, [hashtable] $Values)
    $cmd = Get-Command $Command -ErrorAction SilentlyContinue
    if ($null -eq $cmd) { throw "compare: $Command is not loaded" }
    $call = @{}
    foreach ($key in $Values.Keys) {
        if ($cmd.Parameters.ContainsKey([string]$key)) { $call[$key] = $Values[$key] }
    }
    return (& $Command @call)
}

function Write-OrchDispatchCompareTextFile {
    param([string] $Path, [string] $Text)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, [string]$Text, (New-Object Text.UTF8Encoding($false)))
}

function New-OrchDispatchCompareOutput {
    param($Text, $Data)
    if ($null -ne (Get-Command New-OrchOutput -ErrorAction SilentlyContinue)) {
        return (New-OrchOutput -Text $Text -Data $Data)
    }
    return [pscustomobject]@{ Text = $Text; Data = $Data }
}

function ConvertTo-OrchDispatchCompareFiles {
    param($Value)
    $out = @()
    foreach ($item in @($Value)) {
        if ($null -eq $item) { continue }
        foreach ($part in ([string]$item -split '[,;]')) {
            $text = $part.Trim()
            if (-not [string]::IsNullOrWhiteSpace($text)) { $out += $text }
        }
    }
    return @($out)
}

function Get-OrchDispatchCompareOption {
    param($Parsed, [string] $Name)
    $options = Get-OrchDispatchCompareValue $Parsed 'Options'
    $value = $null
    if ($null -ne $options) { $value = Get-OrchDispatchCompareValue $options $Name }
    if ($null -eq $value) { $value = Get-OrchDispatchCompareValue $Parsed $Name }
    if ($null -eq $value) { return $null }
    return [string]$value
}

function Get-OrchDispatchCompareSlug {
    param([string] $Text)
    $slug = ([string]$Text).ToLowerInvariant()
    $slug = [regex]::Replace($slug, '[^a-z0-9]+', '-').Trim('-')
    if ($slug.Length -gt 40) { $slug = $slug.Substring(0, 40).Trim('-') }
    if ([string]::IsNullOrWhiteSpace($slug)) { $slug = 'task' }
    return $slug
}

function Format-OrchDispatchCompareNumber {
    param($Value, [int] $Decimals = 1)
    $number = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { $number = 0.0 }
    return ([math]::Round($number, $Decimals)).ToString([Globalization.CultureInfo]::InvariantCulture)
}

# Qwen tokens are the Ollama prompt+eval counts; Flash tokens are its request total.
function Get-OrchDispatchCompareTokens {
    param([string] $Name, $Result)
    if ($Name -eq 'qwen') {
        $timings = Get-OrchDispatchCompareValue $Result 'timings'
        if ($null -ne $timings) {
            $prompt = [long]0
            $eval = [long]0
            $promptRaw = Get-OrchDispatchCompareValue $timings 'promptEvalCount'
            $evalRaw = Get-OrchDispatchCompareValue $timings 'evalCount'
            $promptOk = [long]::TryParse([string]$promptRaw, [ref]$prompt)
            $evalOk = [long]::TryParse([string]$evalRaw, [ref]$eval)
            if (($promptOk -or $evalOk) -and ($prompt + $eval) -gt 0) { return [long]($prompt + $eval) }
        }
    }
    $raw = Get-OrchDispatchCompareValue $Result 'tokens'
    if ($null -eq $raw) { return [long]0 }
    $asLong = [long]0
    if ([long]::TryParse([string]$raw, [ref]$asLong)) { return $asLong }
    $asDouble = 0.0
    if ([double]::TryParse([string]$raw, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$asDouble)) { return [long]$asDouble }
    return [long]0
}

# JSON array [{task,expected,files?}] or one line per task: task<TAB>expected[<TAB>files],
# also task | expected[ | files]. Comment and blank lines are skipped; -Max caps the list.
function ConvertFrom-OrchDispatchTaskFile {
    param([string] $Path, [int] $Max = 20)
    if ([string]::IsNullOrWhiteSpace($Path)) { Stop-OrchDispatchCompareUsage 'usage: tasks file path is required' }
    if (-not [IO.File]::Exists($Path)) { Stop-OrchDispatchCompareUsage "usage: tasks file not found: $Path" }
    $cap = [int]$Max
    if ($cap -lt 1) { $cap = 1 }
    if ($cap -gt 20) { $cap = 20 }
    $raw = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    $items = @()
    $trimmed = $raw.TrimStart()
    if ($trimmed.StartsWith('[') -or $trimmed.StartsWith('{')) {
        try { $parsed = ConvertFrom-Json -InputObject $raw -ErrorAction Stop }
        catch { Stop-OrchDispatchCompareUsage "usage: tasks file is not valid JSON: $($_.Exception.Message)" }
        if ($parsed -is [Array]) { $items = @($parsed) }
        elseif ($null -ne (Get-OrchDispatchCompareValue $parsed 'tasks')) { $items = @((Get-OrchDispatchCompareValue $parsed 'tasks')) }
        else { $items = @($parsed) }
    } else {
        foreach ($line in ($raw -split "\r?\n")) {
            $text = ([string]$line).Trim()
            if ($text.Length -eq 0 -or $text.StartsWith('#')) { continue }
            $items += $text
        }
    }
    $out = @()
    foreach ($item in $items) {
        $task = ''
        $expected = ''
        $files = @()
        if ($item -is [string]) {
            $text = ([string]$item).Trim()
            if ($text.Length -eq 0) { continue }
            if ($text.Contains("`t")) { $parts = $text -split "`t", 3 }
            elseif ($text.Contains('|')) { $parts = $text -split '\|', 3 }
            else { $parts = @($text) }
            $task = ([string]$parts[0]).Trim()
            if ($parts.Count -gt 1) { $expected = ([string]$parts[1]).Trim() }
            if ($parts.Count -gt 2) { $files = @(ConvertTo-OrchDispatchCompareFiles $parts[2]) }
        } else {
            $task = ([string](Get-OrchDispatchCompareValue $item 'task')).Trim()
            $expected = ([string](Get-OrchDispatchCompareValue $item 'expected')).Trim()
            $files = @(ConvertTo-OrchDispatchCompareFiles (Get-OrchDispatchCompareValue $item 'files'))
        }
        if ([string]::IsNullOrWhiteSpace($task)) { continue }
        $out += [pscustomobject]@{ task = $task; expected = $expected; files = @($files) }
        if ($out.Count -ge $cap) { break }
    }
    return @($out)
}

function Get-OrchDispatchMedian {
    param($Values)
    $numbers = @()
    foreach ($value in @($Values)) {
        if ($null -eq $value) { continue }
        $number = 0.0
        if ([double]::TryParse([string]$value, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { $numbers += $number }
    }
    if ($numbers.Count -eq 0) { return 0 }
    $sorted = @($numbers | Sort-Object)
    $middle = [int][math]::Floor($sorted.Count / 2)
    if (($sorted.Count % 2) -eq 1) { return [double]$sorted[$middle] }
    return ([double]$sorted[$middle - 1] + [double]$sorted[$middle]) / 2.0
}

function Format-OrchDispatchCompareSummary {
    param($Summary)
    if ($null -eq $Summary) { return @('dispatch compare: no summary') }
    $tasks = [int](Get-OrchDispatchCompareValue $Summary 'tasks')
    $agreement = Format-OrchDispatchCompareNumber (Get-OrchDispatchCompareValue $Summary 'agreementPercent')
    $ranker = Get-OrchDispatchCompareValue $Summary 'ranker'
    $qwen = Get-OrchDispatchCompareValue $ranker 'qwen'
    $flash = Get-OrchDispatchCompareValue $ranker 'flash'
    if ($null -eq $qwen) { $qwen = Get-OrchDispatchCompareValue $Summary 'qwen' }
    if ($null -eq $flash) { $flash = Get-OrchDispatchCompareValue $Summary 'flash' }
    $lines = @()
    $lines += "dispatch compare: tasks=$tasks"
    $lines += "agreement=$agreement%"
    $lines += ('hit qwen=' + (Format-OrchDispatchCompareNumber (Get-OrchDispatchCompareValue $qwen 'hitRate')) + '%' +
        ' flash=' + (Format-OrchDispatchCompareNumber (Get-OrchDispatchCompareValue $flash 'hitRate')) + '%')
    $lines += ('checks qwen=' + [string](Get-OrchDispatchCompareValue $qwen 'checksPassed') + '/' + [string]$tasks +
        ' flash=' + [string](Get-OrchDispatchCompareValue $flash 'checksPassed') + '/' + [string]$tasks)
    $lines += ('median qwen=' + (Format-OrchDispatchCompareNumber (Get-OrchDispatchCompareValue $qwen 'medianTimeMs')) + 'ms' +
        ' flash=' + (Format-OrchDispatchCompareNumber (Get-OrchDispatchCompareValue $flash 'medianTimeMs')) + 'ms')
    $lines += ('tokens qwen=' + [string](Get-OrchDispatchCompareValue $qwen 'totalTokens') +
        ' flash=' + [string](Get-OrchDispatchCompareValue $flash 'totalTokens'))
    $lines += ('errors qwen=' + [string](Get-OrchDispatchCompareValue $qwen 'errorCount') +
        ' flash=' + [string](Get-OrchDispatchCompareValue $flash 'errorCount'))
    $lines += ('recommended=' + [string](Get-OrchDispatchCompareValue $Summary 'recommended'))
    $summaryPath = [string](Get-OrchDispatchCompareValue $Summary 'summaryPath')
    if (-not [string]::IsNullOrWhiteSpace($summaryPath)) { $lines += "summary=$summaryPath" }
    $handoffRoot = [string](Get-OrchDispatchCompareValue $Summary 'handoffRoot')
    if (-not [string]::IsNullOrWhiteSpace($handoffRoot)) { $lines += "handoff: $handoffRoot" }
    return @($lines)
}

function Invoke-OrchDispatchCompare {
    param($Parsed, [string] $Root)
    $rebuild = Get-OrchDispatchCompareOption $Parsed 'rebuild'
    if (-not [string]::IsNullOrWhiteSpace($rebuild) -and $rebuild -ine 'false' -and $rebuild -ne '0') {
        return (Invoke-OrchDispatchCompareRebuild -Parsed $Parsed -Root $Root)
    }
    $tasksPath = Get-OrchDispatchCompareOption $Parsed 'tasks'
    if ([string]::IsNullOrWhiteSpace($tasksPath)) {
        $positionals = @(Get-OrchDispatchCompareValue $Parsed 'Positionals')
        if ($positionals.Count -gt 0) { $tasksPath = [string]$positionals[0] }
    }
    if ([string]::IsNullOrWhiteSpace($tasksPath)) {
        Stop-OrchDispatchCompareUsage 'usage: dispatch compare needs -Tasks <file>'
    }
    $max = 20
    $maxText = Get-OrchDispatchCompareOption $Parsed 'max'
    if (-not [string]::IsNullOrWhiteSpace($maxText)) {
        $parsedMax = 0
        if (-not [int]::TryParse($maxText, [ref]$parsedMax) -or $parsedMax -lt 1 -or $parsedMax -gt 20) {
            Stop-OrchDispatchCompareUsage 'usage: -Max must be an integer from 1 to 20'
        }
        $max = $parsedMax
    }
    $tasks = @(ConvertFrom-OrchDispatchTaskFile -Path $tasksPath -Max $max)

    $handoffRoot = Get-OrchDispatchCompareOption $Parsed 'handoffroot'
    if ([string]::IsNullOrWhiteSpace($handoffRoot)) {
        $handoffRoot = [string](Invoke-OrchDispatchCompareSeam -Command 'Get-OrchDispatchHandoffRoot' -Values @{ Root = $Root })
    }
    $profiles = @(Invoke-OrchDispatchCompareSeam -Command 'Get-OrchDispatchProfiles' -Values @{ Root = $Root; HandoffRoot = $handoffRoot })
    $config = Invoke-OrchDispatchCompareSeam -Command 'Get-OrchDispatchConfig' -Values @{ Root = $Root }
    if ($null -eq $config) { $config = [pscustomobject]@{ ranker = 'qwen'; rankerTimeoutSec = 30; maxProfiles = 5 } }

    $profileByName = @{}
    foreach ($profile in $profiles) {
        $name = [string](Get-OrchDispatchCompareValue $profile 'name')
        if (-not [string]::IsNullOrWhiteSpace($name)) { $profileByName[$name.ToLowerInvariant()] = $profile }
    }

    $outDir = Get-OrchDispatchCompareOption $Parsed 'outdir'
    $compareRoot = Get-OrchDispatchCompareOutputRoot -Root $Root -OutDir $outDir
    $perTaskDir = Join-Path $compareRoot 'per-task'
    $null = [IO.Directory]::CreateDirectory($perTaskDir)

    $stats = @{
        qwen = @{ hits = 0; checks = 0; errors = 0; tokens = [long]0; times = @(); errorTasks = @() }
        flash = @{ hits = 0; checks = 0; errors = 0; tokens = [long]0; times = @(); errorTasks = @() }
    }
    $records = @()
    $agreed = 0
    $compared = 0

    for ($index = 0; $index -lt $tasks.Count; $index++) {
        $taskItem = $tasks[$index]
        $task = [string](Get-OrchDispatchCompareValue $taskItem 'task')
        $expected = [string](Get-OrchDispatchCompareValue $taskItem 'expected')
        $files = @(Get-OrchDispatchCompareValue $taskItem 'files')

        $topCandidates = @()
        $topProfiles = @()
        $matchError = ''
        try {
            $matchCall = @{ Task = $task; Root = $Root; HandoffRoot = $handoffRoot; Config = $config; Profiles = $profiles; NoRanker = $true }
            if ($files.Count -gt 0) { $matchCall['Files'] = $files }
            $match = Invoke-OrchDispatchCompareSeam -Command 'Find-OrchDispatchTarget' -Values $matchCall
            $rawCandidates = @(Get-OrchDispatchCompareValue $match 'codeTop5')
            if ($rawCandidates.Count -eq 0) { $rawCandidates = @(Get-OrchDispatchCompareValue $match 'candidates') }
            foreach ($candidate in $rawCandidates) {
                if ($candidate -is [string]) {
                    $candidateName = ([string]$candidate).Trim()
                    $candidateScore = [double]0
                    $candidateReason = ''
                } else {
                    $candidateName = [string](Get-OrchDispatchCompareValue $candidate 'name')
                    $candidateScore = [double](Get-OrchDispatchCompareValue $candidate 'score')
                    $candidateReason = [string](Get-OrchDispatchCompareValue $candidate 'reason')
                }
                if ([string]::IsNullOrWhiteSpace($candidateName)) { continue }
                $topCandidates += [ordered]@{ name = $candidateName; score = $candidateScore; reason = $candidateReason }
                $key = $candidateName.ToLowerInvariant()
                if ($profileByName.ContainsKey($key)) { $topProfiles += $profileByName[$key] }
            }
        } catch {
            $matchError = $_.Exception.Message
        }

        $rankerRecords = @{}
        foreach ($rankerName in @('qwen', 'flash')) {
            $watch = [Diagnostics.Stopwatch]::StartNew()
            $result = $null
            $callError = ''
            try {
                $result = Invoke-OrchDispatchCompareSeam -Command 'Invoke-OrchDispatchRanker' -Values @{
                    Name = $rankerName; Task = $task; Profiles = @($topProfiles); Config = $config; Root = $Root
                }
            } catch {
                $callError = $_.Exception.Message
            }
            $watch.Stop()

            $pick = ''
            $reason = ''
            $timeMs = $watch.Elapsed.TotalMilliseconds
            $tokens = [long]0
            $ok = $false
            if ($null -ne $result) {
                $pick = ([string](Get-OrchDispatchCompareValue $result 'pick')).Trim()
                $reason = ([string](Get-OrchDispatchCompareValue $result 'reason')).Trim()
                $okRaw = Get-OrchDispatchCompareValue $result 'ok'
                if ($null -ne $okRaw) { $ok = [bool]$okRaw } else { $ok = ($pick -ne '' -and $callError -eq '') }
                $timeRaw = Get-OrchDispatchCompareValue $result 'timeMs'
                if ($null -ne $timeRaw) { $timeMs = [double]$timeRaw }
                $tokens = Get-OrchDispatchCompareTokens -Name $rankerName -Result $result
                $resultError = [string](Get-OrchDispatchCompareValue $result 'error')
                if (-not [string]::IsNullOrWhiteSpace($resultError)) { $callError = $resultError }
            }
            if ([string]::IsNullOrWhiteSpace($pick) -and [string]::IsNullOrWhiteSpace($callError)) { $callError = 'no pick' }
            if (-not $ok -and [string]::IsNullOrWhiteSpace($callError)) { $callError = 'ranker failed' }
            if (-not [string]::IsNullOrWhiteSpace($matchError)) {
                if ([string]::IsNullOrWhiteSpace($callError)) { $callError = 'match: ' + $matchError }
                else { $callError = 'match: ' + $matchError + '; ' + $callError }
            }
            if ($timeMs -lt 0) { $timeMs = 0 }

            $pickProfile = $null
            $candidateScore = $null
            if (-not [string]::IsNullOrWhiteSpace($pick)) {
                $pickKey = $pick.ToLowerInvariant()
                if ($profileByName.ContainsKey($pickKey)) { $pickProfile = $profileByName[$pickKey] }
                foreach ($candidate in $topCandidates) {
                    if (([string]$candidate['name']).ToLowerInvariant() -eq $pickKey) {
                        $candidateScore = [double]$candidate['score']
                        break
                    }
                }
            }

            $codeScore = $null
            $facts = $null
            if ($null -ne $pickProfile) {
                try {
                    $codeCall = @{ Task = $task; Profile = $pickProfile }
                    if ($files.Count -gt 0) { $codeCall['Files'] = $files }
                    $code = Invoke-OrchDispatchCompareSeam -Command 'Get-OrchDispatchCodeScore' -Values $codeCall
                    $scoreRaw = Get-OrchDispatchCompareValue $code 'score'
                    if ($null -ne $scoreRaw) { $codeScore = [double]$scoreRaw }
                    $facts = Get-OrchDispatchCompareValue $code 'facts'
                } catch { $codeScore = $null }
            }
            if ($null -eq $codeScore -and $null -ne $candidateScore) { $codeScore = $candidateScore }
            $overlap = ($pick -ne '' -and $null -ne $codeScore -and [double]$codeScore -gt 0)

            $grounded = $false
            if ($pick -ne '' -and $null -ne $pickProfile -and $reason -ne '') {
                try {
                    $groundCall = @{ Reason = $reason; Profile = $pickProfile; Task = $task }
                    if ($null -ne $facts) { $groundCall['Facts'] = $facts }
                    $ground = Invoke-OrchDispatchCompareSeam -Command 'Test-OrchDispatchReasonGrounded' -Values $groundCall
                    $groundOk = Get-OrchDispatchCompareValue $ground 'ok'
                    if ($null -ne $groundOk) { $grounded = [bool]$groundOk } else { $grounded = [bool]$ground }
                } catch { $grounded = $false }
            }
            $checksPassed = ($pick -ne '' -and $overlap -and $grounded)
            $hit = ($expected -ne '' -and $pick -ne '' -and
                [string]::Equals($pick, $expected, [StringComparison]::OrdinalIgnoreCase))

            $record = [ordered]@{
                ranker = $rankerName; ok = [bool]$ok; pick = $pick; reason = $reason
                timeMs = [math]::Round([double]$timeMs, 1); tokens = [long]$tokens; error = [string]$callError
                overlap = [bool]$overlap; grounded = [bool]$grounded
                checksPassed = [bool]$checksPassed; hit = [bool]$hit
            }
            $rankerRecords[$rankerName] = $record
            $rankerStats = $stats[$rankerName]
            $rankerStats.tokens = [long]$rankerStats.tokens + [long]$tokens
            $rankerStats.times = @($rankerStats.times) + @([double]$timeMs)
            if ($checksPassed) { $rankerStats.checks = [int]$rankerStats.checks + 1 }
            if ($hit) { $rankerStats.hits = [int]$rankerStats.hits + 1 }
            if (-not $ok -or -not [string]::IsNullOrWhiteSpace($callError)) {
                $rankerStats.errors = [int]$rankerStats.errors + 1
                $rankerStats.errorTasks = @($rankerStats.errorTasks) + @($index + 1)
            }
        }

        $qwenRecord = $rankerRecords['qwen']
        $flashRecord = $rankerRecords['flash']
        $bothProduced = ($qwenRecord['pick'] -ne '' -and $flashRecord['pick'] -ne '')
        $agree = ($bothProduced -and [string]::Equals([string]$qwenRecord['pick'], [string]$flashRecord['pick'], [StringComparison]::OrdinalIgnoreCase))
        $disagree = ($bothProduced -and -not $agree)
        if ($bothProduced) { $compared++ }
        if ($agree) { $agreed++ }

        $slug = Get-OrchDispatchCompareSlug $task
        $fileName = ('{0:D2}-{1}.json' -f ($index + 1), $slug)
        $record = [ordered]@{
            index = $index + 1; task = $task; expected = $expected; files = @($files)
            slug = $slug; file = $fileName
            codeTop5 = @($topCandidates)
            qwen = $qwenRecord; flash = $flashRecord
            compared = [bool]$bothProduced; agree = [bool]$agree; disagree = [bool]$disagree
            matchError = [string]$matchError
        }
        $records += $record
        Write-OrchDispatchCompareTextFile (Join-Path $perTaskDir $fileName) ((ConvertTo-Json -InputObject $record -Depth 12) + "`n")
    }

    $taskCount = $tasks.Count
    $qwenStats = $stats['qwen']
    $flashStats = $stats['flash']
    $qwenMedian = Get-OrchDispatchMedian -Values @($qwenStats.times)
    $flashMedian = Get-OrchDispatchMedian -Values @($flashStats.times)
    $qwenHitRate = 0.0
    $flashHitRate = 0.0
    if ($taskCount -gt 0) {
        $qwenHitRate = [math]::Round(([double]$qwenStats.hits * 100.0) / $taskCount, 1)
        $flashHitRate = [math]::Round(([double]$flashStats.hits * 100.0) / $taskCount, 1)
    }
    $agreementPercent = 0.0
    if ($compared -gt 0) { $agreementPercent = [math]::Round(([double]$agreed * 100.0) / $compared, 1) }
    $qwenPicks = @($records | Where-Object { [string]$_['qwen']['pick'] -ne '' }).Count
    $flashPicks = @($records | Where-Object { [string]$_['flash']['pick'] -ne '' }).Count

    $recommended = 'qwen'
    if ([int]$flashStats.hits -gt [int]$qwenStats.hits) { $recommended = 'flash' }
    elseif ([int]$flashStats.hits -eq [int]$qwenStats.hits) {
        if ([int]$flashStats.checks -gt [int]$qwenStats.checks) { $recommended = 'flash' }
        elseif ([int]$flashStats.checks -eq [int]$qwenStats.checks -and $flashMedian -lt $qwenMedian) { $recommended = 'flash' }
    }

    $perTaskRows = @()
    foreach ($record in $records) {
        $perTaskRows += [ordered]@{
            index = $record['index']; task = $record['task']; expected = $record['expected']; file = $record['file']
            agree = $record['agree']; qwenPick = $record['qwen']['pick']; flashPick = $record['flash']['pick']
            qwenHit = $record['qwen']['hit']; flashHit = $record['flash']['hit']
        }
    }
    $qwenSummary = [ordered]@{
        pickCount = $qwenPicks; hitCount = [int]$qwenStats.hits; hitRate = $qwenHitRate
        checksPassed = [int]$qwenStats.checks; checksTotal = $taskCount
        medianTimeMs = [math]::Round([double]$qwenMedian, 1); totalTokens = [long]$qwenStats.tokens
        errorCount = [int]$qwenStats.errors; errors = @($qwenStats.errorTasks)
    }
    $flashSummary = [ordered]@{
        pickCount = $flashPicks; hitCount = [int]$flashStats.hits; hitRate = $flashHitRate
        checksPassed = [int]$flashStats.checks; checksTotal = $taskCount
        medianTimeMs = [math]::Round([double]$flashMedian, 1); totalTokens = [long]$flashStats.tokens
        errorCount = [int]$flashStats.errors; errors = @($flashStats.errorTasks)
    }

    $summaryPath = Join-Path $compareRoot 'summary.txt'
    $summaryJsonPath = Join-Path $compareRoot 'summary.json'
    $summary = [ordered]@{
        generatedUtc = ([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture))
        tasks = $taskCount; tasksFile = $tasksPath; handoffRoot = $handoffRoot; max = $max
        compared = $compared; agreed = $agreed; agreementPercent = $agreementPercent; agreement = $agreementPercent
        recommended = $recommended
        ranker = [ordered]@{ qwen = $qwenSummary; flash = $flashSummary }
        qwen = $qwenSummary; flash = $flashSummary
        hit = [ordered]@{ qwen = $qwenHitRate; flash = $flashHitRate }
        hitCount = [ordered]@{ qwen = [int]$qwenStats.hits; flash = [int]$flashStats.hits }
        checks = [ordered]@{ qwen = [int]$qwenStats.checks; flash = [int]$flashStats.checks }
        medianTimeMs = [ordered]@{ qwen = [math]::Round([double]$qwenMedian, 1); flash = [math]::Round([double]$flashMedian, 1) }
        tokens = [ordered]@{ qwen = [long]$qwenStats.tokens; flash = [long]$flashStats.tokens }
        errors = [ordered]@{ qwen = [int]$qwenStats.errors; flash = [int]$flashStats.errors }
        perTask = @($perTaskRows)
        perTaskDir = $perTaskDir
        summaryPath = $summaryPath
        summaryJsonPath = $summaryJsonPath
    }
    $lines = @(Format-OrchDispatchCompareSummary -Summary $summary)
    Write-OrchDispatchCompareTextFile $summaryJsonPath ((ConvertTo-Json -InputObject $summary -Depth 12) + "`n")
    Write-OrchDispatchCompareTextFile $summaryPath (($lines -join "`n") + "`n")
    return (New-OrchDispatchCompareOutput -Text $lines -Data $summary)
}
