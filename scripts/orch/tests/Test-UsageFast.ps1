# Test-UsageFast.ps1 - fast-reader cases for Test-Usage.ps1. Dot-sourced into its scope so
# Check/New-Case/Get-UsageJson and the state-root guard are shared. All writes stay in <LabRoot>\test-state.

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

function New-FakeUsageTranscript([string] $Stamp) {
    return [ordered]@{
        type = 'assistant'; timestamp = $Stamp; cwd = $labRoot; gitBranch = 'main'
        message = [ordered]@{
            id = 'msg_anchor_real'; type = 'message'; role = 'assistant'
            content = @([ordered]@{
                type = 'tool_result'; tool_use_id = 'toolu_quoted'
                content = @(
                    [ordered]@{ type = 'text'; text = 'a quoted transcript follows' },
                    [ordered]@{ usage = [ordered]@{
                        input_tokens = 999999; cache_creation_input_tokens = 0
                        cache_read_input_tokens = 0; output_tokens = 0
                        output_tokens_details = [ordered]@{ thinking_tokens = 0 }
                    } }
                )
            })
            stop_reason = 'end_turn'
            usage = [ordered]@{
                input_tokens = 100; cache_creation_input_tokens = 10; cache_read_input_tokens = 20
                output_tokens = 5; output_tokens_details = [ordered]@{ thinking_tokens = 2 }
            }
        }
    }
}

function Test-FakeUsageAnchor {
    Write-Host 'anchor: a usage object quoted inside a tool result is not counted'
    $d = New-Case 'anchor'
    $path = Join-Path $d 'claude\A--Zombera-fixture\anchor.jsonl'
    $line = ConvertTo-Json -InputObject (New-FakeUsageTranscript '2026-11-06T10:00:00.000Z') -Compress -Depth 10
    Write-Text $path ($line + "`n")
    $normal = Get-UsageJson $d (Get-UsageVars $d)
    $normalInput = Get-Sum $normal.data.sessions 'input'
    $normalMessages = Get-Sum $normal.data.sessions 'messages'
    # The control must start from zero; a consumed cursor would hide the quoted object.
    Remove-Item -LiteralPath (Join-Path $d 'usage') -Recurse -Force
    $control = Get-UsageJson $d (Get-UsageVars $d @{ ORCH_TEST_USAGE_UNANCHORED = '1' })
    $controlInput = Get-Sum $control.data.sessions 'input'
    $detected = ($normalInput -eq 100 -and $normalMessages -eq 1 -and $controlInput -eq 999999)
    Check 'anchored reader counts only the real usage object' ($normalInput -eq 100 -and $normalMessages -eq 1) "input=$normalInput messages=$normalMessages"
    Check 'must-detect control: unanchored regex counts the quoted 999999 (detected)' $detected "normal=$normalInput control=$controlInput"
    if ($detected) { Write-Host '  must-detect: the anchoring control was detected, so the depth anchor is doing the work' }
}

function Test-SlowParsedFallback {
    Write-Host 'fallback: a usage line without counters goes through ConvertFrom-Json and is counted'
    $d = New-Case 'fallback'
    $path = Join-Path $d 'claude\A--Zombera-fixture\fallback.jsonl'
    $good = New-AssistantLine 'good1' 10 1 2 3 0 (New-Utc)
    $bad = [ordered]@{
        type = 'assistant'; timestamp = (New-Utc); cwd = $labRoot; gitBranch = 'main'
        message = [ordered]@{ id = 'bad1'; usage = [ordered]@{ unexpected_counter = 1 } }
    }
    $null = Write-JsonLines $path @($good, $bad)
    $u = Get-UsageJson $d (Get-UsageVars $d)
    Check 'fallback line is counted and slowParsed reports it' `
        ($null -ne $u.data -and [long]$u.data.slowParsed -ge 1 -and (Get-Sum $u.data.sessions 'messages') -eq 2 -and (Get-Sum $u.data.sessions 'input') -eq 10) `
        "slow=$($u.data.slowParsed) messages=$(Get-Sum $u.data.sessions 'messages') input=$(Get-Sum $u.data.sessions 'input')"
}

function Write-ForkTranscripts([string] $CaseRoot) {
    $stamp = '2026-11-04T10:00:00.000Z'
    $first = Join-Path $CaseRoot 'claude\A--Zombera-fixture\01-first.jsonl'
    $second = Join-Path $CaseRoot 'claude\A--Zombera-fixture\02-second.jsonl'
    $a1 = New-AssistantLine 'A' 10 1 2 3 0 $stamp
    $a2 = New-AssistantLine 'B' 20 2 4 6 1 $stamp
    $a3 = New-AssistantLine 'C' 30 3 6 9 2 $stamp
    $a4 = New-AssistantLine 'D' 40 4 8 12 3 $stamp
    $a5 = New-AssistantLine 'E' 50 5 10 15 4 $stamp
    $a6 = New-AssistantLine 'F' 60 6 12 18 5 $stamp
    $null = Write-JsonLines $first @($a1, $a2, $a3, $a4, $a5)
    $null = Write-JsonLines $second @($a3, $a4, $a5, $a6)
    return [pscustomobject]@{ First = $first; Second = $second }
}

function Test-GlobalDedupe {
    Write-Host 'global dedupe: a forked transcript counts shared message ids once'
    $d = New-Case 'dedupe'
    $fx = Write-ForkTranscripts $d
    # The control restores per-file dedupe, so the three shared ids are counted twice.
    $control = Get-UsageJson $d (Get-UsageVars $d @{ ORCH_TEST_USAGE_PER_FILE_DEDUPE = '1' })
    $controlMessages = Get-Sum $control.data.sessions 'messages'
    Check 'must-detect control: per-file dedupe counts 9 messages (detected)' ($controlMessages -eq 9 -and (Get-Sum $control.data.sessions 'input') -eq 330) "control=$controlMessages input=$(Get-Sum $control.data.sessions 'input')"
    if ($controlMessages -eq 9) { Write-Host '  must-detect: the control was detected, so global message-id dedupe is doing the work' }
    Remove-Item -LiteralPath (Join-Path $d 'usage') -Recurse -Force
    $normal = Get-UsageJson $d (Get-UsageVars $d)
    Check 'fork union counts exactly 6 messages once' ((Get-Sum $normal.data.sessions 'messages') -eq 6) ($normal.data.sessions | ConvertTo-Json -Depth 6)
    Check 'hand count: input=210 cacheWrite=21 cacheRead=42 output=63 thinking=15' ((Get-Sum $normal.data.sessions 'input') -eq 210 -and (Get-Sum $normal.data.sessions 'cacheWrite') -eq 21 -and (Get-Sum $normal.data.sessions 'cacheRead') -eq 42 -and (Get-Sum $normal.data.sessions 'output') -eq 63 -and (Get-Sum $normal.data.sessions 'thinking') -eq 15) ($normal.data.sessions | ConvertTo-Json -Depth 6)
    $firstSession = @($normal.data.sessions | Where-Object { [string]$_.id -eq '01-first' })
    $secondSession = @($normal.data.sessions | Where-Object { [string]$_.id -eq '02-second' })
    Check 'shared messages stay under the first transcript' ($firstSession.Count -eq 1 -and $secondSession.Count -eq 1 -and [long]$firstSession[0].messages -eq 5 -and [long]$secondSession[0].messages -eq 1) ($normal.data.sessions | ConvertTo-Json -Depth 6)
    $cursor = Get-Cursor $d
    $seen = @($cursor.seen)
    Check 'cursor keeps one compact 32-char hash per message id' ($seen.Count -eq 6 -and ([string]$seen[0]).Length -eq 32) "seen=$($seen -join ',')"
    $line = ConvertTo-Json -InputObject (New-AssistantLine 'A' 999 999 999 999 999 (New-Utc)) -Compress -Depth 8
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($line + "`n")
    Add-Text $fx.Second ($line + "`n")
    $after = Get-UsageJson $d (Get-UsageVars $d)
    Check 'appended duplicate id from the first transcript is not counted after refresh' ((Get-Sum $after.data.sessions 'messages') -eq 6 -and (Get-Sum $after.data.sessions 'input') -eq 210) ($after.data.sessions | ConvertTo-Json -Depth 6)
    Check 'the refresh did read the appended duplicate line' ([long]$after.data.bytesRead -eq $bytes.Length) "bytesRead=$($after.data.bytesRead) expected=$($bytes.Length)"
}

function Write-OrchUsageOldReader([string] $Root, [string] $ReaderDir) {
    $null = New-Item -ItemType Directory -Path $ReaderDir -Force
    # Pin the timing baseline to the reader before the t9c split. Using HEAD would
    # compare the new reader with itself once the split is committed.
    $baseline = '3b49ff8'
    foreach ($name in @('OrchUsageRead.ps1', 'OrchUsageReadSources.ps1')) {
        $text = & git -C $labRoot show ($baseline + ':scripts/orch/' + $name)
        if ($LASTEXITCODE -ne 0) { throw "git show failed for $name" }
        $body = (@($text) -join "`n")
        # Point the baseline reader's test-state guard at this run's test-state, whatever
        # lab it names; the reading logic itself is untouched.
        $guardPattern = '(?i)[A-Z]:\\[^''"\r\n]*?\\test-state'
        $guardPaths = @([regex]::Matches($body, $guardPattern) | ForEach-Object { $_.Value } | Select-Object -Unique)
        foreach ($guardPath in $guardPaths) {
            $body = $body.Replace($guardPath, $testState.TrimEnd('\'))
        }
        Write-Text (Join-Path $ReaderDir $name) ($body + "`n")
    }
    $harness = Join-Path $Root 'run-old-reader.ps1'
    $body = @'
param([string] $ReaderDir, [string] $StateRoot, [string] $LabRoot)
$ErrorActionPreference = 'Stop'
. (Join-Path $LabRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $LabRoot 'scripts\orch\OrchResults.ps1')
. (Join-Path $ReaderDir 'OrchUsageRead.ps1')
. (Join-Path $ReaderDir 'OrchUsageReadSources.ps1')
$totals = Update-OrchUsage -Root $StateRoot
[Console]::Out.WriteLine((ConvertTo-Json -InputObject $totals -Depth 12 -Compress))
'@
    Write-Text $harness $body
    return $harness
}

function Test-RealReaderTiming {
    Write-Host 'timing: old reader vs new reader on one test-state transcript'
    $d = New-Case 'timing'
    $real = ([string]$env:ORCH_TEST_USAGE_REAL_TIMING -eq '1')
    $source = $null
    if ($real) {
        $sourceRoot = 'C:\Users\codyc\.claude\projects\A--Zombera'
        $source = Get-ChildItem -LiteralPath $sourceRoot -File -Filter '*.jsonl' -ErrorAction SilentlyContinue |
            Where-Object { $_.Length -ge (50 * 1024 * 1024) -and $_.Length -le (150 * 1024 * 1024) } |
            Sort-Object Length | Select-Object -First 1
    }
    if ($null -eq $source) {
        # Default is fixture-only: a generated valid transcript under this suite's test-state.
        # A real 50-150 MB transcript is read only when ORCH_TEST_USAGE_REAL_TIMING=1.
        $sourceDir = Assert-TestPath (Join-Path $d 'timing-source')
        $null = New-Item -ItemType Directory -Path $sourceDir -Force
        $sourcePath = Join-Path $sourceDir 'synthetic.jsonl'
        $sb = New-Object Text.StringBuilder
        $stamp = '2026-11-04T10:00:00.000Z'
        for ($i = 1; $i -le 20000; $i++) {
            [void]$sb.Append('{"type":"assistant","timestamp":"' + $stamp + '","cwd":"A:\\ZomberaTemp\\orch-lab-merge","gitBranch":"main","message":{"id":"synth-' + $i + '","role":"assistant","content":[],"usage":{"input_tokens":1,"cache_creation_input_tokens":0,"cache_read_input_tokens":0,"output_tokens":1,"output_tokens_details":{"thinking_tokens":0}}}}')
            [void]$sb.Append("`n")
        }
        [IO.File]::WriteAllText($sourcePath, $sb.ToString(), (New-Object Text.UTF8Encoding($false)))
        $source = Get-Item -LiteralPath $sourcePath
    }
    Check 'timing transcript is under test-state unless ORCH_TEST_USAGE_REAL_TIMING=1' ($null -ne $source -and ($real -or ([IO.Path]::GetFullPath($source.FullName)).StartsWith($testState, [StringComparison]::OrdinalIgnoreCase))) "source=$($source.FullName)"
    if ($null -eq $source) { return }
    $oldRoot = Assert-TestPath (Join-Path $d 'old')
    $newRoot = Assert-TestPath (Join-Path $d 'new')
    foreach ($root in @($oldRoot, $newRoot)) {
        $fx = Join-Path $root 'claude\A--Zombera-fixture'
        $null = New-Item -ItemType Directory -Path $fx -Force
        [IO.File]::Copy($source.FullName, (Join-Path $fx $source.Name), $true)
    }
    $readerDir = Assert-TestPath (Join-Path $d 'old-reader')
    $harness = Assert-TestPath (Write-OrchUsageOldReader $d $readerDir)
    $budget = '204800'
    $oldVars = @{
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $oldRoot 'claude\A--Zombera-fixture')
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $oldRoot 'bridge')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $oldRoot 'last-job.txt')
        ORCH_TEST_USAGE_BUDGET_KB = $budget
    }
    $newVars = @{
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $newRoot 'claude\A--Zombera-fixture')
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $newRoot 'bridge')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $newRoot 'last-job.txt')
        ORCH_TEST_USAGE_BUDGET_KB = $budget
    }
    $oldClock = [Diagnostics.Stopwatch]::StartNew()
    $oldRun = Invoke-Host @($harness, $readerDir, $oldRoot, $labRoot) $oldVars 900
    $oldClock.Stop()
    $oldSecs = [math]::Round($oldClock.Elapsed.TotalSeconds, 3)
    $oldData = $null
    try { $oldData = ConvertFrom-Json -InputObject $oldRun.out -ErrorAction Stop } catch { }
    $newClock = [Diagnostics.Stopwatch]::StartNew()
    $newRun = Invoke-OrchCli $newRoot @('usage', '-Json') $newVars 900
    $newClock.Stop()
    $newData = $null
    try { $newData = ConvertFrom-Json -InputObject $newRun.out -ErrorAction Stop } catch { }
    Check 'old reader produced totals' ($oldRun.exit -eq 0 -and $null -ne $oldData) "exit=$($oldRun.exit) $($oldRun.err)"
    Check 'new reader reports secsRead and mbRead' ($newRun.exit -eq 0 -and $null -ne $newData -and $null -ne $newData.secsRead -and [double]$newData.mbRead -gt 0) "exit=$($newRun.exit) $($newRun.err)"
    if ($null -eq $oldData -or $null -eq $newData) { return }
    $o = @($oldData.sessions)[0]
    $n = @($newData.sessions)[0]
    $same = ($null -ne $o -and $null -ne $n -and [string]$o.id -eq [string]$n.id)
    foreach ($name in @('messages', 'input', 'cacheWrite', 'cacheRead', 'output', 'thinking', 'total')) {
        if ([long]$o.$name -ne [long]$n.$name) { $same = $false }
    }
    $newSecs = [double]$newData.secsRead
    $newMb = [double]$newData.mbRead
    Check "old and new totals are identical for $($source.Name)" $same "old=$($o | ConvertTo-Json -Compress) new=$($n | ConvertTo-Json -Compress)"
    $speed = $oldSecs / [Math]::Max($newSecs, 0.001)
    Write-Host ("  timing: old={0:N3}s new={1:N3}s over {2:N1} MB, speedup={3:N1}x" -f $oldSecs, $newSecs, $newMb, $speed)
}
