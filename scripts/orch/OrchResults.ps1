# OrchResults.ps1 - T2 results ledger and the read-only `orch results` commands.
# The ledger is append-only and separate from events.jsonl: writing it never enables enforcement.

function Get-OrchResultsPath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'results') 'results.jsonl')
}

# A reader never rewrites the ledger. Any line that is not a JSON record is skipped and
# counted, so a power-cut tail cannot hide the records that were already durable.
function Read-OrchResults {
    param([string] $Root)
    $path = Get-OrchResultsPath $Root
    $result = [pscustomobject]@{ Records = @(); BadLines = 0; Path = $path }
    if (-not [IO.File]::Exists($path)) { return $result }
    $bytes = [IO.File]::ReadAllBytes($path)
    $lines = @(Get-OrchStoreLines $bytes)
    $strict = New-Object System.Text.UTF8Encoding($false, $true)
    $records = @()
    $bad = 0
    foreach ($line in $lines) {
        $text = ''
        try { $text = $strict.GetString($bytes, $line.Start, $line.Length) } catch { $bad++; continue }
        if ([string]::IsNullOrWhiteSpace($text)) { $bad++; continue }
        $rec = $null
        try { $rec = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $bad++; continue }
        if ($null -eq $rec -or -not (Test-OrchProp $rec 'seq')) { $bad++; continue }
        $seq = 0
        if (-not [int]::TryParse([string]$rec.seq, [ref]$seq)) { $bad++; continue }
        $rec | Add-Member -NotePropertyName seq -NotePropertyValue $seq -Force
        $records += $rec
    }
    $result.Records = @($records)
    $result.BadLines = $bad
    return $result
}

# Same durable append as the event store: newline first when the tail is unterminated,
# Flush(true) before close. The writer takes the orch lock so seq has one owner.
function Add-OrchResultRecord {
    param([string] $Root, $Record)
    $path = Get-OrchResultsPath $Root
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $lock = Enter-OrchLock $Root
    try {
        $read = Read-OrchResults $Root
        $maxSeq = 0
        foreach ($rec in @($read.Records)) {
            if ([int]$rec.seq -gt $maxSeq) { $maxSeq = [int]$rec.seq }
        }
        $obj = [ordered]@{ seq = $maxSeq + 1 }
        foreach ($key in $Record.Keys) { if ([string]$key -ne 'seq') { $obj[$key] = $Record[$key] } }
        $json = ConvertTo-Json -InputObject $obj -Compress -Depth 8
        $enc = New-Object System.Text.UTF8Encoding($false)
        $bytes = $enc.GetBytes($json + "`n")
        $needNewline = $false
        if ([IO.File]::Exists($path) -and ([IO.FileInfo]$path).Length -gt 0) {
            $fsr = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            try { $null = $fsr.Seek(-1, [IO.SeekOrigin]::End); if ($fsr.ReadByte() -ne 10) { $needNewline = $true } }
            finally { $fsr.Dispose() }
        }
        $fs = New-Object IO.FileStream($path, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        try {
            if ($needNewline) { $nl = $enc.GetBytes("`n"); $fs.Write($nl, 0, $nl.Length) }
            $fs.Write($bytes, 0, $bytes.Length)
            $fs.Flush($true)
        }
        finally { $fs.Dispose() }
    }
    finally { Exit-OrchLock $lock }
}

function Get-OrchResultsCount {
    param($Parsed, [int] $Default)
    $raw = Get-OrchOpt $Parsed 'count'
    if ([string]::IsNullOrWhiteSpace($raw)) { return $Default }
    $value = 0
    if (-not [int]::TryParse($raw, [ref]$value) -or $value -lt 1) { Throw-Orch 3 'usage: -Count must be a positive integer' }
    return $value
}

function Format-OrchResultsNumber {
    param($Value)
    if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { return '-' }
    return [string]$Value
}

function Format-OrchResultsRecord {
    param($Rec)
    $parts = @(
        "seq=$($Rec.seq)", "run=$($Rec.runId)", "req=$($Rec.requirement)", "status=$($Rec.status)"
        "exit=$($Rec.exitCode)", "passed=$(Format-OrchResultsNumber $Rec.passed)",
        "failed=$(Format-OrchResultsNumber $Rec.failed)", "skipped=$(Format-OrchResultsNumber $Rec.skipped)",
        "durationMs=$($Rec.durationMs)", "slot=$($Rec.slot)", "agent=$($Rec.agent)",
        "proven=$($Rec.proven)", "log=$($Rec.logPath)"
    )
    return ($parts -join ' ')
}

function Select-OrchResultsNewest {
    param([object[]] $Records, [int] $Count)
    $sorted = @($Records | Sort-Object @{ Expression = { [int]$_.seq } } -Descending)
    if ($sorted.Count -gt $Count) { $sorted = @($sorted[0..($Count - 1)]) }
    return @($sorted)
}

function Invoke-OrchResultsLast {
    param($Parsed, [string] $Root)
    $count = Get-OrchResultsCount $Parsed 10
    $requirement = Get-OrchOpt $Parsed 'requirement'
    $read = Read-OrchResults $Root
    $records = @($read.Records)
    if (-not [string]::IsNullOrWhiteSpace($requirement)) {
        $records = @($records | Where-Object { [string]$_.requirement -ceq $requirement })
    }
    $shown = @(Select-OrchResultsNewest $records $count)
    $lines = @("badLines=$($read.BadLines)")
    foreach ($rec in $shown) { $lines += (Format-OrchResultsRecord $rec) }
    return (New-OrchOutput $lines ([ordered]@{ badLines = $read.BadLines; records = $shown }))
}

# Ledger records written before T2b have no errors property; a reader must treat that
# as "no classified error", never as an error or an empty object.
function Get-OrchResultsFirstError {
    param($Rec)
    if ($null -eq $Rec) { return $null }
    $prop = $Rec.PSObject.Properties['errors']
    if ($null -eq $prop -or $null -eq $prop.Value) { return $null }
    $list = @($prop.Value)
    if ($list.Count -eq 0) { return $null }
    return $list[0]
}

function Invoke-OrchResultsFailures {
    param($Parsed, [string] $Root)
    $count = Get-OrchResultsCount $Parsed 10
    $read = Read-OrchResults $Root
    $records = @($read.Records | Where-Object { [string]$_.status -in @('fail', 'refused') })
    $shown = @(Select-OrchResultsNewest $records $count)
    $lines = @("badLines=$($read.BadLines)")
    foreach ($rec in $shown) {
        $line = Format-OrchResultsRecord $rec
        $first = Get-OrchResultsFirstError $rec
        if ($null -ne $first) { $line += ' error=' + (Format-OrchClassifyError $first) }
        $lines += $line
    }
    return (New-OrchOutput $lines ([ordered]@{ badLines = $read.BadLines; records = $shown }))
}

function Get-OrchResultsRunMap {
    param([object[]] $Records, [string] $RunId)
    $map = [ordered]@{}
    foreach ($rec in @($Records)) {
        if ([string]$rec.runId -ceq $RunId) { $map[[string]$rec.requirement] = $rec }
    }
    return $map
}

function Get-OrchResultsFirst {
    param([object[]] $Records)
    if (@($Records).Count -eq 0) { return $null }
    return @($Records)[0]
}

function Get-OrchResultsTotal {
    param($Rec)
    if ($null -eq $Rec) { return 0 }
    $sum = 0
    foreach ($name in @('passed', 'failed', 'skipped')) {
        if ($null -ne $Rec.$name -and -not [string]::IsNullOrWhiteSpace([string]$Rec.$name)) { $sum += [int]$Rec.$name }
    }
    return $sum
}

function Get-OrchResultsInt {
    param($Rec, [string] $Name)
    if ($null -eq $Rec) { return 0 }
    if ($null -eq $Rec.$Name -or [string]::IsNullOrWhiteSpace([string]$Rec.$Name)) { return 0 }
    return [int]$Rec.$Name
}

# Test-only switch, honoured only for a test-state root: compare ignores counts so the
# suite can prove its count-drop detection really is doing the detecting.
function Test-OrchResultsIgnoreCounts {
    param([string] $Root)
    if ($env:ORCH_TEST_RESULTS_IGNORE_COUNTS -ne '1') { return $false }
    $testLab = [IO.Path]::GetFullPath('A:\ZomberaTemp\orch-lab\test-state').TrimEnd('\') + '\'
    return $Root.StartsWith($testLab, [StringComparison]::OrdinalIgnoreCase)
}

function Format-OrchResultsMetric {
    param([double] $Value)
    return $Value.ToString('0.#####', [Globalization.CultureInfo]::InvariantCulture)
}

function Invoke-OrchResultsCompare {
    param($Parsed, [string] $Root)
    $runA = Get-OrchPositional $Parsed 0 '<runIdA>'
    $runB = Get-OrchPositional $Parsed 1 '<runIdB>'
    $read = Read-OrchResults $Root
    $mapA = Get-OrchResultsRunMap $read.Records $runA
    $mapB = Get-OrchResultsRunMap $read.Records $runB
    if ($mapA.Count -eq 0) { Throw-Orch 3 "usage: unknown run '$runA'" }
    if ($mapB.Count -eq 0) { Throw-Orch 3 "usage: unknown run '$runB'" }
    $firstA = $null; $firstB = $null
    foreach ($rec in @($read.Records)) {
        if ($null -eq $firstA -and [string]$rec.runId -ceq $runA) { $firstA = $rec }
        if ($null -eq $firstB -and [string]$rec.runId -ceq $runB) { $firstB = $rec }
    }
    $ignoreCounts = Test-OrchResultsIgnoreCounts $Root
    $lines = @(
        "badLines=$($read.BadLines)",
        "runA=$runA head=$($firstA.head) pathsHash=$($firstA.pathsHash)",
        "runB=$runB head=$($firstB.head) pathsHash=$($firstB.pathsHash)"
    )
    $results = @()
    $regressions = 0
    foreach ($name in @($mapA.Keys)) {
        if (-not $mapB.Contains($name)) { continue }
        $a = $mapA[$name]; $b = $mapB[$name]
        # Settle time is not a test count; when it moved the two runs are not comparable.
        $settleA = $null; $settleB = $null
        if ($null -ne $a.metrics -and $null -ne $b.metrics) {
            if (Test-OrchProp $a.metrics 'settleSeconds') { $settleA = $a.metrics.settleSeconds }
            if (Test-OrchProp $b.metrics 'settleSeconds') { $settleB = $b.metrics.settleSeconds }
        }
        if ($null -ne $settleA -and $null -ne $settleB) {
            $da = 0.0; $db = 0.0
            $okA = [double]::TryParse([string]$settleA, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$da)
            $okB = [double]::TryParse([string]$settleB, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$db)
            if ($okA -and $okB -and $da -ne $db) {
                $lines += "metrics not comparable: settleSeconds $(Format-OrchResultsMetric $da) vs $(Format-OrchResultsMetric $db)"
            }
        }
        $verdict = 'SAME'
        $at = Get-OrchResultsTotal $a; $bt = Get-OrchResultsTotal $b
        if ([string]$a.status -eq 'pass' -and [string]$b.status -ne 'pass') { $verdict = 'REGRESSION' }
        elseif ([string]$b.status -eq 'pass' -and [string]$a.status -ne 'pass') { $verdict = 'IMPROVED' }
        if (-not $ignoreCounts) {
            $af = Get-OrchResultsInt $a 'failed'; $bf = Get-OrchResultsInt $b 'failed'
            if ($bf -gt $af -or $bt -lt $at) { $verdict = 'REGRESSION' }
            elseif ($verdict -eq 'SAME' -and ($bf -lt $af -or $bt -gt $at)) { $verdict = 'IMPROVED' }
        }
        if ($verdict -eq 'REGRESSION') { $regressions++ }
        $lines += "$verdict $name status=$($a.status)->$($b.status) passed=$(Get-OrchResultsInt $a 'passed')->$(Get-OrchResultsInt $b 'passed') failed=$(Get-OrchResultsInt $a 'failed')->$(Get-OrchResultsInt $b 'failed') total=$at->$bt"
        $results += [pscustomobject]@{
            requirement = $name; verdict = $verdict; a = $a; b = $b
        }
    }
    $script:OrchResultExit = 0
    if ($regressions -gt 0) { $script:OrchResultExit = 2 }
    return (New-OrchOutput $lines ([ordered]@{
        badLines = $read.BadLines; runA = $runA; runB = $runB
        headA = $firstA.head; headB = $firstB.head
        pathsHashA = $firstA.pathsHash; pathsHashB = $firstB.pathsHash
        regressions = $regressions; results = @($results)
    }))
}

function Invoke-OrchResultsAgents {
    param([string] $Root)
    $read = Read-OrchResults $Root
    $byAgent = [ordered]@{}
    foreach ($rec in @($read.Records)) {
        $agent = [string]$rec.agent
        if (-not $byAgent.Contains($agent)) { $byAgent[$agent] = @() }
        $byAgent[$agent] += $rec
    }
    $lines = @("badLines=$($read.BadLines)")
    $agents = @()
    foreach ($agent in @($byAgent.Keys | Sort-Object)) {
        $records = @($byAgent[$agent])
        $byRun = [ordered]@{}
        foreach ($rec in $records) {
            $run = [string]$rec.runId
            if (-not $byRun.Contains($run)) { $byRun[$run] = @() }
            $byRun[$run] += $rec
        }
        $runs = $byRun.Count
        $passRuns = 0; $failRuns = 0
        foreach ($run in @($byRun.Keys)) {
            $items = @($byRun[$run])
            $bad = @($items | Where-Object { [string]$_.status -in @('fail', 'refused') })
            $notPass = @($items | Where-Object { [string]$_.status -ne 'pass' })
            if ($bad.Count -gt 0) { $failRuns++ }
            elseif ($notPass.Count -eq 0) { $passRuns++ }
        }
        $rate = 0.0
        if ($runs -gt 0) { $rate = [double]$passRuns / [double]$runs }
        $rateText = $rate.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
        $lines += "agent=$agent runs=$runs firstFailures=$failRuns passRate=$rateText"
        $agents += [pscustomobject]@{ agent = $agent; runs = $runs; firstFailures = $failRuns; passRate = $rate }
    }
    return (New-OrchOutput $lines ([ordered]@{ badLines = $read.BadLines; agents = @($agents) }))
}

function Invoke-ResultsCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'last' { return (Invoke-OrchResultsLast $parsed $Root) }
        'failures' { return (Invoke-OrchResultsFailures $parsed $Root) }
        'compare' { return (Invoke-OrchResultsCompare $parsed $Root) }
        'agents' { return (Invoke-OrchResultsAgents $Root) }
        default { Throw-Orch 3 "usage: unknown results command '$Verb'" }
    }
}
