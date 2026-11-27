# Bounded, pinned reader for the read-only benchmark result snapshot.
function Test-OrchUsageBenchmarkFields {
    param($Object, [string[]] $Required, [string[]] $Optional = @())
    if ($null -eq $Object -or $Object -isnot [pscustomobject]) { return $false }
    $names = @($Object.PSObject.Properties | ForEach-Object { $_.Name })
    $allowed = @($Required) + @($Optional)
    foreach ($name in $Required) { if ($names -cnotcontains $name) { return $false } }
    foreach ($name in $names) { if ($allowed -cnotcontains $name) { return $false } }
    return $true
}

function Test-OrchUsageBenchmarkNumber {
    param($Value, [bool] $Nullable = $false, [bool] $Integer = $false)
    if ($null -eq $Value) { return $Nullable }
    if ($Value.GetType().FullName -notin @('System.Byte','System.SByte','System.Int16','System.UInt16','System.Int32','System.UInt32','System.Int64','System.UInt64','System.Single','System.Double','System.Decimal')) { return $false }
    $number = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { return $false }
    return (-not [double]::IsInfinity($number) -and -not [double]::IsNaN($number) -and $number -ge 0 -and (-not $Integer -or [math]::Truncate($number) -eq $number))
}

function ConvertTo-OrchUsageBenchmarkUtc {
    param($Value)
    $stamp = [DateTimeOffset]::MinValue
    if ($Value -is [DateTime]) {
        if ($Value.Kind -ne [DateTimeKind]::Utc) { return $null }
        $stamp = [DateTimeOffset]$Value
    } elseif ($Value -is [DateTimeOffset]) {
        if ($Value.Offset -ne [TimeSpan]::Zero) { return $null }
        $stamp = $Value
    } elseif ($Value -is [string]) {
        if ($Value -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$') { return $null }
        if (-not [DateTimeOffset]::TryParse($Value, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$stamp)) { return $null }
    } else { return $null }
    if ($stamp -gt [DateTimeOffset]::UtcNow) { return $null }
    return $stamp.ToUniversalTime()
}

function Get-OrchUsageBenchmarkTextSha256 {
    param([string] $Text)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $encoding = New-Object System.Text.UTF8Encoding($false)
        return [BitConverter]::ToString($sha.ComputeHash($encoding.GetBytes($Text))).Replace('-', '').ToLowerInvariant()
    } finally { $sha.Dispose() }
}

function Read-OrchUsageBenchmarkJsonBounded {
    param([string] $Path, [int] $MaximumBytes = 1048576)
    $stream = New-Object IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    $memory = New-Object IO.MemoryStream
    try {
        $buffer = New-Object byte[] 8192
        while ($true) {
            $remaining = $MaximumBytes + 1 - [int]$memory.Length
            $toRead = [Math]::Min($buffer.Length, $remaining)
            $read = $stream.Read($buffer, 0, $toRead)
            if ($read -eq 0) { break }
            if ($memory.Length + $read -gt $MaximumBytes) { throw 'oversized JSON' }
            $memory.Write($buffer, 0, $read)
        }
        $encoding = New-Object System.Text.UTF8Encoding($false, $true)
        return $encoding.GetString($memory.ToArray())
    } finally { $memory.Dispose(); $stream.Dispose() }
}

function Get-OrchUsageBenchmarkPinnedFileSha256 {
    param([string] $Root, [string] $RelativePath)
    $path = [IO.Path]::GetFullPath((Join-Path $Root $RelativePath))
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $path)) { throw 'unsafe pinned file' }
    $file = Get-Item -LiteralPath $path -ErrorAction Stop
    if ($file.Length -le 0 -or $file.Length -gt 2097152) { throw 'invalid pinned file size' }
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant()
}

function Test-OrchUsageBenchmarkManualCriteria {
    param($Criteria, [string[]] $Expected, [string] $Verdict)
    if ($Criteria -isnot [System.Collections.IList] -or $Criteria.Count -ne $Expected.Count) { return $false }
    $allPassed = $true; $anyFailed = $false
    for ($i = 0; $i -lt $Criteria.Count; $i++) {
        $item = $Criteria[$i]
        if (-not (Test-OrchUsageBenchmarkFields $item @('criterion','passed','evidence')) -or $item.criterion -isnot [string] -or $item.passed -isnot [bool] -or $item.evidence -isnot [string] -or -not [string]::Equals($item.criterion, $Expected[$i], [StringComparison]::Ordinal)) { return $false }
        if (-not $item.passed) { $allPassed = $false; $anyFailed = $true }
    }
    return (($Verdict -ceq 'pass' -and $allPassed) -or ($Verdict -ceq 'fail' -and $anyFailed))
}

function Test-OrchUsageBenchmarkManualReview {
    param($Review, $Task, [string] $ResponseSha256)
    if (-not (Test-OrchUsageBenchmarkFields $Review @('status','reviewer','reviewedUtc','responseSha256','criteria'))) { return $false }
    if ($Review.status -isnot [string] -or $Review.status -cnotin @('pass','fail') -or $Review.reviewer -isnot [string] -or [string]::IsNullOrWhiteSpace($Review.reviewer) -or $Review.responseSha256 -cne $ResponseSha256) { return $false }
    if ($null -eq (ConvertTo-OrchUsageBenchmarkUtc $Review.reviewedUtc)) { return $false }
    return Test-OrchUsageBenchmarkManualCriteria $Review.criteria @($Task.passCriteria) $Review.status
}
function Test-OrchUsageBenchmarkGrade {
    param($Grade, $Result, $Task)
    if (-not (Test-OrchUsageBenchmarkFields $Grade @('status','passed','taskId','sampleId','scoring','errors'))) { return $false }
    if ($Grade.status -isnot [string] -or $Grade.taskId -isnot [string] -or $Grade.sampleId -isnot [string] -or $Grade.scoring -isnot [string] -or $Grade.taskId -cne $Result.taskId -or $Grade.sampleId -cne $Result.sampleId -or $Grade.scoring -cne $Task.scoring -or $Grade.errors -isnot [System.Collections.IList]) { return $false }
    foreach ($errorText in @($Grade.errors)) { if ($errorText -isnot [string]) { return $false } }
    if ($Task.scoring -ceq 'manual-rubric' -and $Result.status -cin @('pass','fail')) { return $false }
    switch ([string]$Result.status) {
        'pass' { return ($Grade.status -ceq 'pass' -and $Grade.passed -is [bool] -and $Grade.passed -and @($Grade.errors).Count -eq 0) }
        'fail' { return ($Grade.status -ceq 'fail' -and $Grade.passed -is [bool] -and -not $Grade.passed -and @($Grade.errors).Count -gt 0) }
        'manual-review-required' { return ($Grade.status -ceq 'manual-review-required' -and $null -eq $Grade.passed -and $Task.scoring -ceq 'manual-rubric') }
        'unavailable' { return ($Grade.status -ceq 'unavailable' -and $null -eq $Grade.passed) }
        'execution-failed' { return ($Grade.status -ceq 'execution-failed' -and $null -eq $Grade.passed) }
        default { return $false }
    }
}

function Get-OrchUsageBenchmarkResultLabel {
    param([string] $Status)
    switch ($Status) {
        'passed' { 'Passed' } 'failed' { 'Failed' }
        'manual-passed' { 'Manual pass' } 'manual-failed' { 'Manual fail' }
        'needs-review' { 'Needs review' } 'unavailable' { 'Unavailable' }
        'execution-failed' { 'Execution failed' } default { 'Not run' }
    }
}

function Assert-OrchUsageBenchmarkModelMetadata {
    param($Model)
    if (-not (Test-OrchUsageBenchmarkFields $Model @('name','provider','parameters','permissionMode','profile'))) { throw 'invalid model metadata' }
    foreach ($name in @('name','provider')) { if ($Model.$name -isnot [string] -or $Model.$name -notmatch '^[A-Za-z0-9][A-Za-z0-9._ -]{0,79}$') { throw 'invalid model label' } }
    if ($Model.permissionMode -isnot [string] -or $Model.profile -isnot [string] -or $Model.parameters -isnot [string] -or $Model.parameters.Length -gt 4096) { throw 'invalid model metadata' }
}

function Assert-OrchUsageBenchmarkEnvelope {
    param($Data)
    $fields = @('version','generatedUtc','sourceBaseline','catalogSourceBaseline','catalogSha256','samplesSha256','expectedSha256','graderSha256','bridgeSha256','model','consentSeq','runsPerSample','results','completed')
    if (-not (Test-OrchUsageBenchmarkFields $Data $fields)) { throw 'invalid envelope' }
    $generated = ConvertTo-OrchUsageBenchmarkUtc $Data.generatedUtc
    if ($Data.version -isnot [string] -or $Data.version -cne 'bench-v1' -or $null -eq $generated -or $Data.completed -isnot [bool] -or -not $Data.completed) { throw 'invalid envelope values' }
    if ($Data.sourceBaseline -isnot [string] -or $Data.sourceBaseline -notmatch '^[a-fA-F0-9]{40}$' -or $Data.catalogSourceBaseline -isnot [string] -or $Data.catalogSourceBaseline -notmatch '^[a-fA-F0-9]{40}$') { throw 'invalid source identity' }
    foreach ($field in @('catalogSha256','samplesSha256','expectedSha256','graderSha256','bridgeSha256')) { if ($Data.$field -isnot [string] -or $Data.$field -notmatch '^[a-fA-F0-9]{64}$') { throw 'invalid hash identity' } }
    if (-not (Test-OrchUsageBenchmarkNumber $Data.consentSeq $false $true) -or -not (Test-OrchUsageBenchmarkNumber $Data.runsPerSample $false $true) -or $Data.runsPerSample -cne 1) { throw 'invalid run metadata' }
    Assert-OrchUsageBenchmarkModelMetadata $Data.model
    if ($Data.results -isnot [System.Collections.IList] -or $Data.results.Count -gt 32) { throw 'invalid results collection' }
    return $generated
}
function Get-OrchUsageBenchmarkCurrentCatalog {
    param([string] $Root, $Data)
    $catalog = Get-OrchUsageBenchmarkCatalog (Join-Path $Root 'scripts\orch\benchmarks\catalog.json')
    if ($null -eq $catalog -or $Data.catalogSourceBaseline -cne [string]$catalog.sourceBaseline) { throw 'catalog identity mismatch' }
    foreach ($pin in @(@{ field='catalogSha256'; path='scripts\orch\benchmarks\catalog.json' },@{ field='samplesSha256'; path='scripts\orch\benchmarks\samples.json' },@{ field='expectedSha256'; path='scripts\orch\benchmarks\expected.json' },@{ field='graderSha256'; path='scripts\orch\OrchBenchmarkGrade.ps1' })) {
        $actual = Get-OrchUsageBenchmarkPinnedFileSha256 $Root $pin.path
        $expectedPin = $Data.PSObject.Properties[[string]$pin.field].Value
        if ($actual -cne [string]$expectedPin) { throw 'source pin mismatch' }
    }
    return $catalog
}

function Get-OrchUsageBenchmarkPinnedContext {
    param([string] $ResultPath)
    $root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
    if (-not (Test-Path function:Test-OrchCliHistorySafePath)) { . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1') }
    if ([string]::IsNullOrWhiteSpace($ResultPath)) { $ResultPath = Join-Path $root 'artifacts\agent-bridge\benchmark-baseline-v1\results.json' }
    $full = [IO.Path]::GetFullPath($ResultPath)
    if (-not (Test-OrchCliHistorySafePath -Root $root -Path $full)) { throw 'unsafe result path' }
    $data = ConvertFrom-Json -InputObject (Read-OrchUsageBenchmarkJsonBounded $full) -ErrorAction Stop
    $generated = Assert-OrchUsageBenchmarkEnvelope $data
    $catalog = Get-OrchUsageBenchmarkCurrentCatalog $root $data
    return [pscustomobject]@{ root=$root; data=$data; catalog=$catalog; generatedUtc=$generated }
}
function Get-OrchUsageBenchmarkTaskMap {
    param($Catalog)
    $tasks = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::Ordinal)
    foreach ($task in @($Catalog.tasks)) {
        if ($task.id -isnot [string] -or $task.id -notmatch '^bench-v1-[a-z0-9-]{1,64}$' -or @($task.sampleIds).Count -ne 1 -or $task.sampleIds[0] -isnot [string] -or $task.scoring -isnot [string]) { throw 'invalid current catalog identity' }
        if ($tasks.ContainsKey($task.id)) { throw 'duplicate current catalog task' }
        $tasks.Add($task.id, $task)
    }
    return ,$tasks
}

function Get-OrchUsageBenchmarkProjectionStatus {
    param($Result, $Task)
    switch ([string]$Result.status) { 'pass' { return 'passed' } 'fail' { return 'failed' } 'unavailable' { return 'unavailable' } 'execution-failed' { return 'execution-failed' } }
    if (Test-OrchUsageBenchmarkManualReview $Result.manualReview $Task ([string]$Result.responseSha256)) { return $(if ($Result.manualReview.status -ceq 'pass') {'manual-passed'} else {'manual-failed'}) }
    return 'needs-review'
}

function ConvertTo-OrchUsageBenchmarkSafeRow {
    param($Result, $Task)
    $required = @('taskId','sampleId','status','bridgeDurationMs','wallDurationMs','usage','costUsd','final','responseSha256','runDir','briefSha256','grade')
    if (-not (Test-OrchUsageBenchmarkFields $Result $required @('manualReview','execution'))) { throw 'invalid result record' }
    if ($Result.taskId -isnot [string] -or $Result.taskId -cne [string]$Task.id -or $Result.sampleId -isnot [string] -or $Result.status -isnot [string] -or @($Task.sampleIds) -cnotcontains $Result.sampleId) { throw 'unknown result identity' }
    if ($Result.status -cnotin @('pass','fail','manual-review-required','unavailable','execution-failed')) { throw 'invalid result status' }
    if (-not (Test-OrchUsageBenchmarkNumber $Result.bridgeDurationMs $true $false) -or -not (Test-OrchUsageBenchmarkNumber $Result.wallDurationMs $true $false)) { throw 'invalid duration' }
    if ($Result.usage -isnot [pscustomobject] -or $null -ne $Result.costUsd -or $Result.final -isnot [string] -or $Result.final.Length -gt 262144 -or $Result.runDir -isnot [string] -or $Result.runDir.Length -gt 1024) { throw 'invalid private record metadata' }
    if ($Result.responseSha256 -isnot [string] -or $Result.responseSha256 -notmatch '^[a-fA-F0-9]{64}$' -or (Get-OrchUsageBenchmarkTextSha256 $Result.final) -cne $Result.responseSha256.ToLowerInvariant() -or $Result.briefSha256 -isnot [string] -or $Result.briefSha256 -notmatch '^[a-fA-F0-9]{64}$') { throw 'response identity mismatch' }
    if (-not (Test-OrchUsageBenchmarkGrade $Result.grade $Result $Task)) { throw 'grade mismatch' }
    $status = Get-OrchUsageBenchmarkProjectionStatus $Result $Task

    return [pscustomobject]@{ taskId=[string]$Task.id; sampleId=[string]$Result.sampleId; status=$status; label=(Get-OrchUsageBenchmarkResultLabel $status); bridgeDurationMs=$(if ($null -eq $Result.bridgeDurationMs) {$null} else {[double]$Result.bridgeDurationMs}); recorded=$true }
}

function Get-OrchUsageBenchmarkSafeRows {
    param($Context)
    $tasks = Get-OrchUsageBenchmarkTaskMap $Context.catalog
    $resultsByTask = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::Ordinal)
    foreach ($result in @($Context.data.results)) {
        if ($result.taskId -isnot [string] -or -not $tasks.ContainsKey([string]$result.taskId) -or $resultsByTask.ContainsKey([string]$result.taskId)) { throw 'duplicate or unknown result identity' }
        $row = ConvertTo-OrchUsageBenchmarkSafeRow $result $tasks[[string]$result.taskId]
        $resultsByTask.Add([string]$result.taskId, $row)
    }
    $rows = @()
    foreach ($task in @($Context.catalog.tasks)) {
        $id = [string]$task.id
        if ($resultsByTask.ContainsKey($id)) { $rows += $resultsByTask[$id] }
        else { $rows += [pscustomobject]@{ taskId=$id; sampleId=''; status='not-run'; label='Not run'; bridgeDurationMs=$null; recorded=$false } }
    }
    return ,$rows
}

function Get-OrchUsageBenchmarkResults {
    param([string] $ResultPath = '')
    $unavailable = [pscustomobject]@{ available=$false; message='Run results unavailable or out of date.'; generatedUtc=''; modelName=''; modelProvider=''; rows=@() }
    try {
        $context = Get-OrchUsageBenchmarkPinnedContext $ResultPath
        $rows = Get-OrchUsageBenchmarkSafeRows $context
        return [pscustomobject]@{ available=$true; message=''; generatedUtc=$context.generatedUtc.ToString('o'); modelName=[string]$context.data.model.name; modelProvider=[string]$context.data.model.provider; rows=@($rows) }
    } catch { return $unavailable }
}
