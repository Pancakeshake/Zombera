# Test-WorkerAutoEvidence.ps1 - strict T25c trial-ledger validation and comparable evidence.
[CmdletBinding()]
param([string] $LabRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($LabRoot)) { $LabRoot = $repo }
. (Join-Path $repo 'scripts\orch\OrchWorkerAutoEvidence.ps1')

$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name $Detail" }
}
function Write-TestText([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function New-EvidenceState([string] $Name, $Tasks, [string[]] $Rows) {
    $state = Join-Path $repo ('test-state\worker-auto-evidence-' + $Name + '-' + [guid]::NewGuid().ToString('N'))
    $dir = Join-Path $state 'assignments'
    $null = New-Item -ItemType Directory -Path $dir -Force
    Write-TestText (Join-Path $dir 'assignments.json') ((ConvertTo-Json -InputObject @{ tasks = @($Tasks) } -Depth 8) + "`n")
    $text = ''
    if (@($Rows).Count -gt 0) { $text = (@($Rows) -join "`n") + "`n" }
    Write-TestText (Join-Path $dir 'trials.jsonl') $text
    return $state
}
function New-TrialRow {
    param([string] $TaskId, [string] $Agent, [string] $Model, [string] $SampleId, $Score,
        [string] $Scorer = 'exact-normalized', $Ok = $true, [string] $Utc = '', [string] $Notes = '',
        [string] $TrialId = 'trial-1', [string] $SamplePrefix = 's', $Cost = 0.1, $Wall = 100, $Synthetic = $false, $Provenance = $null)
    if ([string]::IsNullOrWhiteSpace($Utc)) { $Utc = [DateTime]::UtcNow.ToString('o') }
    $row = [ordered]@{
        taskId = $TaskId; agent = $Agent; model = $Model; trialId = $TrialId; sampleId = $SampleId
        utc = $Utc; ok = $Ok; inputTokens = 10; outputTokens = 5; cacheReadTokens = 0
        costUsd = $Cost; wallMs = $Wall; score = $Score; scorer = $Scorer; notes = $Notes; synthetic = $Synthetic
    }
    if ($null -ne $Provenance) { foreach ($key in $Provenance.Keys) { $row[$key] = $Provenance[$key] } }
    return (ConvertTo-Json -InputObject $row -Compress -Depth 6)
}
$now = [DateTime]::UtcNow
$candidates = @(
    [pscustomobject]@{ id='luna'; provider='codex'; model='gpt-6.2-astra' },
    [pscustomobject]@{ id='deepseek'; provider='deepseek'; model='deepseek-flash' },
    [pscustomobject]@{ id='local'; provider='local'; model='qwen2.5-coder:7b' }
)
$order = @('luna','deepseek','local')
$allowance = @{
    luna = [pscustomobject]@{ tier = 0; low = $false; exhausted = $false }
    deepseek = [pscustomobject]@{ tier = 0; low = $false; exhausted = $false }
    local = [pscustomobject]@{ tier = 0; low = $false; exhausted = $false }
}
$script:fetchCalls = 0
$script:keyCalls = 0
function Invoke-OrchBalanceFetch { $script:fetchCalls++; throw 'fetch must not be called' }
function Get-OrchDeepSeekKey { $script:keyCalls++; throw 'key must not be read' }

$reviewTask = [ordered]@{ id='cal-review'; routingTaskType='reasoning-review'; evidenceKind='measured'; minScore=0.8 }
$implTask = [ordered]@{ id='cal-impl'; routingTaskType='fully-specified-implementation'; evidenceKind='measured'; minScore=0.9 }
$noConsent = [ordered]@{ id='cal-noconsent'; routingTaskType='reasoning-review' }
$notRun = [ordered]@{ id='cal-notrun'; routingTaskType='reasoning-review'; evidenceKind='not-run' }
$mainRows = @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.9),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.8),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.9)
)
$main = New-EvidenceState 'main' @($reviewTask) $mainRows
$bench = Get-OrchWorkerAutoBenchmark -Root $main -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'comparable measured evidence keeps the qualified policy-order candidate' ($bench.state -eq 'qualified' -and $bench.winner -eq 'luna' -and $bench.samples -eq 2) $bench.reason
Check 'comparable mean and success rate use the common sample set' ($null -ne $bench.stats['luna'] -and [math]::Abs([double]$bench.stats['luna'].meanScore - 0.95) -lt 0.0001 -and [double]$bench.stats['luna'].okRate -eq 1.0) ''
Check 'the benchmark explanation names the calibration task and scorer' ($bench.reason.Contains('cal-review') -and $bench.reason.Contains('exact-normalized')) $bench.reason
Check 'ranking evidence reads no balance fetch or API key' ($script:fetchCalls -eq 0 -and $script:keyCalls -eq 0) ''

$dupState = New-EvidenceState 'duplicate' @($reviewTask) (@($mainRows) + @((New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.1)))
$dupBench = Get-OrchWorkerAutoBenchmark -Root $dupState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'a duplicate sample row cannot inflate the sample count or mean' `
    ($dupBench.state -eq 'qualified' -and $dupBench.samples -eq 2 -and $dupBench.duplicates -eq 1 -and
     [math]::Abs([double]$dupBench.stats['luna'].meanScore - 0.95) -lt 0.0001) $dupBench.reason

$wrongIdentity = @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.3-nova' 's1' 1.0),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-chat' 's1' 1.0),
    (New-TrialRow 'cal-review' 'local' 'qwen2.5-coder:14b' 's1' 1.0),
    (New-TrialRow 'cal-review' 'claude' 'claude-opus-5-5' 's1' 1.0)
)
$identityState = New-EvidenceState 'identity' @($reviewTask) (@($mainRows) + $wrongIdentity)
$identityBench = Get-OrchWorkerAutoBenchmark -Root $identityState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'wrong and unknown model identities are not counted as worker evidence' `
    ($identityBench.state -eq 'qualified' -and $identityBench.winner -eq 'luna' -and $identityBench.stats['luna'].runs -eq 2) $identityBench.reason

$scorerState = New-EvidenceState 'scorer' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.9 'exact-normalized'),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.9 'json-format')
)
$scorerBench = Get-OrchWorkerAutoBenchmark -Root $scorerState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'different scorers are not compared' ($scorerBench.state -eq 'no-comparable') $scorerBench.reason

$sampleState = New-EvidenceState 'samples' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.9),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.9)
)
$sampleBench = Get-OrchWorkerAutoBenchmark -Root $sampleState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'disjoint sample sets are not compared' ($sampleBench.state -eq 'no-comparable') $sampleBench.reason

$staleState = New-EvidenceState 'stale' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0 -Utc $now.AddDays(-8).ToString('o')),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 1.0 -Utc $now.AddHours(1).ToString('o'))
)
$staleBench = Get-OrchWorkerAutoBenchmark -Root $staleState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'stale and future timestamps are ignored honestly' ($staleBench.state -eq 'no-comparable') $staleBench.reason

$invalidState = New-EvidenceState 'invalid' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' '0.9'),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.5),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' -0.1),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.9 -Ok 'true'),
    (New-TrialRow 'cal-review' 'local' 'qwen2.5-coder:7b' 's1' 0.9 -Cost '1.0')
)
$invalidBench = Get-OrchWorkerAutoBenchmark -Root $invalidState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'string, boolean, out-of-range and wrong-numeric-type rows are ignored' ($invalidBench.state -eq 'no-comparable') $invalidBench.reason

$syntheticState = New-EvidenceState 'synthetic' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0 -Notes 'synthetic fixture'),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0 -TrialId 'fake-1'),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' $null -Scorer 'manual'),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' $null -Scorer 'none'),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's3' 1.0 -Scorer 'manual-review-required'),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's4' 1.0 -Scorer 'unavailable')
)
$syntheticBench = Get-OrchWorkerAutoBenchmark -Root $syntheticState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'synthetic, manual, fake and unscored evidence is ignored' ($syntheticBench.state -eq 'no-comparable') $syntheticBench.reason

$floorState = New-EvidenceState 'floors' @($implTask) @(
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's1' 0.85),
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's2' 0.85),
    (New-TrialRow 'cal-impl' 'deepseek' 'deepseek-flash' 's1' 0.95),
    (New-TrialRow 'cal-impl' 'deepseek' 'deepseek-flash' 's2' 0.95)
)
$floorBench = Get-OrchWorkerAutoBenchmark -Root $floorState -TaskType 'fully-specified-implementation' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'the task minScore floor excludes a below-floor candidate' ($floorBench.state -eq 'qualified' -and $floorBench.winner -eq 'deepseek') $floorBench.reason
$successState = New-EvidenceState 'success' @($implTask) @(
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's1' 0.95),
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's2' $null -Ok $false),
    (New-TrialRow 'cal-impl' 'deepseek' 'deepseek-flash' 's1' 0.9),
    (New-TrialRow 'cal-impl' 'deepseek' 'deepseek-flash' 's2' 0.9)
)
$successBench = Get-OrchWorkerAutoBenchmark -Root $successState -TaskType 'fully-specified-implementation' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'the 0.9 success-rate floor excludes a candidate with a failed sample' ($successBench.state -eq 'qualified' -and $successBench.winner -eq 'deepseek') $successBench.reason
Check 'a failed measured run stays in the success-rate denominator' `
    ($null -ne $successBench.stats['luna'] -and [math]::Abs([double]$successBench.stats['luna'].okRate - 0.5) -lt 0.0001) ([string]$successBench.stats['luna'].okRate)

$oldUtc = $now.AddHours(-2).ToString('o')
$newUtc = $now.AddMinutes(-1).ToString('o')
$trialState = New-EvidenceState 'trials' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0 -TrialId 'trial-old' -Utc $oldUtc),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0 -TrialId 'trial-old' -Utc $oldUtc),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.0 -TrialId 'trial-old' -Utc $oldUtc),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.0 -TrialId 'trial-old' -Utc $oldUtc),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.0 -TrialId 'trial-new' -Utc $newUtc),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.0 -TrialId 'trial-new' -Utc $newUtc),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 1.0 -TrialId 'trial-new' -Utc $newUtc),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 1.0 -TrialId 'trial-new' -Utc $newUtc)
)
$trialBench = Get-OrchWorkerAutoBenchmark -Root $trialState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'only the newest trialId is compared, so old runs cannot hide newer results' `
    ($trialBench.state -eq 'qualified' -and $trialBench.winner -eq 'deepseek' -and
     $trialBench.reason -match 'trial-new' -and $trialBench.reason -notmatch 'trial-old') $trialBench.reason
Check 'same task and sample IDs from different trialIds are never merged' `
    ($trialBench.stats['deepseek'].runs -eq 2 -and $trialBench.stats['luna'].runs -eq 2) ''

$singleState = New-EvidenceState 'single' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.95),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.95)
)
$singleBench = Get-OrchWorkerAutoBenchmark -Root $singleState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'a single measured candidate may qualify without implying it beat unmeasured alternatives' `
    ($singleBench.state -eq 'qualified' -and $singleBench.winner -eq 'luna' -and
     $singleBench.reason -match 'single measured candidate' -and $singleBench.reason -match 'no head-to-head comparison') $singleBench.reason

$provMismatch = New-EvidenceState 'provenance-mismatch' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0 -Provenance @{ sourceCommit='aaa' }),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0 -Provenance @{ sourceCommit='aaa' }),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 1.0 -Provenance @{ sourceCommit='bbb' }),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 1.0 -Provenance @{ sourceCommit='bbb' })
)
$provMismatchBench = Get-OrchWorkerAutoBenchmark -Root $provMismatch -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'incompatible explicit provenance is not compared on matching IDs alone' `
    ($provMismatchBench.state -eq 'no-comparable') $provMismatchBench.reason
$provMatch = New-EvidenceState 'provenance-match' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0 -Provenance @{ sourceCommit='aaa' }),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0 -Provenance @{ sourceCommit='aaa' }),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95 -Provenance @{ sourceCommit='aaa' }),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95 -Provenance @{ sourceCommit='aaa' })
)
$provMatchBench = Get-OrchWorkerAutoBenchmark -Root $provMatch -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'matching provenance fields remain comparable' ($provMatchBench.state -eq 'qualified' -and $provMatchBench.winner -eq 'luna') $provMatchBench.reason
$provCross = New-EvidenceState 'provenance-cross' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0 -Provenance @{ sourceCommit='aaa'; profile='gpt-6.2-astra'; effort='medium' }),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0 -Provenance @{ sourceCommit='aaa'; profile='gpt-6.2-astra'; effort='medium' }),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95 -Provenance @{ sourceCommit='aaa'; profile='deepseek-flash'; effort='' }),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95 -Provenance @{ sourceCommit='aaa'; profile='deepseek-flash'; effort='' })
)
$provCrossBench = Get-OrchWorkerAutoBenchmark -Root $provCross -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'provider-specific profile and effort may differ legitimately across workers' `
    ($provCrossBench.state -eq 'qualified' -and $provCrossBench.winner -eq 'luna') $provCrossBench.reason
$provSame = New-EvidenceState 'provenance-same-candidate' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0 -Provenance @{ profile='profile-a'; effort='medium' }),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0 -Provenance @{ profile='profile-b'; effort='medium' }),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 1.0 -Provenance @{ profile='deepseek-flash'; effort='' }),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 1.0 -Provenance @{ profile='deepseek-flash'; effort='' })
)
$provSameBench = Get-OrchWorkerAutoBenchmark -Root $provSame -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'one candidate with inconsistent profile provenance is not compared' `
    ($provSameBench.state -eq 'no-comparable') $provSameBench.reason
$lunaEffortState = New-EvidenceState 'luna-effort' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0 -Provenance @{ effort='high' }),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0 -Provenance @{ effort='high' }),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95)
)
$lunaEffortBench = Get-OrchWorkerAutoBenchmark -Root $lunaEffortState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'Luna evidence at a non-medium explicit effort is not compared' `
    ($lunaEffortBench.state -eq 'qualified' -and $lunaEffortBench.winner -eq 'deepseek' -and
     $null -eq $lunaEffortBench.stats['luna']) $lunaEffortBench.reason

$partialState = New-EvidenceState 'partial-cost' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.95 -Cost 0.2),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.95 -Cost $null -Wall $null),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95 -Cost 0.1),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95 -Cost 0.1)
)
$partialBench = Get-OrchWorkerAutoBenchmark -Root $partialState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'incomplete cost and runtime coverage is UNKNOWN, not a partial median' `
    ($partialBench.state -eq 'qualified' -and $null -eq $partialBench.stats['luna'].medianCostUsd -and
     $null -eq $partialBench.stats['luna'].medianWallMs -and [int]$partialBench.stats['luna'].costCoverage -eq 1) ''
$completeCostState = New-EvidenceState 'complete-cost' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.95 -Cost 0.2),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.95 -Cost 0.2),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95 -Cost 0.1),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95 -Cost 0.1)
)
$completeCostBench = Get-OrchWorkerAutoBenchmark -Root $completeCostState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'complete comparable cost breaks an otherwise equal qualified tie and names the criterion' `
    ($completeCostBench.state -eq 'qualified' -and $completeCostBench.winner -eq 'deepseek' -and
     [double]$completeCostBench.stats['deepseek'].medianCostUsd -eq 0.1 -and
     $completeCostBench.reason -match 'ranking=comparable-cost') $completeCostBench.reason
$runtimeState = New-EvidenceState 'runtime' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.95 -Cost 0.1 -Wall 300),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.95 -Cost 0.1 -Wall 300),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95 -Cost 0.1 -Wall 100),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95 -Cost 0.1 -Wall 100)
)
$runtimeBench = Get-OrchWorkerAutoBenchmark -Root $runtimeState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'complete comparable runtime breaks an equal cost tie and names the criterion' `
    ($runtimeBench.state -eq 'qualified' -and $runtimeBench.winner -eq 'deepseek' -and
     $runtimeBench.reason -match 'ranking=comparable-runtime') $runtimeBench.reason
$policyOrderState = New-EvidenceState 'policy-order' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.95 -Cost 0.1 -Wall 100),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.95 -Cost 0.1 -Wall 100),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95 -Cost 0.1 -Wall 100),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95 -Cost 0.1 -Wall 100)
)
$policyOrderBench = Get-OrchWorkerAutoBenchmark -Root $policyOrderState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'an all-equal qualified set names the stable task-policy criterion' `
    ($policyOrderBench.state -eq 'qualified' -and $policyOrderBench.winner -eq 'luna' -and
     $policyOrderBench.reason -match 'ranking=task-policy-order') $policyOrderBench.reason
$partialMetricState = New-EvidenceState 'partial-determinism' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.95 -Cost $null -Wall 100),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.95 -Cost $null -Wall 100),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95 -Cost 0.2 -Wall 200),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95 -Cost 0.2 -Wall 200),
    (New-TrialRow 'cal-review' 'local' 'qwen2.5-coder:7b' 's1' 0.95 -Cost 0.1 -Wall $null),
    (New-TrialRow 'cal-review' 'local' 'qwen2.5-coder:7b' 's2' 0.95 -Cost 0.1 -Wall $null)
)
$partialMetric1 = Get-OrchWorkerAutoBenchmark -Root $partialMetricState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
$partialMetric2 = Get-OrchWorkerAutoBenchmark -Root $partialMetricState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'partial metric coverage cannot create a nondeterministic winner' `
    ($partialMetric1.state -eq 'qualified' -and $partialMetric1.winner -ceq $partialMetric2.winner -and
     [string]$partialMetric1.reason -ceq [string]$partialMetric2.reason -and
     $partialMetric1.winner -eq 'luna' -and $partialMetric1.reason -match 'ranking=task-policy-order') $partialMetric1.reason
$threeStats = @(
    [pscustomobject]@{ id='luna'; medianCostUsd=0.1; medianWallMs=100 },
    [pscustomobject]@{ id='deepseek'; medianCostUsd=0.2; medianWallMs=100 },
    [pscustomobject]@{ id='local'; medianCostUsd=0.3; medianWallMs=100 }
)
$threeAllowance = @{
    luna = [pscustomobject]@{ tier = 1; low = $true }
    deepseek = [pscustomobject]@{ tier = 0; low = $false }
    local = [pscustomobject]@{ tier = 0; low = $false }
}
$threeWinner = Select-OrchWorkerAutoBest -Stats $threeStats -Order @('local','deepseek','luna') -Allowance $threeAllowance
$threeCriterion = Get-OrchWorkerAutoRankingCriterion -Winner $threeWinner -Stats $threeStats -Allowance $threeAllowance
Check 'the displayed criterion follows the progressive tier-then-cost selection, not all-peer order' `
    ($threeWinner.id -eq 'deepseek' -and $threeCriterion -ieq 'allowance-conservation+comparable-cost') $threeCriterion

$flagState = New-EvidenceState 'flags' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.7),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.7),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's3' 1.0 -Synthetic $true),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's3' 0.95)
)
$flagBench = Get-OrchWorkerAutoBenchmark -Root $flagState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'an explicit synthetic flag vetoes otherwise measured-looking evidence' `
    ($flagBench.state -eq 'qualified' -and $flagBench.winner -eq 'deepseek' -and $flagBench.stats['luna'].runs -eq 2) $flagBench.reason
$flagTask = [ordered]@{ id='cal-flagged'; routingTaskType='reasoning-review'; evidenceKind='measured'; minScore=0.8; synthetic=$true }
$flagTaskState = New-EvidenceState 'task-flag' @($flagTask) @()
$flagTaskBench = Get-OrchWorkerAutoBenchmark -Root $flagTaskState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'an explicit synthetic task flag vetoes measured task metadata' ($flagTaskBench.state -eq 'no-consent') $flagTaskBench.reason

$unsafeTask = [ordered]@{ id='C:\private\cal'; routingTaskType='reasoning-review'; evidenceKind='measured'; minScore=0.8 }
$unsafeState = New-EvidenceState 'labels' @($unsafeTask) @(
    (New-TrialRow 'C:\private\cal' 'codex' 'gpt-6.2-astra' 's1' 0.7 -Scorer 'secret-scorer'),
    (New-TrialRow 'C:\private\cal' 'codex' 'gpt-6.2-astra' 's2' 0.7 -Scorer 'secret-scorer'),
    (New-TrialRow 'C:\private\cal' 'deepseek' 'deepseek-flash' 's1' 1.0 -Scorer 'secret-scorer'),
    (New-TrialRow 'C:\private\cal' 'deepseek' 'deepseek-flash' 's2' 1.0 -Scorer 'secret-scorer')
)
$unsafeBench = Get-OrchWorkerAutoBenchmark -Root $unsafeState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'public reason labels never echo arbitrary task or scorer text' `
    ($unsafeBench.state -eq 'qualified' -and $unsafeBench.reason -match 'benchmark-task' -and
     $unsafeBench.reason -match 'other-scorer' -and $unsafeBench.reason -notmatch 'private' -and
     $unsafeBench.reason -notmatch 'secret') $unsafeBench.reason
$notesState = New-EvidenceState 'notes' @($reviewTask) @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.7 -Notes 'C:\private\prompt.txt raw credential'),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.7 -Notes 'C:\private\prompt.txt raw credential'),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 1.0 -Notes 'C:\private\prompt.txt raw credential'),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 1.0 -Notes 'C:\private\prompt.txt raw credential')
)
$notesBench = Get-OrchWorkerAutoBenchmark -Root $notesState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'notes, paths, prompts and credentials never enter the public reason' `
    ($notesBench.state -eq 'qualified' -and $notesBench.reason -notmatch 'private' -and
     $notesBench.reason -notmatch 'prompt' -and $notesBench.reason -notmatch 'credential') $notesBench.reason

$dupKeyState = New-EvidenceState 'dup-key' @($reviewTask) @()
$dupBase = New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0
$dupLine = $dupBase -replace '"score":([0-9.]+)', '"score":$1,"\u0073core":0.1'
Write-TestText (Join-Path $dupKeyState 'assignments\trials.jsonl') ($dupLine + "`n")
$dupKeyBench = Get-OrchWorkerAutoBenchmark -Root $dupKeyState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'duplicate and escaped-duplicate JSON keys fail closed to unavailable' ($dupKeyBench.state -eq 'unavailable') $dupKeyBench.reason

$dupAssignState = New-EvidenceState 'dup-assign' @() @()
Write-TestText (Join-Path $dupAssignState 'assignments\assignments.json') ('{"tasks":[{"id":"cal-dup","routingTaskType":"reasoning-review","evidenceKind":"measured","evidenceKind":"not-run"}]}' + "`n")
$dupAssignBench = Get-OrchWorkerAutoBenchmark -Root $dupAssignState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'duplicate-key assignment metadata cannot silently change consent' ($dupAssignBench.state -eq 'unavailable') $dupAssignBench.reason

$consentState = New-EvidenceState 'consent' @($noConsent, $notRun) @(
    (New-TrialRow 'cal-noconsent' 'codex' 'gpt-6.2-astra' 's1' 1.0),
    (New-TrialRow 'cal-noconsent' 'deepseek' 'deepseek-flash' 's1' 0.1),
    (New-TrialRow 'cal-notrun' 'codex' 'gpt-6.2-astra' 's1' 1.0),
    (New-TrialRow 'cal-notrun' 'deepseek' 'deepseek-flash' 's1' 0.1)
)
$consentBench = Get-OrchWorkerAutoBenchmark -Root $consentState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'absent evidenceKind consent is never inferred from task descriptions' ($consentBench.state -eq 'no-consent') $consentBench.reason

$typeState = New-EvidenceState 'type' @($implTask) @(
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's1' 0.9),
    (New-TrialRow 'cal-impl' 'deepseek' 'deepseek-flash' 's1' 0.9)
)
$typeBench = Get-OrchWorkerAutoBenchmark -Root $typeState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'a task calibrated for one bucket is not used for another bucket' ($typeBench.state -eq 'no-consent') $typeBench.reason

$reviewTaskB = [ordered]@{ id='cal-review-b'; routingTaskType='reasoning-review'; evidenceKind='measured'; minScore=0.95 }
$multiBad = New-EvidenceState 'multi-unqualified' @($reviewTask, $reviewTaskB) (@($mainRows) + @(
    (New-TrialRow 'cal-review-b' 'codex' 'gpt-6.2-astra' 's1' 0.80),
    (New-TrialRow 'cal-review-b' 'codex' 'gpt-6.2-astra' 's2' 0.70),
    (New-TrialRow 'cal-review-b' 'deepseek' 'deepseek-flash' 's1' 0.75),
    (New-TrialRow 'cal-review-b' 'deepseek' 'deepseek-flash' 's2' 0.70)))
$multiBadBench = Get-OrchWorkerAutoBenchmark -Root $multiBad -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'an unqualified consented task invalidates another task measured winner' `
    ($multiBadBench.state -eq 'inconclusive' -and [string]::IsNullOrWhiteSpace([string]$multiBadBench.winner) -and
     $multiBadBench.reason -match 'every consented task') $multiBadBench.reason

$multiAgree = New-EvidenceState 'multi-agree' @($reviewTask, $reviewTaskB) (@($mainRows) + @(
    (New-TrialRow 'cal-review-b' 'codex' 'gpt-6.2-astra' 's1' 0.99),
    (New-TrialRow 'cal-review-b' 'codex' 'gpt-6.2-astra' 's2' 0.95),
    (New-TrialRow 'cal-review-b' 'deepseek' 'deepseek-flash' 's1' 0.85),
    (New-TrialRow 'cal-review-b' 'deepseek' 'deepseek-flash' 's2' 0.80)))
$multiAgreeBench = Get-OrchWorkerAutoBenchmark -Root $multiAgree -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'agreeing consented tasks support the common measured winner' `
    ($multiAgreeBench.state -eq 'qualified' -and $multiAgreeBench.winner -eq 'luna' -and
     @($multiAgreeBench.evaluated).Count -eq 2) $multiAgreeBench.reason

$brokenState = New-EvidenceState 'broken' @($reviewTask) @()
Write-TestText (Join-Path $brokenState 'assignments\trials.jsonl') "{`"taskId`":`"cal-review`"`n{truncated`n"
$brokenBench = Get-OrchWorkerAutoBenchmark -Root $brokenState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'a malformed or truncated ledger fails closed to unavailable' ($brokenBench.state -eq 'unavailable') $brokenBench.reason

$hugeState = New-EvidenceState 'oversized' @($reviewTask) @()
Write-TestText (Join-Path $hugeState 'assignments\trials.jsonl') (('x' * 4300000) + "`n")
$hugeBench = Get-OrchWorkerAutoBenchmark -Root $hugeState -TaskType 'reasoning-review' -Candidates $candidates -Order $order -Allowance $allowance -NowUtc $now
Check 'an oversized ledger fails closed to unavailable' ($hugeBench.state -eq 'unavailable') $hugeBench.reason

Check 'evidence evaluation never called a fetch or key helper' ($script:fetchCalls -eq 0 -and $script:keyCalls -eq 0) ''
Write-Host "worker auto evidence: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
