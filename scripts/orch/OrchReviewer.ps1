# OrchReviewer.ps1 - fixed verifier, then the reviewer session, then commit-pending or a decision.
# Windows PowerShell 5.1 only. The verifier never asks a model; the reviewer never commits.

$script:OrchReviewMaxDiffBytes = 40960

if (-not (Test-Path function:Get-OrchJobOwners)) { . (Join-Path $PSScriptRoot 'OrchOwners.ps1') }

if (-not (Test-Path function:Get-OrchForbiddenShellMatch)) {
    function Get-OrchForbiddenShellMatch {
        param([string] $Text)
        $pattern = '(?i)(\bRun-UnityJob(?:\.ps1)?\b|\borch\s+unity\b|\bunity(?:\.exe)?\s+(?:command|recompile|test)\b|\$\{?[A-Za-z_:]*unity[A-Za-z_]*\}?\s+(?:command|recompile|test)\b|\bgit\s+push\b|\bRemove-Item\b|\bStop-Process\b|\bSaveScene\b|\brm\s+-rf\b)'
        $m = [regex]::Match([string]$Text, $pattern)
        if ($m.Success) { return [string]$m.Value }
        return ''
    }
}
if (-not (Test-Path function:Get-OrchManagerAreaLab)) {
    function Get-OrchManagerAreaLab {
        param([string] $Root, [string] $Area)
        if (Test-Path function:Read-OrchLabRegistry) {
            $registry = Read-OrchLabRegistry $Root
            if ($registry.Contains($Area)) {
                $lab = [string]$registry[$Area].lab
                if ([IO.Directory]::Exists($lab)) { return $lab }
            }
        }
        return ''
    }
}
if (-not (Test-Path function:Test-OrchReviewSuites)) {
    . (Join-Path $PSScriptRoot 'OrchReviewSuites.ps1')
}
if (-not (Test-Path function:Stop-OrchManagerProcessTree)) {
    function Stop-OrchManagerProcessTree {
        param([int] $RootId)
        if ($RootId -le 0 -or $RootId -eq $PID) { return }
        try { Stop-Process -Id $RootId -Force -ErrorAction SilentlyContinue } catch { }
    }
}

function Get-OrchReviewCheckList {
    param($Checks)
    return @($Checks | Where-Object { -not [bool]$_.ok })
}

function Add-OrchReviewCheck {
    param($Checks, [string] $Name, [bool] $Ok, [string] $Detail = '')
    $text = ([string]$Detail) -replace "`r?`n", ' '
    if ($text.Length -gt 300) { $text = $text.Substring(0, 300) + '...' }
    $Checks.Add([pscustomobject]@{ name = $Name; ok = $Ok; detail = $text })
}

function Get-OrchReviewFileLines {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { $bytes = [IO.File]::ReadAllBytes($Path) } catch { return $null }
    foreach ($b in @($bytes)) { if ($b -eq 0) { return $null } }
    try { return @([IO.File]::ReadAllLines($Path, [Text.Encoding]::UTF8)) } catch { return $null }
}

function Get-OrchReviewGitLines {
    param([string] $Repo, [string] $Commit, [string] $Path)
    $r = Invoke-OrchGitText $Repo @('show', ($Commit + ':' + $Path))
    if ($r.exit -ne 0) { return @() }
    return @($r.out -split "`n")
}

function Get-OrchReviewDiff {
    param([string] $Lab, [string[]] $Paths)
    $text = New-Object System.Text.StringBuilder
    $removed = @()
    $added = 0
    $saw = @{}
    foreach ($path in @($Paths)) {
        if ([string]::IsNullOrWhiteSpace($path) -or $saw.ContainsKey($path)) { continue }
        $saw[$path] = $true
        $status = Invoke-OrchGitText $Lab @('status', '--porcelain', '--', $path)
        $untracked = ($status.out -match '(?m)^\?\?')
        [void]$text.AppendLine("--- a/$path")
        [void]$text.AppendLine("+++ b/$path")
        if ($untracked) {
            $full = Join-Path $Lab ($path -replace '/', '\')
            $lines = @(Get-OrchReviewFileLines $full)
            foreach ($line in @($lines)) {
                [void]$text.AppendLine('+' + [string]$line)
                $added++
            }
            continue
        }
        $diff = Invoke-OrchGitText $Lab @('diff', '--no-color', '-U0', 'HEAD', '--', $path)
        $lineNo = 0
        foreach ($line in @($diff.lines)) {
            [void]$text.AppendLine([string]$line)
            if ($line -match '^@@ -\d+(?:,\d+)? \+(\d+)') { $lineNo = [int]$Matches[1] - 1; continue }
            if ($line.StartsWith('+') -and -not $line.StartsWith('+++')) { $added++; $lineNo++; continue }
            if ($line.StartsWith('-') -and -not $line.StartsWith('---')) {
                $removed += [pscustomobject]@{ path = [string]$path; line = $lineNo; text = $line.Substring(1) }
                continue
            }
            if (-not $line.StartsWith('@@')) { $lineNo++ }
        }
    }
    return [pscustomobject]@{ text = $text.ToString(); removed = @($removed); added = $added }
}

function Get-OrchReviewStaleMirror {
    param([string] $Lab, $Removed)
    $info = Read-OrchLabInfo $Lab
    $violations = @()
    if ($null -eq $info -or [string]::IsNullOrWhiteSpace([string]$info.source)) { return @($violations) }
    $source = [string]$info.source
    $sourceHead = [string]$info.sourceHead
    if ([string]::IsNullOrWhiteSpace($sourceHead)) { return @($violations) }
    $headNow = ''
    try { $headNow = Get-OrchGitHead $source } catch { return @($violations) }
    $cacheHead = @{}
    $cacheBaseline = @{}
    foreach ($item in @($Removed)) {
        $path = [string]$item.path
        if (-not $cacheHead.ContainsKey($path)) { $cacheHead[$path] = @(Get-OrchReviewGitLines $source $headNow $path) }
        if (-not $cacheBaseline.ContainsKey($path)) { $cacheBaseline[$path] = @(Get-OrchReviewGitLines $source $sourceHead $path) }
        $marker = [string]$item.text
        if (@($cacheHead[$path]) -contains $marker -and -not (@($cacheBaseline[$path]) -contains $marker)) {
            $violations += "stale-mirror revert: $path removed '$marker' that is at source HEAD but not at sourceHead $sourceHead"
        }
    }
    return @($violations)
}

function Test-OrchReviewMetaGuids {
    param([string] $Lab, [string] $Source, [string[]] $Paths)
    $violations = @()
    $seen = @{}
    $head = ''
    if (-not [string]::IsNullOrWhiteSpace($Source)) { try { $head = Get-OrchGitHead $Source } catch { } }
    foreach ($path in @($Paths)) {
        if ($path -notmatch '(?i)\.meta$') { continue }
        $full = Join-Path $Lab ($path -replace '/', '\')
        $lines = @(Get-OrchReviewFileLines $full)
        if ($null -eq $lines) { $violations += "meta unreadable: $path"; continue }
        $guids = @()
        foreach ($line in @($lines)) {
            $m = [regex]::Match($line, '(?im)^\s*guid\s*:\s*([0-9A-Fa-f]+)\s*$')
            if ($m.Success) { $guids += $m.Groups[1].Value }
        }
        if ($guids.Count -ne 1) { $violations += "meta $path has $($guids.Count) guid lines"; continue }
        $guid = [string]$guids[0]
        if ($guid -notmatch '^[0-9A-Fa-f]{32}$') { $violations += "meta $path guid is not 32 hex: $guid"; continue }
        if ($seen.ContainsKey($guid.ToLowerInvariant())) { $violations += "duplicate guid $guid in $path and $($seen[$guid.ToLowerInvariant()])"; continue }
        $seen[$guid.ToLowerInvariant()] = $path
        if (-not [string]::IsNullOrWhiteSpace($head)) {
            $grep = Invoke-OrchGitText $Source @('grep', '-F', '-n', '-e', $guid, $head, '--', '*.meta')
            if ($grep.exit -eq 0) { $violations += "meta $path guid $guid already exists at source HEAD" }
        }
    }
    return @($violations)
}

function Invoke-OrchReviewVerifier {
    param([string] $Root, $Job)
    $area = [string]$Job.area
    $lab = [string]$Job.labRoot
    if ([string]::IsNullOrWhiteSpace($lab) -or -not [IO.Directory]::Exists($lab)) {
        $lab = Get-OrchManagerAreaLab $Root $area
    }
    $runDir = [string]$Job.runDir
    if ([string]::IsNullOrWhiteSpace($runDir) -or -not [IO.Directory]::Exists($runDir)) {
        $runDir = Find-OrchFleetRunDir $Job
    }
    if ([string]::IsNullOrWhiteSpace($runDir) -or -not [IO.Directory]::Exists($runDir)) {
        $runDir = Join-Path (Join-Path $Root 'review') ([string]$Job.id)
        if (-not [IO.Directory]::Exists($runDir)) { $null = [IO.Directory]::CreateDirectory($runDir) }
    }
    $checks = New-Object 'System.Collections.Generic.List[object]'
    $paths = @()
    if (Test-OrchProp $Job 'filesChanged') { $paths = @($Job.filesChanged | ForEach-Object { [string]$_ }) }
    if ($paths.Count -eq 0 -and [IO.Directory]::Exists($lab)) { $paths = @(Get-OrchLabChangedPaths $lab) }
    $paths = @($paths | Sort-Object -Unique)
    $ownerMap = Get-OrchJobOwners $Root $Job
    $own = Test-OrchOwnership -Root $Root -Area $area -Paths $paths -Owners $ownerMap.owners
    Add-OrchReviewCheck $checks 'ownership' ([bool]$own.ok) (($own.violations | ForEach-Object { "$($_.path):$($_.reason)" }) -join '; ')
    $suites = @(Test-OrchReviewSuites -Lab $lab -Root $Root)
    $suiteFail = @($suites | Where-Object { -not [bool]$_.ok })
    Add-OrchReviewCheck $checks 'suites' ($suiteFail.Count -eq 0) ("$($suites.Count) named suites; failures=" + ($suiteFail.suite -join ','))
    $diff = Get-OrchReviewDiff $lab $paths
    $stale = @(Get-OrchReviewStaleMirror $lab $diff.removed)
    Add-OrchReviewCheck $checks 'stale-mirror' ($stale.Count -eq 0) ($stale -join '; ')
    $info = Read-OrchLabInfo $lab
    $source = ''
    if ($null -ne $info) { $source = [string]$info.source }
    $guidProblems = @(Test-OrchReviewMetaGuids $lab $source $paths)
    Add-OrchReviewCheck $checks 'meta-guids' ($guidProblems.Count -eq 0) ($guidProblems -join '; ')
    $forbidden = @()
    $oversize = @()
    foreach ($path in @($paths)) {
        $full = Join-Path $lab ($path -replace '/', '\')
        $lines = @(Get-OrchReviewFileLines $full)
        if ($null -eq $lines) { continue }
        if ($lines.Count -gt 500) { $oversize += "$path has $($lines.Count) lines" }
        $hit = Get-OrchForbiddenShellMatch (($lines -join "`n"))
        if ($hit) { $forbidden += "$path contains '$hit'" }
    }
    Add-OrchReviewCheck $checks 'forbidden-shell-words' ($forbidden.Count -eq 0) ($forbidden -join '; ')
    Add-OrchReviewCheck $checks 'files-under-500-lines' ($oversize.Count -eq 0) ($oversize -join '; ')
    $ok = (@($checks | Where-Object { -not [bool]$_.ok }).Count -eq 0)
    $verify = [ordered]@{
        jobId = [string]$Job.id; area = $area; lab = $lab; runDir = $runDir
        checkedUtc = (Get-OrchUtc); clean = $ok
        checks = @($checks.ToArray()); suites = @($suites); paths = @($paths)
        removed = @($diff.removed); diffAdded = [int]$diff.added
        diffBytes = [Text.Encoding]::UTF8.GetByteCount([string]$diff.text)
    }
    $verifyPath = Join-Path $runDir 'verify.json'
    Write-OrchTextAtomic -Path $verifyPath -Text ((ConvertTo-Json -InputObject $verify -Depth 10) + "`n")
    return [pscustomobject]@{ Ok = $ok; Path = $verifyPath; Data = $verify; Diff = $diff.text; Removed = @($diff.removed) }
}

function Get-OrchReviewVerdict {
    param([string] $Text)
    $candidate = ''
    $fence = [regex]::Match($Text, '(?is)```(?:json)?\s*(\{.*?\})\s*```')
    if ($fence.Success) { $candidate = $fence.Groups[1].Value }
    else {
        $start = $Text.IndexOf('{')
        $end = $Text.LastIndexOf('}')
        if ($start -ge 0 -and $end -gt $start) { $candidate = $Text.Substring($start, $end - $start + 1) }
    }
    if ([string]::IsNullOrWhiteSpace($candidate)) { return [pscustomobject]@{ ok = $false; verdict = 'fail'; reasons = @('reviewer returned no JSON verdict'); handChecks = @() } }
    $obj = $null
    try { $obj = ConvertFrom-Json -InputObject $candidate -ErrorAction Stop }
    catch { return [pscustomobject]@{ ok = $false; verdict = 'fail'; reasons = @('reviewer JSON is malformed'); handChecks = @() } }
    $verdict = [string]$obj.verdict
    if ($verdict -notin @('pass', 'fail', 'needs-user')) {
        return [pscustomobject]@{ ok = $false; verdict = 'fail'; reasons = @("reviewer verdict '$verdict' is not pass|fail|needs-user"); handChecks = @() }
    }
    $reasons = @(); $handChecks = @()
    if (Test-OrchProp $obj 'reasons') { $reasons = @($obj.reasons | ForEach-Object { [string]$_ }) }
    if (Test-OrchProp $obj 'handChecks') { $handChecks = @($obj.handChecks | ForEach-Object { [string]$_ }) }
    return [pscustomobject]@{ ok = $true; verdict = $verdict; reasons = @($reasons); handChecks = @($handChecks) }
}

function Write-OrchReviewPending {
    param([string] $Root, $Job, $Verify, $Verdict)
    $dir = Join-Path $Root 'commit-pending'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $stamp = (Get-OrchUtc).Replace(':', '-').Replace('.', '-')
    $path = Join-Path $dir ("$([string]$Job.area)-$stamp.json")
    $files = @()
    foreach ($p in @($Verify.Data.paths)) {
        $full = Join-Path ([string]$Verify.Data.lab) ([string]$p -replace '/', '\')
        $sha = ''
        if ([IO.File]::Exists($full)) {
            try { $sha = (Get-FileHash -LiteralPath $full -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant() } catch { $sha = '' }
        }
        $files += [ordered]@{ path = [string]$p; sha256 = $sha; exists = [IO.File]::Exists($full) }
    }
    $labCommit = ''
    try { $labCommit = Get-OrchGitHead ([string]$Verify.Data.lab) } catch { }
    $record = [ordered]@{
        area = [string]$Job.area; jobId = [string]$Job.id; lab = [string]$Verify.Data.lab
        labCommit = $labCommit; runDir = [string]$Verify.Data.runDir; createdUtc = (Get-OrchUtc)
        paths = @($Verify.Data.paths); files = @($files); verdict = 'pass'
        reviewer = [ordered]@{ verdict = $Verdict.verdict; reasons = @($Verdict.reasons); handChecks = @($Verdict.handChecks) }
        verify = [string]$Verify.Path; sha256 = [ordered]@{}
    }
    foreach ($f in @($files)) { $record.sha256[[string]$f.path] = [string]$f.sha256 }
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $record -Depth 10) + "`n")
    return $path
}

function Set-OrchReviewRecord {
    param([string] $Root, [string] $JobId, [string] $Verdict, [string] $Path = '')
    $path = Join-Path $Root 'manager-review.json'
    $map = [ordered]@{}
    if ([IO.File]::Exists($path)) {
        try {
            $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop
            foreach ($p in $raw.PSObject.Properties) { $map[$p.Name] = $p.Value }
        } catch { }
    }
    $map[$JobId] = [ordered]@{ verdict = $Verdict; utc = (Get-OrchUtc); record = $Path }
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $map -Depth 8) + "`n")
}

function Get-OrchReviewedJobs {
    param([string] $Root)
    $path = Join-Path $Root 'manager-review.json'
    $map = @{}
    if (-not [IO.File]::Exists($path)) { return $map }
    try {
        $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop
        foreach ($p in $raw.PSObject.Properties) { $map[[string]$p.Name] = $p.Value }
    } catch { }
    return $map
}

function Invoke-OrchReviewerJob {
    param([string] $Root, $Job, [string] $DshEntry = '')
    $currentMode = Get-OrchMode $Root
    if ($currentMode -eq 'claude') { return [pscustomobject]@{ verdict = 'refused'; reason = 'claude mode'; pending = '' } }
    $area = [string]$Job.area
    $budget = Test-OrchManagerResumeBudget $Root $area
    if (-not $budget.ok) {
        $null = Add-OrchManagerEvent $Root 'manager.refused' @{ reason = $budget.reason; kind = 'review'; area = $area } 'reviewer'
        $null = Add-OrchManagerBudgetDecision $Root 'resumes' $budget.reason
        return [pscustomobject]@{ verdict = 'refused'; reason = $budget.reason; pending = '' }
    }
    $verify = Invoke-OrchReviewVerifier $Root $Job
    $brief = ''
    $task = [string]$Job.taskFile
    if (-not [string]::IsNullOrWhiteSpace($task) -and [IO.File]::Exists($task)) {
        $brief = [IO.File]::ReadAllText($task, [Text.Encoding]::UTF8)
        if ($brief.Length -gt 12000) { $brief = $brief.Substring(0, 12000) + "`n[brief truncated]" }
    }
    $diffText = [string]$verify.Diff
    if ([Text.Encoding]::UTF8.GetByteCount($diffText) -gt $script:OrchReviewMaxDiffBytes) {
        $cut = [Math]::Min($diffText.Length, 19000)
        $diffText = $diffText.Substring(0, $cut) + "`n`n[diff truncated to 40 KB; full diff is in the lab]"
    }
    $prompt = @(
        '# Reviewer brief',
        "area: $area",
        "job: $($Job.id)",
        "run dir: $($Job.runDir)",
        'The fixed verifier has already run. Do not commit, do not copy, do not edit.',
        'Return only one JSON object: {"verdict":"pass|fail|needs-user","reasons":["..."],"handChecks":["..."]}',
        'pass means every risk was checked; fail means the work must go back; needs-user means only the user can decide.',
        '',
        '## Brief',
        $brief,
        '',
        '## verify.json',
        (ConvertTo-Json -InputObject $verify.Data -Depth 10),
        '',
        '## Diff (or changed-file preview)',
        $diffText
    ) -join "`r`n"
    $dir = Join-Path (Join-Path $Root 'manager') 'reviews'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $taskFile = Join-Path $dir ([string]$Job.id + '-' + (Get-OrchUtc).Replace(':', '-').Replace('.', '-') + '.md')
    Write-OrchTextAtomic -Path $taskFile -Text $prompt
    $run = Invoke-OrchManagerSession $Root 'reviewer' $taskFile $DshEntry
    $verdict = $null
    if (-not $run.ok) {
        $verdict = [pscustomobject]@{ ok = $false; verdict = 'fail'; reasons = @($run.error); handChecks = @() }
    } else {
        $final = ''
        if ($null -ne $run.record -and (Test-OrchProp $run.record 'final')) { $final = [string]$run.record.final }
        $verdict = Get-OrchReviewVerdict $final
    }
    $effective = [string]$verdict.verdict
    $reasons = @($verdict.reasons)
    $modeNow = Read-OrchModeFile $Root
    if ($modeNow.mode -eq 'shadow') {
        $shadowPath = Write-OrchManagerShadow $Root @([ordered]@{
            index = 1; kind = 'review'; status = 'shadow'; reason = ''; detail = ("$area $($Job.id) " + $effective)
        })
        $null = Add-OrchManagerEvent $Root 'manager.shadow' @{ file = $shadowPath; actions = 1 } 'reviewer'
        Set-OrchReviewRecord $Root ([string]$Job.id) 'shadow' $shadowPath
        return [pscustomobject]@{ verdict = 'shadow'; reasons = @($reasons); pending = $shadowPath; verify = $verify.Path }
    }
    if (-not $verify.Ok) {
        $effective = 'fail'
        $failed = @($verify.Data.checks | Where-Object { -not [bool]$_.ok } | ForEach-Object { "$($_.name): $($_.detail)" })
        $reasons = @($failed) + @($reasons)
    }
    $recordPath = ''
    if ($effective -eq 'pass') {
        $recordPath = Write-OrchReviewPending $Root $Job $verify $verdict
    } elseif ($effective -eq 'needs-user') {
        $question = "Reviewer needs the user for $area job $($Job.id): " + (($reasons | Select-Object -First 6) -join ' | ')
        $id = 'review-' + [string]$Job.id
        try { $null = Invoke-DecideAdd (ConvertTo-OrchArgs @($id, '-Question', $question)) $Root 'reviewer' } catch { }
        $recordPath = $id
    } else {
        $body = "review failed for $area job $($Job.id):`r`n" + (($reasons | Select-Object -First 20) -join "`r`n")
        if ($body.Length -gt 12000) { $body = $body.Substring(0, 12000) }
        try { $null = Send-OrchMailMessage $Root 'reviewer' $area $body $false } catch { }
    }
    $null = Add-OrchManagerEvent $Root 'review.done' @{
        jobId = [string]$Job.id; area = $area; verdict = $effective; reasons = @($reasons); record = $recordPath
    } 'reviewer'
    Set-OrchReviewRecord $Root ([string]$Job.id) $effective $recordPath
    return [pscustomobject]@{ verdict = $effective; reasons = @($reasons); pending = $recordPath; verify = $verify.Path }
}

function Invoke-OrchReviewerTick {
    param([string] $Root, [string] $DshEntry = '')
    $mode = Read-OrchModeFile $Root
    if ($mode.mode -eq 'claude') {
        return (New-OrchOutput 'mode=claude review=noop' ([ordered]@{ mode = 'claude'; reviewed = 0 }))
    }
    $reviewed = Get-OrchReviewedJobs $Root
    $jobs = @(Get-OrchFleetJobs (Read-OrchFleetState $Root) | Where-Object {
        [string]$_.state -eq 'finished' -and -not [bool]$_.ownershipFail -and [string]$_.result -ne 'ownership-fail'
    })
    $results = @()
    foreach ($job in $jobs) {
        if ($reviewed.ContainsKey([string]$job.id)) { continue }
        $r = Invoke-OrchReviewerJob $Root $job $DshEntry
        $results += [ordered]@{ job = [string]$job.id; area = [string]$job.area; verdict = $r.verdict; record = $r.pending }
        if ($r.verdict -ne 'refused') { break }
    }
    $lines = @("mode=$($mode.mode) reviewed=$($results.Count)")
    foreach ($r in @($results)) { $lines += "  $($r.job) $($r.area) $($r.verdict) $($r.record)" }
    return (New-OrchOutput $lines ([ordered]@{ mode = $mode.mode; reviewed = @($results) }))
}

function Invoke-OrchReviewCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ([string]$Verb) {
        'tick' { return (Invoke-OrchReviewerTick $Root (Get-OrchOpt $parsed 'dshentry')) }
        'verify' {
            $id = Require-OrchOpt $parsed 'job'
            $job = Find-OrchFleetJob (Read-OrchFleetState $Root) $id
            if ($null -eq $job) { Throw-Orch 3 "review: unknown job '$id'" }
            $verify = Invoke-OrchReviewVerifier $Root $job
            $lines = @("verify=$($verify.Path) clean=$($verify.Ok)")
            foreach ($c in @($verify.Data.checks)) {
                $mark = 'PASS'; if (-not [bool]$c.ok) { $mark = 'FAIL' }
                $lines += "$mark $($c.name) $($c.detail)"
            }
            return (New-OrchOutput $lines ([ordered]@{ clean = $verify.Ok; verify = $verify.Path; data = $verify.Data }))
        }
        default { Throw-Orch 3 "usage: unknown review verb '$Verb'" }
    }
}

function Invoke-OrchReviewerLoop {
    param([string] $Root, [int] $IntervalSec = 60, [switch] $Once, [string] $DshEntry = '')
    if ($IntervalSec -lt 1) { $IntervalSec = 1 }
    while ($true) {
        $tick = Invoke-OrchReviewerTick $Root $DshEntry
        if ($tick.Text) { foreach ($line in @($tick.Text)) { Write-Output ([string]$line) } }
        if ($Once) { return }
        Start-Sleep -Seconds $IntervalSec
    }
}
