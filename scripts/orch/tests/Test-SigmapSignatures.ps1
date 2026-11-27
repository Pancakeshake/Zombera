# Test-SigmapSignatures.ps1 - focused rank-order, prompt-hook and process-identity cases.
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')

function Get-OrchPositional($Parsed, [int] $Index, [string] $What) { return [string]$Parsed.Positionals[$Index] }
function Get-OrchOpt($Parsed, [string] $Name) { return [string]$Parsed.Options[$Name] }
function Require-OrchValue([string] $Value, [string] $What) { return $Value }
function New-OrchOutput($Text, $Data) { return [pscustomobject]@{ Text=$Text; Data=$Data } }

function New-SigmapRankFixture {
    param([string] $Dir)
    $path = Join-Path $Dir 'rank-fake.ps1'
    Write-Text $path @'
$query = ''
for ($i = 0; $i -lt $args.Count; $i++) {
    if ($args[$i] -eq '--query' -and $i + 1 -lt $args.Count) { $query = [string]$args[$i + 1]; break }
}
$mode = [string]$env:ORCH_TEST_SIGMAP_MODE
$rows = @()
switch ($mode) {
    'owner' {
        for ($i = 1; $i -le 7; $i++) { $rows += [ordered]@{ rank=$i; file="Assets/Game/AnimationDecoy$i.cs"; score=4.6; sigs=@('class ZombieAnimationController') } }
        $sigs = @('class ZombieController') + @((1..8 | ForEach-Object { "Method$_()" }))
        $rows += [ordered]@{ rank=8; file='Assets/Game/ZombieController.cs'; score=4.6; sigs=$sigs }
        $rows += [ordered]@{ rank=9; file='Assets/Game/ZombieController.Perception.cs'; score=4.6; sigs=@('class ZombieController') }
        $rows += [ordered]@{ rank=10; file='Assets/Game/Other.cs'; score=4.1; sigs=@('class Other') }
    }
    'tiers' {
        $rows = @(
            [ordered]@{ rank=1; file='Assets/Game/High.cs'; score=9; sigs=@('class High') },
            [ordered]@{ rank=2; file='Assets/Game/ZombieController.cs'; score=2; sigs=@('class ZombieController') }
        )
    }
    'noncontiguous' {
        $rows = @(
            [ordered]@{ rank=1; file='Assets/Game/ZombieController.Partial.cs'; score=9; sigs=@('class ZombieController') },
            [ordered]@{ rank=2; file='Assets/Game/ZombieController.cs'; score=2; sigs=@('class ZombieController') },
            [ordered]@{ rank=3; file='Assets/Game/Other.cs'; score=9; sigs=@('class Other') }
        )
    }
    'contiguous' {
        $rows = @(
            [ordered]@{ rank=1; file='Assets/Game/Other.cs'; score=9; sigs=@('class Other') },
            [ordered]@{ rank=2; file='Assets/Game/ZombieController.cs'; score=9; sigs=@('class ZombieController') },
            [ordered]@{ rank=3; file='Assets/Game/Low.cs'; score=2; sigs=@('class Low') }
        )
    }
    'big' {
        $long = 'S' * 800
        for ($i = 1; $i -le 30; $i++) { $rows += [ordered]@{ rank=$i; file="Assets/$long$i.cs"; score=30-$i; sigs=@($long,$long) } }
    }
    default {
        $rows = @(
            [ordered]@{ rank=1; file='Assets/Game/High.cs'; score=9; sigs=@('class High') },
            [ordered]@{ rank=2; file='Assets/Game/Mid.cs'; score=2; sigs=@('class Mid') },
            [ordered]@{ rank=3; file='Assets/Game/Low.cs'; score=9; sigs=@('class Low') }
        )
    }
}
Write-Output (ConvertTo-Json -Compress -Depth 8 ([ordered]@{ query=$query; results=$rows }))
'@
    return $path
}

function Test-SigmapSignatureCases {
    Write-Host 'signature rank: exact names sort only inside contiguous equal-score runs'
    $dir = New-Case 'signature-cases'
    $savedFake = $env:ORCH_TEST_SIGMAP
    $savedMode = $env:ORCH_TEST_SIGMAP_MODE
    $savedRepo = $env:ORCH_TEST_SIGMAP_REPO
    $env:ORCH_TEST_SIGMAP = New-SigmapRankFixture $dir
    $env:ORCH_TEST_SIGMAP_REPO = $StateRoot
    try {
        $env:ORCH_TEST_SIGMAP_MODE = 'owner'
        $owner = Get-SigmapQuery -Question 'ZombieController' -Repo $StateRoot -Top 8
        $block = Format-SigmapContext $owner
        Check 'owner beyond the original top eight is selected inside its tie' ($owner.results[0].file -match 'ZombieController\.cs$' -and $owner.results[0].rank -eq 8)
        Check 'selected owner retains signature count, original rank and tie marker' ($owner.results[0].sigCount -eq 9 -and $block -match 'rank 8.*9 sigs.*exact basename.*same score')
        $one = Get-SigmapQuery -Question 'ZombieController' -Repo $StateRoot -Top 1
        Check 'Top one still reports the original tie' ($one.results.Count -eq 1 -and $one.results[0].rank -eq 8 -and $one.tied -contains 8)

        $env:ORCH_TEST_SIGMAP_MODE = 'tiers'
        $high = Get-SigmapQuery -Question 'ZombieController' -Repo $StateRoot -Top 1
        Check 'a lower score exact name cannot cross a higher score tier' ($high.results.Count -eq 1 -and $high.results[0].rank -eq 1)

        $env:ORCH_TEST_SIGMAP_MODE = 'noncontiguous'
        $split = Get-SigmapQuery -Question 'ZombieController' -Repo $StateRoot -Top 3
        Check 'noncontiguous 9,2,9 score runs stay in upstream order' ((@($split.results | ForEach-Object { $_.rank }) -join ',') -eq '1,2,3') (($split.results | ForEach-Object { "rank=$($_.rank) score=$($_.score) file=$($_.file) match=$($_.nameMatch)" }) -join ';')

        $env:ORCH_TEST_SIGMAP_MODE = 'contiguous'
        $same = Get-SigmapQuery -Question 'ZombieController' -Repo $StateRoot -Top 3
        Check 'contiguous 9,9,2 runs reorder within nine and leave two last' ((@($same.results | ForEach-Object { $_.rank }) -join ',') -eq '2,1,3')

        $env:ORCH_TEST_SIGMAP_MODE = 'default'
        $broad = Get-SigmapQuery -Question 'how does damage resolve' -Repo $StateRoot -Top 3
        Check 'broad multiword query keeps noncontiguous upstream order' ((@($broad.results | ForEach-Object { $_.rank }) -join ',') -eq '1,2,3')

        $env:ORCH_TEST_SIGMAP_MODE = 'owner'
        $cli = Invoke-OrchSigmapCommand ([pscustomobject]@{ Positionals=@('ZombieController'); Options=@{ top='8' } })
        Check 'compact CLI exposes original rank and match reason within cap' ($cli.Text -match 'rank 8.*exact basename' -and $cli.Text.Length -le 2500) $cli.Text
        $env:ORCH_TEST_SIGMAP_MODE = 'big'
        $big = Invoke-OrchSigmapCommand ([pscustomobject]@{ Positionals=@('large'); Options=@{ top='50' } })
        Check 'compact CLI caps long paths and signatures at 2,500 characters' ($big.Text.Length -le 2500)
    }
    finally {
        if ($savedFake) { $env:ORCH_TEST_SIGMAP = $savedFake } else { Remove-Item Env:\ORCH_TEST_SIGMAP -ErrorAction SilentlyContinue }
        if ($savedMode) { $env:ORCH_TEST_SIGMAP_MODE = $savedMode } else { Remove-Item Env:\ORCH_TEST_SIGMAP_MODE -ErrorAction SilentlyContinue }
        if ($savedRepo) { $env:ORCH_TEST_SIGMAP_REPO = $savedRepo } else { Remove-Item Env:\ORCH_TEST_SIGMAP_REPO -ErrorAction SilentlyContinue }
    }
}

function Test-SigmapBriefPreservation {
    Write-Host 'brief: preserve task-file text and pass it unchanged through optional ctx guidance'
    $taskText = "`r`n  original request  `r`n"
    $taskFile = Join-Path (New-Case 'task-file-raw') 'task.md'
    [IO.File]::WriteAllText($taskFile, $taskText, (New-Object Text.UTF8Encoding($false)))
    $guidedTask = Get-DeepSeekBriefText -Task @() -TaskFile $taskFile
    Check 'task-file leading/trailing whitespace survives guidance append exactly once' ($guidedTask.StartsWith($taskText, [StringComparison]::Ordinal) -and ([regex]::Matches($guidedTask, 'ctx-guidance:v1:begin')).Count -eq 1)
    $blank = Join-Path (New-Case 'task-file-blank') 'task.md'
    [IO.File]::WriteAllText($blank, " `r`n `t", (New-Object Text.UTF8Encoding($false)))
    Check 'blank task-file and inline task stay invalid' ([string]::IsNullOrWhiteSpace((Get-DeepSeekBriefText -Task @() -TaskFile $blank)) -and [string]::IsNullOrWhiteSpace((Get-DeepSeekBriefText -Task @() -TaskFile '')))

    $hookRoot = New-Case 'ctx-hook'
    $hookAgents = Join-Path (Join-Path $hookRoot 'scripts') 'agents'
    $hookDir = Join-Path $hookAgents 'ctx'
    $null = New-Item -ItemType Directory -Path $hookDir -Force
    $hookModule = Join-Path $hookAgents 'SigmapContext.ps1'
    Copy-Item -LiteralPath $module -Destination $hookModule
    Write-Text (Join-Path $hookDir 'CtxPrompt.ps1') @'
function Add-CtxPromptGuidance {
    param([string] $Text, [string] $AgentsRoot)
    return ($Text + "`nCTXROOT=" + $AgentsRoot)
}
'@
    $hookTask = Join-Path $hookRoot 'original-task.txt'
    [IO.File]::WriteAllText($hookTask, $taskText, (New-Object Text.UTF8Encoding($false)))
    $driver = Join-Path $hookRoot 'check-hook.ps1'
    Write-Text $driver @'
param([string] $Module, [string] $TaskFile)
. $Module
$text = Get-DeepSeekBriefText -Task @() -TaskFile $TaskFile
Write-Output (ConvertTo-Json -Compress ([ordered]@{ text=$text }))
'@
    $hook = Invoke-Host @($driver, $hookModule, $hookTask)
    $value = $null
    try { $value = ConvertFrom-Json $hook.out } catch { }
    Check 'fake ctx helper gets pinned agents root and keeps original prefix' ($hook.exit -eq 0 -and $value.text.StartsWith($taskText) -and $value.text.EndsWith("`nCTXROOT=" + $hookAgents))
    $lockRoot = New-Case 'ctx-locked-policy'
    $lockAgents = Join-Path (Join-Path $lockRoot 'scripts') 'agents'
    $lockCtx = Join-Path $lockAgents 'ctx'
    $lockPrompts = Join-Path $lockAgents 'prompts'
    $null = New-Item -ItemType Directory -Path $lockCtx,$lockPrompts -Force
    Copy-Item -LiteralPath $module -Destination (Join-Path $lockAgents 'SigmapContext.ps1')
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\agents\ctx\CtxPrompt.ps1') -Destination (Join-Path $lockCtx 'CtxPrompt.ps1')
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\agents\ctx\ctx.cmd') -Destination (Join-Path $lockCtx 'ctx.cmd')
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\agents\prompts\ctx.md') -Destination (Join-Path $lockPrompts 'ctx.md')
    $lockModule = Join-Path $lockAgents 'SigmapContext.ps1'
    $lockDriver = Join-Path $lockRoot 'check-locked-policy.ps1'
    Write-Text $lockDriver @'
param([string] $Module, [string] $TaskFile)
. $Module
$policy = Join-Path (Split-Path $Module -Parent) 'prompts\ctx.md'
$lock = New-Object System.IO.FileStream($policy, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
try { $text = Get-DeepSeekBriefText -Task @() -TaskFile $TaskFile; if ($text -cne [IO.File]::ReadAllText($TaskFile)) { exit 2 } }
finally { $lock.Dispose() }
Write-Output 'original task preserved'
'@
    $locked = Invoke-Host @($lockDriver, $lockModule, $hookTask)
    Check 'unreadable locked policy is a no-op and preserves exact original text' ($locked.exit -eq 0 -and $locked.out -match 'original task preserved') $locked.out
    $deepSeek = [IO.File]::ReadAllText($invokeDeepSeek, [Text.Encoding]::UTF8)
    $codex = [IO.File]::ReadAllText($invokeCodex, [Text.Encoding]::UTF8)
    Check 'DeepSeek and Codex callers both use the shared brief hook' ($deepSeek -match 'Get-DeepSeekBriefText' -and $codex -match 'Get-DeepSeekBriefText')

    $env:ORCH_TEST_SIGMAP_MODE = 'echo'
    $added = Add-SigmapContextToBrief -BriefText $taskText -Question 'where is damage' -RunDir (New-Case 'append-context') -Repo $StateRoot
    Check 'SigMap context appends without trimming the original task' ($added.BriefText.StartsWith($taskText))
}

function Test-SigmapIdentityMismatch {
    Write-Host 'timeout: reject CIM identity mismatches at sub-microsecond tolerance'
    $source = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\agents\SigmapContext.ps1'), [Text.Encoding]::UTF8)
    Check 'started SigMap process handle is explicitly held before identity checks' ($source.IndexOf('$proc.Start()') -lt $source.IndexOf('$proc.Handle') -and $source.IndexOf('$proc.Handle') -lt $source.IndexOf('$proc.StartTime'))
    $dir = New-Case 'identity-mismatch'
    $parentFile = Join-Path $dir 'parent.pid'
    $childFile = Join-Path $dir 'child.pid'
    $env:ORCH_TEST_SIGMAP_MODE = 'sleep-tree'
    $env:ORCH_TEST_SIGMAP_PID = $parentFile
    $env:ORCH_TEST_SIGMAP_CHILD_PID = $childFile
    $oldReader = $script:SigmapProcessIdentityReader
    $script:SigmapProcessIdentityReader = {
        param($ProcessId)
        $start = (Get-Process -Id $ProcessId -ErrorAction Stop).StartTime.ToUniversalTime()
        [pscustomobject]@{ CreationDate=$start.AddMilliseconds(100) }
    }
    $parentId = 0; $childId = 0
    try {
        $r = Invoke-SigmapProcess @('--query', 'identity mismatch', '--json') $StateRoot 2
        Check 'a mismatched creation identity is reported as timeout' ((-not $r.Ok) -and $r.TimedOut)
        for ($i = 0; $i -lt 30 -and -not ([IO.File]::Exists($parentFile) -and [IO.File]::Exists($childFile)); $i++) { Start-Sleep -Milliseconds 100 }
        if ([IO.File]::Exists($parentFile)) { $null = [int]::TryParse(([IO.File]::ReadAllText($parentFile)).Trim(), [ref]$parentId) }
        if ([IO.File]::Exists($childFile)) { $null = [int]::TryParse(([IO.File]::ReadAllText($childFile)).Trim(), [ref]$childId) }
        Check 'identity mismatch leaves the owned fixture tree running' ($parentId -gt 0 -and $childId -gt 0 -and (Get-Process -Id $parentId -ErrorAction SilentlyContinue) -and (Get-Process -Id $childId -ErrorAction SilentlyContinue))
    }
    finally {
        $script:SigmapProcessIdentityReader = $oldReader
        if ($parentId -gt 0) {
            $row = @(Get-CimInstance Win32_Process -Filter "ProcessId = $parentId" -ErrorAction SilentlyContinue | Select-Object -First 1)
            if ($row.Count -gt 0) {
                $created = ConvertTo-OrchProcessTreeTime $row[0].CreationDate
                if ($null -ne $created) { $null = Stop-OrchProcessTree -RootId $parentId -StartedAfter $created }
            }
        }
        Remove-Item Env:\ORCH_TEST_SIGMAP_PID,Env:\ORCH_TEST_SIGMAP_CHILD_PID -ErrorAction SilentlyContinue
    }
    Check 'owned mismatch fixture tree is cleaned up through OrchProcessTree' ($parentId -gt 0 -and -not (Get-Process -Id $parentId -ErrorAction SilentlyContinue) -and ($childId -le 0 -or -not (Get-Process -Id $childId -ErrorAction SilentlyContinue)))
}

function Test-SigmapNativeShimArguments {
    Write-Host 'native shim: quotes, ampersands and Unicode stay argument data'
    $dir = New-Case 'native-shim'
    $package = Join-Path (Join-Path $dir 'node_modules') 'sigmap'
    $null = New-Item -ItemType Directory -Path $package -Force
    $marker = Join-Path $dir 'cmd-was-run.txt'
    $shim = Join-Path $dir 'sigmap.cmd'
    Write-Text $shim ("@echo off`r`necho invoked > `"$marker`"`r`n")
    Write-Text (Join-Path $package 'gen-context.js') @'
const q = process.argv[process.argv.indexOf('--query') + 1];
process.stdout.write(JSON.stringify({results:[{rank:1,file:q,score:1,sigs:[q]}]}));
'@
    $savedFake = $env:ORCH_TEST_SIGMAP
    $savedMode = $env:ORCH_TEST_SIGMAP_MODE
    $env:ORCH_TEST_SIGMAP = $shim
    Remove-Item Env:\ORCH_TEST_SIGMAP_MODE -ErrorAction SilentlyContinue
    try {
        $question = 'native "quoted" & echo PWNED > "' + $marker + '" & café'
        $r = Get-SigmapQuery -Question $question -Repo $StateRoot -Top 1
        Check 'native Node receives quoted, metacharacter and Unicode text unchanged' ($r.ok -and $r.results[0].sigs[0] -ceq $question)
        Check 'the .cmd shim did not run' (-not [IO.File]::Exists($marker))
    } finally {
        if ($savedFake) { $env:ORCH_TEST_SIGMAP = $savedFake } else { Remove-Item Env:\ORCH_TEST_SIGMAP -ErrorAction SilentlyContinue }
        if ($savedMode) { $env:ORCH_TEST_SIGMAP_MODE = $savedMode } else { Remove-Item Env:\ORCH_TEST_SIGMAP_MODE -ErrorAction SilentlyContinue }
    }
}
