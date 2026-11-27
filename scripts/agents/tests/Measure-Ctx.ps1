# Measure-Ctx.ps1 - reproducible replay of the five historical dsh NDJSON logs.
# Reads ONLY tool_call/tool_result metadata from events.ndjson. It never reads
# stderr.txt or private analysis, never re-runs a recorded command, and makes no
# model/provider calls. Eligible pwsh results (>2048 bytes) are fed through the
# ACTUAL candidate Get-CtxView formatter; every other payload is unchanged.
# Writes a unique test-state folder and a sanitized aggregate JSON. No cleanup.
[CmdletBinding()]
param(
    [string] $LabRoot = '',
    [string] $StateRoot = '',
    [string] $OutputJson = '',
    [string] $TestLog = '',
    [int] $TestExitCode = -1
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($LabRoot)) {
    $LabRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
}
$LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $LabRoot 'test-state') ('measure-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = [IO.Path]::GetFullPath($StateRoot)
if (-not $StateRoot.StartsWith($LabRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "refusing a measurement root outside the lab: $StateRoot"
}
$null = New-Item -ItemType Directory -Path $StateRoot -Force
if ([string]::IsNullOrWhiteSpace($OutputJson)) { $OutputJson = Join-Path $LabRoot 'MEASURE-CONTEXT.json' }
$OutputJson = [IO.Path]::GetFullPath($OutputJson)

$engine = Join-Path $LabRoot 'scripts\agents\ctx\Invoke-Ctx.ps1'
$promptHelper = Join-Path $LabRoot 'scripts\agents\ctx\CtxPrompt.ps1'
$policyPath = Join-Path $LabRoot 'scripts\agents\prompts\ctx.md'
. $engine
. $promptHelper

$runs = [ordered]@{
    t24a = 'A:\ZomberaTemp\orch-lab-t24a\artifacts\agent-bridge\20261106-233356-44416\events.ndjson'
    t24d = 'A:\ZomberaTemp\orch-lab-t24d\artifacts\agent-bridge\20261106-233356-10252\events.ndjson'
    t24e = 'A:\ZomberaTemp\orch-lab-t24e\artifacts\agent-bridge\20261106-233357-42812\events.ndjson'
    t24f = 'A:\ZomberaTemp\orch-lab-t24f\artifacts\agent-bridge\20261106-233355-32676\events.ndjson'
    t24h = 'A:\ZomberaTemp\orch-lab-t24h\artifacts\agent-bridge\20261106-233355-72792\events.ndjson'
}
foreach ($label in $runs.Keys) {
    if (-not [IO.File]::Exists($runs[$label])) { throw "missing source log: $($runs[$label])" }
}

$utf8 = New-Object System.Text.UTF8Encoding($false)
$scratch = Join-Path $StateRoot 'scratch-result.txt'
$empty = Join-Path $StateRoot 'empty-stderr.txt'
[IO.File]::WriteAllText($empty, '', $utf8)
$sha = [Security.Cryptography.SHA256]::Create()
function Get-TextHash([string] $Text) {
    return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text))) -replace '-', '').ToLowerInvariant()
}
function Get-FileHashSafe([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return '' }
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Test-CtxOriginalMatterLine {
    param([string] $Line)
    if ($Line -match '(?i)\bFAIL\b') { return $true }
    if ($Line -match '(?i)\b(error|exception|fatal)\b') { return $true }
    if ($Line -match '(?i)\bwarnings?\b') { return $true }
    if ($Line -match '(?i)Traceback|error\s+CS\d+') { return $true }
    return $false
}
$allResults = New-Object System.Collections.Generic.List[object]
$callIndex = @{}
$duplicateCalls = New-Object System.Collections.Generic.List[object]
$usageTotals = [ordered]@{ InputTokens = [long]0; OutputTokens = [long]0; CacheReadTokens = [long]0; CacheWriteTokens = [long]0; TotalTokens = [long]0; Steps = 0 }
$sourceStats = [ordered]@{}
foreach ($label in $runs.Keys) {
    $path = $runs[$label]
    $sourceStats[$label] = [pscustomobject]@{
        Path = $path; Bytes = (New-Object IO.FileInfo($path)).Length; Sha256 = (Get-FileHashSafe $path)
        Lines = 0; Calls = 0; Results = 0
        UsageSteps = 0; UsageInputTokens = [long]0; UsageOutputTokens = [long]0
        UsageCacheReadTokens = [long]0; UsageCacheWriteTokens = [long]0; UsageTotalTokens = [long]0
    }
    foreach ($line in [IO.File]::ReadLines($path)) {
        $sourceStats[$label].Lines++
        if ($line -match '"type"\s*:\s*"status"' -and $line -match '"usage"') {
            $status = $null
            try { $status = $line | ConvertFrom-Json } catch { continue }
            if ($null -ne $status.usage) {
                $u = $status.usage
                $sourceStats[$label].UsageSteps++
                $sourceStats[$label].UsageInputTokens += [long]$u.inputTokens
                $sourceStats[$label].UsageOutputTokens += [long]$u.outputTokens
                $sourceStats[$label].UsageCacheReadTokens += [long]$u.cacheReadTokens
                $sourceStats[$label].UsageCacheWriteTokens += [long]$u.cacheWriteTokens
                $sourceStats[$label].UsageTotalTokens += [long]$u.totalTokens
                $usageTotals.InputTokens += [long]$u.inputTokens
                $usageTotals.OutputTokens += [long]$u.outputTokens
                $usageTotals.CacheReadTokens += [long]$u.cacheReadTokens
                $usageTotals.CacheWriteTokens += [long]$u.cacheWriteTokens
                $usageTotals.TotalTokens += [long]$u.totalTokens
                $usageTotals.Steps++
            }
            continue
        }
        if ($line -notmatch '"type"\s*:\s*"(tool_call|tool_result)"') { continue }
        $o = $null
        try { $o = $line | ConvertFrom-Json } catch { continue }
        if ($o.type -eq 'tool_call') {
            $sourceStats[$label].Calls++
            $cid = [string]$o.callId
            if ($callIndex.ContainsKey($cid)) { $duplicateCalls.Add([pscustomobject]@{ Run = $label; CallIdHash = (Get-TextHash $cid).Substring(0, 12) }) }
            $cmd = ''
            if ($null -ne $o.input -and $null -ne $o.input.PSObject.Properties['command']) { $cmd = [string]$o.input.command }
            $callIndex[$cid] = [pscustomobject]@{ Run = $label; Tool = [string]$o.tool; Command = $cmd }
        }
        elseif ($o.type -eq 'tool_result') {
            $sourceStats[$label].Results++
            $text = [string]$o.result
            $allResults.Add([pscustomobject]@{
                Run = $label; CallId = [string]$o.callId; Status = [string]$o.status
                Text = $text; Bytes = [Text.Encoding]::UTF8.GetByteCount($text)
            })
        }
    }
}

$toolStats = @{}
$perRun = [ordered]@{}
foreach ($label in $runs.Keys) {
    $perRun[$label] = [pscustomobject]@{
        Run = $label; Results = 0; Before = [long]0; After = [long]0
        Eligible = 0; EligibleBefore = [long]0; EligibleAfter = [long]0
        PwshBytes = [long]0; PwshCount = 0
    }
}
$orphans = New-Object System.Collections.Generic.List[object]
$missing = New-Object System.Collections.Generic.List[object]
$topRows = New-Object System.Collections.Generic.List[object]
$matterCases = New-Object System.Collections.Generic.List[object]
$candidateMatterCases = New-Object System.Collections.Generic.List[object]
$totalBefore = [long]0
$totalAfter = [long]0
$eligibleBefore = [long]0
$eligibleAfter = [long]0
$eligibleCount = 0
$matterChecked = 0
$matterPreserved = 0
$matterRepresented = 0
$candidateMatterChecked = 0
$candidateMatterPreserved = 0
$candidateMatterRepresented = 0
$exitCases = 0
$exitPreserved = 0
$pwshResults = 0
$seenCallIds = @{}
foreach ($r in $allResults) { $seenCallIds[$r.CallId] = $true }

foreach ($r in $allResults) {
    $call = $callIndex[$r.CallId]
    if ($null -eq $call) {
        $orphans.Add([pscustomobject]@{ Run = $r.Run; CallIdHash = (Get-TextHash $r.CallId).Substring(0, 12); Bytes = $r.Bytes })
        $perRun[$r.Run].Results++
        $perRun[$r.Run].Before += $r.Bytes
        $perRun[$r.Run].After += $r.Bytes
        $totalBefore += $r.Bytes
        $totalAfter += $r.Bytes
        continue
    }
    $tool = $call.Tool
    if (-not $toolStats.ContainsKey($tool)) { $toolStats[$tool] = [pscustomobject]@{ Tool = $tool; Count = 0; Bytes = [long]0 } }
    $toolStats[$tool].Count++
    $toolStats[$tool].Bytes += $r.Bytes
    $perRun[$r.Run].Results++
    $perRun[$r.Run].Before += $r.Bytes
    $totalBefore += $r.Bytes
    if ($tool -eq 'pwsh') {
        $pwshResults++
        $perRun[$r.Run].PwshCount++
        $perRun[$r.Run].PwshBytes += $r.Bytes
        $exit = 0
        if ($r.Status -eq 'error') { $exit = 1 }
        [IO.File]::WriteAllText($scratch, $r.Text, $utf8)
        $view = Get-CtxView -StdoutPath $scratch -StderrPath $empty -Id 'replay' -Command $call.Command -ExitCode $exit -Max 40
        $preserved = $true
        if ($view.Mode -ne 'raw') {
            $seen = @{}
            $lineNo = 0
            $reader = New-Object System.IO.StreamReader($scratch, $utf8, $false)
            try {
                while ($null -ne ($line = $reader.ReadLine())) {
                    $lineNo++
                    if (-not (Test-CtxOriginalMatterLine $line)) { continue }
                    $key = $line.Trim()
                    if ($seen.ContainsKey($key)) { continue }
                    $seen[$key] = $true
                    $matterChecked++
                    $ok = ([string]$view.UnsafeText).Contains($key)
                    $represented = $ok -or ((([string]$view.UnsafeText) -match 'line clipped|display line\(s\) omitted') -and (([string]$view.UnsafeText).Contains('ctx show')))
                    if ($ok) { $matterPreserved++ }
                    if ($represented) { $matterRepresented++ } else { $preserved = $false }
                    $matterCases.Add([pscustomobject]@{
                        Run = $r.Run; CallIdHash = (Get-TextHash $r.CallId).Substring(0, 12)
                        LineNumber = $lineNo; LineSha256 = (Get-TextHash $key).Substring(0, 16)
                        Preserved = $ok; Represented = $represented; Mode = $view.Mode; Before = $r.Bytes
                    })
                }
            }
            finally { $reader.Dispose() }
            $seenCandidate = @{}
            $lineNo = 0
            $reader = New-Object System.IO.StreamReader($scratch, $utf8, $false)
            try {
                while ($null -ne ($line = $reader.ReadLine())) {
                    $lineNo++
                    if (-not (Test-CtxMatterLine $line)) { continue }
                    $key = $line.Trim()
                    if ($seenCandidate.ContainsKey($key)) { continue }
                    $seenCandidate[$key] = $true
                    $candidateMatterChecked++
                    $ok = ([string]$view.UnsafeText).Contains($key)
                    $represented = $ok -or ((([string]$view.UnsafeText) -match 'line clipped|display line\(s\) omitted') -and (([string]$view.UnsafeText).Contains('ctx show')))
                    if ($ok) { $candidateMatterPreserved++ }
                    if ($represented) { $candidateMatterRepresented++ }
                    $candidateMatterCases.Add([pscustomobject]@{
                        Run = $r.Run; CallIdHash = (Get-TextHash $r.CallId).Substring(0, 12)
                        LineNumber = $lineNo; LineSha256 = (Get-TextHash $key).Substring(0, 16)
                        Preserved = $ok; Represented = $represented; Mode = $view.Mode; Before = $r.Bytes
                    })
                }
            }
            finally { $reader.Dispose() }
        }
        else {
            $seen = @{}
            $reader = New-Object System.IO.StreamReader($scratch, $utf8, $false)
            try {
                while ($null -ne ($line = $reader.ReadLine())) {
                    if (-not (Test-CtxOriginalMatterLine $line)) { continue }
                    $key = $line.Trim()
                    if ($seen.ContainsKey($key)) { continue }
                    $seen[$key] = $true
                    $matterChecked++
                    $matterPreserved++
                    $matterRepresented++
                }
            }
            finally { $reader.Dispose() }
            $seenCandidate = @{}
            $lineNo = 0
            $reader = New-Object System.IO.StreamReader($scratch, $utf8, $false)
            try {
                while ($null -ne ($line = $reader.ReadLine())) {
                    $lineNo++
                    if (-not (Test-CtxMatterLine $line)) { continue }
                    $key = $line.Trim()
                    if ($seenCandidate.ContainsKey($key)) { continue }
                    $seenCandidate[$key] = $true
                    $candidateMatterChecked++
                    $candidateMatterPreserved++
                    $candidateMatterRepresented++
                    $candidateMatterCases.Add([pscustomobject]@{
                        Run = $r.Run; CallIdHash = (Get-TextHash $r.CallId).Substring(0, 12)
                        LineNumber = $lineNo; LineSha256 = (Get-TextHash $key).Substring(0, 16)
                        Preserved = $true; Represented = $true; Mode = $view.Mode; Before = $r.Bytes
                    })
                }
            }
            finally { $reader.Dispose() }
        }
        if ($exit -ne 0) {
            $exitCases++
            if (([string]$view.UnsafeText).Contains('exit code: ' + $exit) -or $view.Mode -eq 'raw') { $exitPreserved++ }
        }
        if ($r.Bytes -gt 2048) {
            $eligibleCount++
            $eligibleBefore += $r.Bytes
            $eligibleAfter += [long]$view.Bytes
            $perRun[$r.Run].Eligible++
            $perRun[$r.Run].EligibleBefore += $r.Bytes
            $perRun[$r.Run].EligibleAfter += [long]$view.Bytes
            $topRows.Add([pscustomobject]@{
                Run = $r.Run; CallIdHash = (Get-TextHash $r.CallId).Substring(0, 12)
                Before = $r.Bytes; After = [long]$view.Bytes; Saved = $r.Bytes - [long]$view.Bytes
                Status = $r.Status; CommandSha256 = Get-TextHash $call.Command
            })
            $totalAfter += [long]$view.Bytes
            $perRun[$r.Run].After += [long]$view.Bytes
        }
        else {
            $totalAfter += $r.Bytes
            $perRun[$r.Run].After += $r.Bytes
        }
    }
    else {
        $totalAfter += $r.Bytes
        $perRun[$r.Run].After += $r.Bytes
    }
}

foreach ($cid in $callIndex.Keys) {
    if (-not $seenCallIds.ContainsKey($cid)) {
        $c = $callIndex[$cid]
        $missing.Add([pscustomobject]@{ Run = $c.Run; Tool = $c.Tool; CallIdHash = (Get-TextHash $cid).Substring(0, 12) })
    }
}

$toolRows = @()
foreach ($t in @($toolStats.Values | Sort-Object Bytes -Descending)) {
    $share = 0.0
    if ($totalBefore -gt 0) { $share = [Math]::Round((100.0 * $t.Bytes / $totalBefore), 2) }
    $toolRows += [pscustomobject]@{ Tool = $t.Tool; Count = $t.Count; Bytes = $t.Bytes; SharePct = $share }
}
$perRunRows = @()
foreach ($label in $runs.Keys) { $perRunRows += $perRun[$label] }
$top20 = @($topRows | Sort-Object Before -Descending | Select-Object -First 20)

$promptBase = 'x'
$promptGuided = Add-CtxPromptGuidance -Text $promptBase -AgentsRoot (Join-Path $LabRoot 'scripts\agents')
$promptOverhead = [Text.Encoding]::UTF8.GetByteCount($promptGuided) - [Text.Encoding]::UTF8.GetByteCount($promptBase)
$fiveRunOverhead = 5 * $promptOverhead
$savedWhole = $totalBefore - $totalAfter
$savedEligible = $eligibleBefore - $eligibleAfter
$netWhole = $savedWhole - $fiveRunOverhead
$netEligible = $savedEligible - $fiveRunOverhead

$truncation = [ordered]@{}
$atLimit = 0
$overLimit = 0
$midLine = 0
$maxBytes = 0
foreach ($label in $runs.Keys) {
    $rows = @($allResults | Where-Object { $_.Run -eq $label })
    $at = 0; $over = 0; $mid = 0; $max = 0
    foreach ($r in $rows) {
        if ($r.Bytes -gt $max) { $max = $r.Bytes }
        if ($r.Bytes -eq 8192) { $at++; $atLimit++ }
        if ($r.Bytes -gt 8192) { $over++; $overLimit++ }
        if ($r.Bytes -gt 8192 -and $r.Text.Length -gt 0 -and -not $r.Text.EndsWith("`n")) { $mid++; $midLine++ }
        elseif ($r.Bytes -eq 8192 -and $r.Text.Length -gt 0 -and -not $r.Text.EndsWith("`n")) { $mid++; $midLine++ }
    }
    if ($max -gt $maxBytes) { $maxBytes = $max }
    $truncation[$label] = [pscustomobject]@{ MaxBytes = $max; At8192 = $at; Over8192 = $over; MidLine = $mid }
}

$testEvidence = $null
if (-not [string]::IsNullOrWhiteSpace($TestLog) -and [IO.File]::Exists($TestLog)) {
    $summary = ''
    foreach ($line in [IO.File]::ReadLines($TestLog)) { if ($line -match '^ctx: \d+ passed, \d+ failed, \d+ must-detects') { $summary = $line } }
    $testEvidence = [pscustomobject]@{
        LogPath = [IO.Path]::GetFullPath($TestLog); LogSha256 = (Get-FileHashSafe $TestLog)
        Summary = $summary; ExitCode = $TestExitCode
    }
}

$candidateFiles = @(
    'scripts\agents\ctx\Invoke-Ctx.ps1',
    'scripts\agents\ctx\CtxCore.ps1',
    'scripts\agents\ctx\CtxView.ps1',
    'scripts\agents\ctx\CtxPrompt.ps1',
    'scripts\agents\ctx\ctx.cmd',
    'scripts\agents\prompts\ctx.md',
    'scripts\agents\tests\Test-Ctx.ps1',
    'scripts\agents\tests\Test-CtxRedactionBoundary.ps1',
    'scripts\agents\tests\Measure-Ctx.ps1'
)
$fingerprints = @()
foreach ($rel in $candidateFiles) {
    $p = Join-Path $LabRoot $rel
    $fingerprints += [pscustomobject]@{ Path = $rel; Bytes = (Get-Item -LiteralPath $p).Length; Sha256 = (Get-FileHashSafe $p) }
}
$usagePerRun = @()
foreach ($label in $runs.Keys) {
    $s = $sourceStats[$label]
    $usagePerRun += [pscustomobject]@{
        Run = $label; Steps = $s.UsageSteps; InputTokens = $s.UsageInputTokens
        OutputTokens = $s.UsageOutputTokens; CacheReadTokens = $s.UsageCacheReadTokens
        CacheWriteTokens = $s.UsageCacheWriteTokens; TotalTokens = $s.UsageTotalTokens
    }
}

$sourceMatches = ($allResults.Count -eq 853 -and $totalBefore -eq 1318985)
$result = [pscustomobject]@{
    schema = 'ctx-measure/v2'
    generatedUtc = (Get-Date).ToUniversalTime().ToString('o')
    labRoot = $LabRoot
    stateRoot = $StateRoot
    actualModelTokenSavingsMeasured = $false
    inferenceCalls = 0
    reimbursementClaims = 'none; no paid benchmark, no provider call, no billing measurement'
    estimatePolicy = 'bytes/4 values are ESTIMATES only; they are not billed tokens or model tokens'
    sourceIntegrity = [pscustomobject]@{
        ExpectedResults = 853; ActualResults = $allResults.Count
        ExpectedBytes = 1318985; ActualBytes = $totalBefore
        MatchesOriginalMeasure = $sourceMatches
    }
    sourceLogs = $sourceStats
    corpus = [pscustomobject]@{
        Results = $allResults.Count; BeforeBytes = $totalBefore; AfterBytes = $totalAfter
        SavedBytes = $savedWhole; SavedPct = [Math]::Round((100.0 * $savedWhole / $totalBefore), 2)
        UnchangedNonEligibleBytes = ($totalBefore - $eligibleBefore)
        EligibleCount = $eligibleCount; EligibleBeforeBytes = $eligibleBefore
        EligibleAfterBytes = $eligibleAfter; EligibleSavedBytes = $savedEligible
        EligibleSavedPct = [Math]::Round((100.0 * $savedEligible / $eligibleBefore), 2)
    }
    originalLabSubset = [pscustomobject]@{
        Note = 'Old T28a replay was a 43-result SUBSET, not the full corpus'
        Count = 43; BeforeBytes = 197658; AfterBytes = 90092; SavedPct = 54.4
    }
    perRun = $perRunRows
    perTool = $toolRows
    top20Eligible = $top20
    matter = [pscustomobject]@{
        OriginalPredicateChecked = $matterChecked; OriginalPredicatePreserved = $matterPreserved
        OriginalPredicateRepresented = $matterRepresented
        OriginalPredicateDropped = $matterChecked - $matterRepresented
        CandidatePredicateChecked = $candidateMatterChecked; CandidatePredicatePreserved = $candidateMatterPreserved
        CandidatePredicateRepresented = $candidateMatterRepresented
        CandidatePredicateDropped = $candidateMatterChecked - $candidateMatterRepresented
        Cases = $matterCases.ToArray()
        CandidateCases = $candidateMatterCases.ToArray()
    }
    exit = [pscustomobject]@{
        ShellErrorResults = $exitCases; ShellExitPreserved = $exitPreserved
        ShellExitDropped = $exitCases - $exitPreserved
    }
    joins = [pscustomobject]@{
        MissingCalls = $missing.ToArray(); OrphanResults = $orphans.ToArray()
        DuplicateCallIds = $duplicateCalls.ToArray()
        MissingCount = $missing.Count; OrphanCount = $orphans.Count; DuplicateCount = $duplicateCalls.Count
    }
    prompt = [pscustomobject]@{
        Helper = 'scripts/agents/ctx/CtxPrompt.ps1'
        Policy = 'scripts/agents/prompts/ctx.md'
        MarkerBegin = '<!-- ctx-guidance:v1:begin -->'
        MarkerEnd = '<!-- ctx-guidance:v1:end -->'
        PolicyBytes = (Get-Item -LiteralPath $policyPath).Length
        PerRunOverheadBytes = $promptOverhead
        Runs = 5
        FiveRunOverheadBytes = $fiveRunOverhead
        NetWholeCorpusBytes = $netWhole
        NetEligibleSubsetBytes = $netEligible
    }
    estimates = [pscustomobject]@{
        Label = 'ESTIMATE bytes/4; not billed tokens'
        CorpusBefore = [Math]::Round($totalBefore / 4)
        CorpusAfter = [Math]::Round($totalAfter / 4)
        EligibleBefore = [Math]::Round($eligibleBefore / 4)
        EligibleAfter = [Math]::Round($eligibleAfter / 4)
        FiveRunPromptOverhead = [Math]::Round($fiveRunOverhead / 4)
        NetWholeCorpus = [Math]::Round($netWhole / 4)
    }
    actualUsageMetadata = [pscustomobject]@{
        Found = ($usageTotals.Steps -gt 0)
        Source = 'status.phase=step_end.usage'
        Note = 'Existing run usage totals only; these are not causal savings and no counterfactual or provider call was measured'
        ExistingRunTotals = [pscustomobject]@{
            Steps = $usageTotals.Steps; InputTokens = $usageTotals.InputTokens
            OutputTokens = $usageTotals.OutputTokens; CacheReadTokens = $usageTotals.CacheReadTokens
            CacheWriteTokens = $usageTotals.CacheWriteTokens; TotalTokens = $usageTotals.TotalTokens
        }
        PerRun = $usagePerRun
    }
    source8KiB = [pscustomobject]@{
        Limit = 8192; AtLimit = $atLimit; OverLimit = $overLimit; MidLine = $midLine; MaxBytes = $maxBytes
        PerRun = $truncation
        ReplayInputTruncated = $true
        Note = 'dsh already capped these historical results at 8192 bytes; replay savings are measured on truncated payloads'
    }
    candidateFingerprints = $fingerprints
    testEvidence = $testEvidence
    knownLimits = @(
        'Replay input is dsh-truncated at 8192 bytes; real full-output savings may differ.',
        'Bytes are measured; bytes/4 token figures are ESTIMATES, not billed/model tokens.',
        'No model/provider call was made; no quality or cost win is claimed.',
        'Redaction is pattern-based for a few known credential shapes, not a general secret detector.',
        'Raw retained streams can contain secrets and are private; this report stores no raw output or raw command.',
        'Reparse checks are best-effort path checks with a small TOCTOU window.',
        'ctx has no timeout or kill path; the operator controls a long-running process.'
    )
}
$json = $result | ConvertTo-Json -Depth 10
[IO.File]::WriteAllText((Join-Path $StateRoot 'measure.json'), $json, $utf8)
[IO.File]::WriteAllText($OutputJson, $json, $utf8)
Write-Host ("results: {0}  bytes before: {1}  after: {2}  saved: {3} ({4:P2})" -f $allResults.Count, $totalBefore, $totalAfter, $savedWhole, ($savedWhole / [double]$totalBefore))
Write-Host ("eligible pwsh >2KiB: {0}  before: {1}  after: {2}  saved: {3} ({4:P2})" -f $eligibleCount, $eligibleBefore, $eligibleAfter, $savedEligible, ($savedEligible / [double]$eligibleBefore))
Write-Host ("prompt overhead/run: {0} bytes x 5 runs = {1}; net whole corpus: {2}" -f $promptOverhead, $fiveRunOverhead, $netWhole)
Write-Host ("original matter predicate: {0} checked, {1} verbatim, {2} represented, {3} dropped; exit cases: {4}, dropped: {5}" -f $matterChecked, $matterPreserved, $matterRepresented, ($matterChecked - $matterRepresented), $exitCases, ($exitCases - $exitPreserved))
Write-Host ("missing calls: {0}  orphan results: {1}  duplicate callIds: {2}" -f $missing.Count, $orphans.Count, $duplicateCalls.Count)
Write-Host ("wrote {0} and {1}" -f (Join-Path $StateRoot 'measure.json'), $OutputJson)
