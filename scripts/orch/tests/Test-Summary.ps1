# Test-Summary.ps1 - the local summariser: facts, check, store, page, watch and trial.
# Windows PowerShell 5.1 only. The Ollama seam is fake; no real request and no network.
[CmdletBinding()]
param([string] $LabRoot = '')
$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
if ([string]::IsNullOrWhiteSpace($LabRoot)) {
    $LabRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
} else { $LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\') }
$orchDir = Join-Path $LabRoot 'scripts\orch'
$orch = Join-Path $orchDir 'orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$testBase = [IO.Path]::GetFullPath((Join-Path $LabRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('summary-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
. (Join-Path $PSScriptRoot 'SummaryTestFixture.ps1')
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}
function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $script:baseVars.Keys) { $psi.EnvironmentVariables[$k] = [string]$script:baseVars[$k] }
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-OwnTree $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}
function Stop-OwnTree([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}
function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($orch) + $CliArgs + @('-StateRoot', $State)) $Vars
}
function Get-JsonFrom([string] $Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    try { return (ConvertFrom-Json -InputObject $Text -ErrorAction Stop) } catch { return $null }
}
function Sync-SummaryEnv {
    foreach ($n in @('ORCH_TEST_OLLAMA_SEAM', 'ORCH_TEST_SUMMARY_MODE', 'ORCH_TEST_SUMMARY_REPLY', 'ORCH_TEST_SUMMARY_COUNT', 'ORCH_TEST_SUMMARY_BODY', 'ORCH_TEST_CHATS_SESSIONS_ROOT', 'ORCH_TEST_CHATS_PROJECTS_ROOT', 'ORCH_TEST_CHATS_NOTES_ROOT', 'ORCH_TEST_CHATS_BRIDGE_ROOT', 'ORCH_TEST_USAGE_CLAUDE_ROOTS', 'ORCH_TEST_USAGE_BRIDGE_ROOTS', 'ORCH_TEST_USAGE_EDITOR_JOB', 'ORCH_TEST_USAGE_HIDE_NVIDIA_SMI')) {
        $script:baseVars[$n] = [string][Environment]::GetEnvironmentVariable($n)
    }
}
function Set-Mode([string] $Mode, [string] $Reply = '') {
    $env:ORCH_TEST_SUMMARY_MODE = $Mode
    $env:ORCH_TEST_SUMMARY_REPLY = $Reply
    Sync-SummaryEnv
}
function Invoke-BrokenProbe {
    param([string] $Path, [string] $Old, [string] $New, [scriptblock] $Probe, $Arg = $null)
    $text = [IO.File]::ReadAllText($Path)
    $broken = $text.Replace($Old, $New)
    if ($broken -eq $text) { throw "broken copy did not change: $(Split-Path $Path -Leaf)" }
    $dirLiteral = "'" + $orchDir.Replace("'", "''") + "'"
    $broken = $broken.Replace('$PSScriptRoot', $dirLiteral)
    [void](Invoke-Expression $broken)
    $result = & $Probe $Arg
    . $Path
    return $result
}
function Get-SummaryCardHtml([string] $Name, $Summaries) {
    $chat = [ordered]@{
        board = @([ordered]@{ name = $Name; title = $Name; state = 'idle'; carrier = 'claude'; status = ''; waitingOn = ''; lastUtc = '' })
        summaries = $Summaries
    }
    $html = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = $chat }) -IncludeData
    $m = [regex]::Match($html, '(?s)<article class="chat-summary-card" data-chat-summary="' + [regex]::Escape($Name) + '".*?</article>')
    if ($m.Success) { return $m.Value }
    return ''
}
function Get-OutsideFiles([string] $State) {
    $map = @{}
    $sum = [IO.Path]::GetFullPath((Join-Path $State 'artifacts\orch\summaries')).TrimEnd('\') + '\'
    foreach ($f in @(Get-ChildItem -LiteralPath $State -Recurse -File -ErrorAction SilentlyContinue)) {
        if ($f.FullName.StartsWith($sum, [StringComparison]::OrdinalIgnoreCase)) { continue }
        $map[$f.FullName] = ([string]$f.Length + '|' + [string]$f.LastWriteTimeUtc.Ticks)
    }
    return $map
}

$fake = Set-SummaryTestFake (Join-Path $root 'fake-seam.ps1')
$script:baseVars = @{}
Set-Mode 'ok' 'The build failed.'
Sync-SummaryEnv
. (Join-Path $orchDir 'OrchStore.ps1')
. (Join-Path $orchDir 'OrchChats.ps1')
. (Join-Path $orchDir 'OrchChatsText.ps1')
. (Join-Path $orchDir 'OrchHandoff.ps1')
. (Join-Path $orchDir 'OrchOllama.ps1')
. (Join-Path $orchDir 'OrchRouter.ps1')
. (Join-Path $orchDir 'OrchSummaryStore.ps1')
. (Join-Path $orchDir 'OrchSummaryFacts.ps1')
. (Join-Path $orchDir 'OrchSummaryCheck.ps1')
. (Join-Path $orchDir 'OrchSummary.ps1')
. (Join-Path $orchDir 'OrchSummaryWatch.ps1')
. (Join-Path $orchDir 'OrchSummaryTrial.ps1')
. (Join-Path $orchDir 'OrchSummaryCommands.ps1')
. (Join-Path $orchDir 'OrchUsagePageChatHtml.ps1')

$failedFacts = @(
    [pscustomobject]@{ kind = 'status'; text = 'record status: failed'; status = 'failed'; source = 'run:20261105-120000-4100' },
    [pscustomobject]@{ kind = 'run'; text = 'bridge run 20261105-120000-4100: exit 1'; status = 'failed'; source = 'run:20261105-120000-4100' }
)

Write-Host "`n[check-number]"
$real = Test-OrchSummaryGrounded -Summary 'The build failed after 99 attempts.' -Facts $failedFacts -Input ''
$broken = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryCheck.ps1') `
    'if (-not (Test-OrchSummaryTokenInHaystack $hay $num)) { & $add $num ''number not in facts or input'' }' `
    'if ($false) { & $add $num ''number not in facts or input'' }' `
    { param($f) Test-OrchSummaryGrounded -Summary 'The build failed after 99 attempts.' -Facts $f -Input '' } $failedFacts
MustDetect 'broken copy accepts an invented number' ([bool]$broken) "real=$real"
Check 'real check rejects an invented number' (-not [bool]$real)
$g = Get-OrchSummaryGrounding -Summary 'The build failed after 99 attempts.' -Facts $failedFacts -Input ''
Check 'rejected words include the invented number' (@($g.rejected) -contains '99') ($g.rejected -join ',')

Write-Host "`n[check-status]"
$statusFacts = @($failedFacts) + @([pscustomobject]@{ kind = 'run'; text = 'history: a previous build passed'; status = 'done'; source = 'run:older' })
$real = Test-OrchSummaryGrounded -Summary 'The build passed.' -Facts $statusFacts -Input ''
$broken = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryCheck.ps1') `
    'if (-not [string]::IsNullOrWhiteSpace($overall) -and $canonical -ne $overall) {' `
    'if ($false -and $canonical -ne $overall) {' `
    { param($f) Test-OrchSummaryGrounded -Summary 'The build passed.' -Facts $f -Input '' } $statusFacts
MustDetect 'broken copy accepts passed for a failed record' ([bool]$broken)
Check 'real check rejects passed for a failed record' (-not [bool]$real)
$g = Get-OrchSummaryGrounding -Summary 'The build passed.' -Facts $statusFacts -Input ''
Check 'rejected words include passed' (@($g.rejected) -contains 'passed') ($g.rejected -join ',')

Write-Host "`n[check-path-id]"
$summary = 'Fixed C:\Users\someone\private and used local_deadbeef.'
$real = Test-OrchSummaryGrounded -Summary $summary -Facts $failedFacts -Input ''
$brokenPath = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryCheck.ps1') `
    'if (-not (Test-OrchSummaryTokenInHaystack $hay $path)) { & $add $path ''path not in facts or input'' }' `
    'if ($false) { & $add $path ''path not in facts or input'' }' `
    { param($f) Test-OrchSummaryGrounded -Summary 'Fixed C:\Users\someone\private.' -Facts $f -Input '' } $failedFacts
$brokenId = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryCheck.ps1') `
    'if (-not (Test-OrchSummaryTokenInHaystack $hay $id)) { & $add $id ''local id not in facts or input'' }' `
    'if ($false) { & $add $id ''local id not in facts or input'' }' `
    { param($f) Test-OrchSummaryGrounded -Summary 'Used local_deadbeef.' -Facts $f -Input '' } $failedFacts
MustDetect 'broken copy accepts an unknown path' ([bool]$brokenPath)
MustDetect 'broken copy accepts an unknown local_ id' ([bool]$brokenId)
Check 'real check rejects an unknown path and local_ id' (-not [bool]$real)
$g = Get-OrchSummaryGrounding -Summary $summary -Facts $failedFacts -Input ''
Check 'rejected words name the path and the local_ id' ((@($g.rejected) -contains 'local_deadbeef') -and (@($g.rejected) -join ' ' -match 'someone\\private')) ($g.rejected -join ',')

Write-Host "`n[route-local-only]"
$routeState = New-SummaryTestState $root 'route'
Sync-SummaryEnv
$r = Invoke-Orch $routeState @('route', 'test', '-TaskType', 'chat-summary', '-Json')
$d = Get-JsonFrom $r.out
Check 'CLI route test keeps chat-summary local' ($r.exit -eq 0 -and $null -ne $d -and [string]$d.provider -eq 'ollama') "exit=$($r.exit) out=$($r.out) err=$($r.err)"
Write-SummaryTestJson (Join-Path $routeState 'usage\inference-routes.json') ([ordered]@{ routes = [ordered]@{ 'log-read' = [ordered]@{ provider = 'local'; fallback = 'deepseek' } } })
$table = Read-OrchInferenceRouteTable $routeState
$merged = Resolve-OrchInferenceRoute -TaskType 'chat-summary' -PromptChars 999999 -Root $routeState -Table $table
Check 'an older route file gains the local chat-summary route' ([string]$merged.provider -eq 'ollama') ($merged | ConvertTo-Json -Compress)
Check 'chat-summary never falls back to DeepSeek' (-not (Test-OrchInferenceFallbackAllowed -Root $routeState -TaskType 'chat-summary'))
$brokenRoute = Invoke-BrokenProbe (Join-Path $orchDir 'OrchRouter.ps1') `
    "'chat-summary' = [ordered]@{ provider = 'local'; fallback = 'none' }" `
    "'chat-summary' = [ordered]@{ provider = 'deepseek'; fallback = 'none' }" `
    { $t = ConvertTo-OrchInferenceRouteTable (Get-OrchInferenceRouteDefaults) ''; return (Resolve-OrchInferenceRoute -TaskType 'chat-summary' -PromptChars 10 -Table $t).provider }
MustDetect 'broken route sends chat-summary to DeepSeek' ([string]$brokenRoute -eq 'deepseek') "provider=$brokenRoute"

Write-Host "`n[store-page-clean]"
$cleanState = New-SummaryTestState $root 'clean'
$null = New-SummaryTestChat -Root $cleanState -Chat 'clean-chat' -Title 'Clean Chat' -State 'waiting' -AssistantText 'Waiting for the user.' -NeedsAction 'choose a path'
Set-Mode 'ok' 'The chat is waiting on the user.'
Sync-SummaryEnv
$res = New-OrchChatSummary -Name 'clean-chat' -Root $cleanState -Force
$storePath = Join-Path $cleanState 'artifacts\orch\summaries\clean-chat.json'
Check 'a clean summary is stored as grounded' ($res.ok -and $res.grounded -and [IO.File]::Exists($storePath)) "ok=$($res.ok) grounded=$($res.grounded) err=$($res.error)"
$stored = Get-Content $storePath -Raw | ConvertFrom-Json
Check 'the store has summary, grounded, rejected, facts, sources, model, ms and at' ($null -ne $stored.summary -and $stored.grounded -and $null -ne $stored.facts -and $null -ne $stored.sources -and [string]$stored.model -ne '' -and $null -ne $stored.ms -and [string]$stored.at -ne '')
$map = Get-OrchChatSummaryMap $cleanState
$card = Get-SummaryCardHtml 'clean-chat' $map
Check 'the page shows the grounded label and a source link' ($card.Contains('draft (local model)') -and $card.Contains('chat-source') -and $card.Contains('status-waiting-on-user')) $card
$brokenLabel = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryPage.ps1') `
    '<span class="chat-summary-label">draft (local model)</span>' `
    '<span class="chat-summary-label">summary</span>' `
    { param($m) $c = Get-SummaryCardHtml 'clean-chat' $m; return $c.Contains('draft (local model)') } $map
MustDetect 'broken page drops the local-model label' (-not [bool]$brokenLabel)

Write-Host "`n[store-page-rejected]"
$rejState = New-SummaryTestState $root 'rejected'
$null = New-SummaryTestChat -Root $rejState -Chat 'failed-chat' -Title 'Failed Chat' -State 'idle' -AssistantText 'The build failed.' -RunExit 1
Set-Mode 'ok' 'The build failed after 99 attempts.'
Sync-SummaryEnv
$res = New-OrchChatSummary -Name 'failed-chat' -Root $rejState -Force
$stored = Get-Content (Join-Path $rejState 'artifacts\orch\summaries\failed-chat.json') -Raw | ConvertFrom-Json
Check 'the invented number is rejected and stored with rejected words' ((-not $res.grounded) -and (@($stored.rejected) -contains '99') -and -not $stored.grounded) "rejected=$($stored.rejected -join ',')"
$map = Get-OrchChatSummaryMap $rejState
$card = Get-SummaryCardHtml 'failed-chat' $map
Check 'the page shows the raw fact lines for a rejected summary' ($card.Contains('raw facts') -and $card.Contains('chat-fact') -and -not $card.Contains('99 attempts')) $card
$brokenRaw = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryPage.ps1') `
    'if ($grounded -and -not [string]::IsNullOrWhiteSpace($summary)) {' `
    'if (-not [string]::IsNullOrWhiteSpace($summary)) {' `
    { param($m) $c = Get-SummaryCardHtml 'failed-chat' $m; return $c.Contains('chat-fact') } $map
MustDetect 'broken page hides the raw facts for a rejected summary' (-not [bool]$brokenRaw)

Write-Host "`n[watch-skip]"
$watchState = New-SummaryTestState $root 'watch-skip'
$null = New-SummaryTestChat -Root $watchState -Chat 'watch-chat' -Title 'Watch Chat' -State 'waiting' -AssistantText 'Waiting for the user.' -NeedsAction 'pick one'
Set-Mode 'ok' 'The chat is waiting on the user.'
$count = Join-Path $root 'watch-skip.count'
$env:ORCH_TEST_SUMMARY_COUNT = $count
Sync-SummaryEnv
$w1 = Invoke-OrchSummaryWatchPass $watchState
$c1 = 0; if (Test-Path $count) { $c1 = @(Get-Content $count).Count }
$w2 = Invoke-OrchSummaryWatchPass $watchState
$c2 = 0; if (Test-Path $count) { $c2 = @(Get-Content $count).Count }
Check 'the first watch pass summarises the changed chat' ($w1.chatsDone -eq 1 -and $c1 -eq 1) "done=$($w1.chatsDone) count=$c1 err=$($w1.lastError)"
Check 'a second pass with no new lines makes no request' ($w2.chatsDone -eq 0 -and $c2 -eq 1) "done=$($w2.chatsDone) count=$c2"
$watchPath = Join-Path $orchDir 'OrchSummaryWatch.ps1'
$brokenCount = Invoke-BrokenProbe $watchPath `
    'if (-not $change.Changed) { continue }' `
    'if ($false) { continue }' `
    { param($s) $null = Invoke-OrchSummaryWatchPass $s; if (Test-Path $count) { return @(Get-Content $count).Count } return 0 } $watchState
MustDetect 'broken watch summarises a chat with no new lines' ([int]$brokenCount -gt $c2) "count=$brokenCount"

Write-Host "`n[watch-down]"
$downState = New-SummaryTestState $root 'watch-down'
$null = New-SummaryTestChat -Root $downState -Chat 'down-chat' -Title 'Down Chat' -State 'waiting' -AssistantText 'Waiting.' -NeedsAction 'pick one'
$downCount = Join-Path $root 'watch-down.count'
$env:ORCH_TEST_SUMMARY_COUNT = $downCount
Set-Mode 'down' ''
Sync-SummaryEnv
$wd = Invoke-OrchSummaryWatchPass $downState
$dc = 0; if (Test-Path $downCount) { $dc = @(Get-Content $downCount).Count }
$watch = Get-Content (Join-Path $downState 'artifacts\orch\summaries\watch.json') -Raw | ConvertFrom-Json
Check 'the pass is skipped when Ollama is down' ($wd.chatsDone -eq 0 -and $dc -eq 0 -and [string]$watch.lastError -match 'down') "done=$($wd.chatsDone) count=$dc error=$($watch.lastError)"
$brokenDown = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryWatch.ps1') `
    'if (-not $ready.ok) {' `
    'if ($false) {' `
    { param($s) $null = Invoke-OrchSummaryWatchPass $s; if (Test-Path $downCount) { return @(Get-Content $downCount).Count } return 0 } $downState
MustDetect 'broken watch calls the model when Ollama is down' ([int]$brokenDown -gt 0) "count=$brokenDown"

Write-Host "`n[keep-alive]"
$kaState = New-SummaryTestState $root 'keepalive'
$null = New-SummaryTestChat -Root $kaState -Chat 'ka-chat' -Title 'Ka Chat' -State 'waiting' -AssistantText 'Waiting.' -NeedsAction 'pick one'
Write-SummaryTestJson (Join-Path $kaState 'usage\summary-config.json') ([ordered]@{ keepAlive = '45m' })
$bodyFile = Join-Path $root 'keepalive-body.json'
$env:ORCH_TEST_SUMMARY_BODY = $bodyFile
Set-Mode 'ok' 'The chat is waiting on the user.'
Sync-SummaryEnv
$null = New-OrchChatSummary -Name 'ka-chat' -Root $kaState -Force
$body = Get-Content $bodyFile -Raw | ConvertFrom-Json
Check 'keep_alive from summary-config is on the request body' ([string]$body.keep_alive -eq '45m') "keep_alive=$($body.keep_alive)"
$outside = @(Get-ChildItem -LiteralPath $kaState -Recurse -File | Where-Object { $_.FullName -notlike '*\artifacts\orch\summaries\*' })
$hits = @($outside | Where-Object { (Get-Content $_.FullName -Raw -ErrorAction SilentlyContinue) -match 'keep_alive' })
Check 'keep_alive is not written to any config or env file' ($hits.Count -eq 0) (($hits | ForEach-Object { $_.FullName }) -join ',')
$envHits = @(Get-ChildItem Env: | Where-Object { $_.Name -match 'keep_alive' -or [string]$_.Value -match 'keep_alive' })
Check 'keep_alive is not put in an environment variable' ($envHits.Count -eq 0) (($envHits | ForEach-Object { $_.Name }) -join ',')
$body2 = Join-Path $root 'keepalive-body-broken.json'
$env:ORCH_TEST_SUMMARY_BODY = $body2
$brokenKa = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummary.ps1') `
    'keep_alive = $KeepAlive' `
    "keep_alive = ''" `
    { param($s) $null = New-OrchChatSummary -Name 'ka-chat' -Root $s -Force; if (Test-Path $body2) { return ([string]((Get-Content $body2 -Raw | ConvertFrom-Json).keep_alive)) } return '' } $kaState
MustDetect 'broken request drops keep_alive' ([string]$brokenKa -ne '45m') "keep_alive=$brokenKa"

Write-Host "`n[watch-writes]"
$writeState = New-SummaryTestState $root 'writes'
$null = New-SummaryTestChat -Root $writeState -Chat 'write-chat' -Title 'Write Chat' -State 'waiting' -AssistantText 'Waiting.' -NeedsAction 'pick one'
$env:ORCH_TEST_SUMMARY_COUNT = Join-Path $root 'writes.count'
Set-Mode 'ok' 'The chat is waiting on the user.'
Sync-SummaryEnv
$before = Get-OutsideFiles $writeState
$null = Invoke-OrchSummaryWatchPass $writeState
$after = Get-OutsideFiles $writeState
$same = ($before.Count -eq $after.Count)
foreach ($k in @($before.Keys)) { if (-not $after.ContainsKey($k) -or [string]$after[$k] -ne [string]$before[$k]) { $same = $false } }
Check 'the watch pass writes nothing outside artifacts\orch\summaries' $same "before=$($before.Count) after=$($after.Count)"
$outsidePath = Join-Path $writeState 'outside.json'
if (Test-Path $outsidePath) { Remove-Item $outsidePath -Force }
$brokenWrite = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryStore.ps1') `
    'if (-not (Test-OrchSummaryUnderRoot $Root $Path)) { throw "summary: refusing to write outside the summaries folder: $Path" }' `
    'if ($false) { throw "summary: refusing to write outside the summaries folder: $Path" }' `
    { param($s) Write-OrchSummaryJson -Root $s -Path (Join-Path $s 'outside.json') -Object ([ordered]@{ x = 1 }); return (Test-Path (Join-Path $s 'outside.json')) } $writeState
MustDetect 'broken store guard writes outside the summaries folder' ([bool]$brokenWrite)
if (Test-Path $outsidePath) { Remove-Item $outsidePath -Force }
$realThrew = $false
try { Write-OrchSummaryJson -Root $writeState -Path $outsidePath -Object ([ordered]@{ x = 1 }) } catch { $realThrew = $true }
Check 'the real store guard refuses an outside path' ($realThrew -and -not (Test-Path $outsidePath))

Write-Host "`n[page-down]"
$pageState = New-SummaryTestState $root 'page-down'
$null = New-SummaryTestChat -Root $pageState -Chat 'page-chat' -Title 'Page Chat' -State 'waiting' -AssistantText 'Waiting.' -NeedsAction 'pick one'
$emptyUsage = Join-Path $pageState 'usage-empty'
$null = New-Item -ItemType Directory -Path (Join-Path $emptyUsage 'claude'), (Join-Path $emptyUsage 'bridge') -Force
$env:ORCH_TEST_USAGE_CLAUDE_ROOTS = Join-Path $emptyUsage 'claude'
$env:ORCH_TEST_USAGE_BRIDGE_ROOTS = Join-Path $emptyUsage 'bridge'
$env:ORCH_TEST_USAGE_EDITOR_JOB = Join-Path $emptyUsage 'no-job.txt'
$env:ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
Set-Mode 'down' ''
Sync-SummaryEnv
$page = Invoke-Orch $pageState @('usage', '-Html')
$pagePath = Join-Path $pageState 'usage\index.html'
$pageHtml = ''
if ([IO.File]::Exists($pagePath)) { $pageHtml = [IO.File]::ReadAllText($pagePath) }
Check 'the page builds with Ollama down and no summaries' ($page.exit -eq 0 -and $pageHtml.Contains('id="panel-chat"') -and -not $pageHtml.Contains('id="chat-summaries"')) "exit=$($page.exit) err=$($page.err)"
$brokenPage = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryPage.ps1') `
    '$summaries = Get-OrchUsageChatValue $Chat ''summaries'' $null' `
    '$summaries = $Chat.summaries; if ($null -eq $summaries) { throw ''no summaries'' }' `
    { $chat = [ordered]@{ board = @([ordered]@{ name = 'x' }) }; try { $null = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = $chat }); return $false } catch { return $true } }
MustDetect 'broken page throws when there are no summaries' ([bool]$brokenPage)

Write-Host "`n[trial-mismatch]"
$trialState = New-SummaryTestState $root 'trial'
$fixtures = Join-Path $trialState 'fixtures\one'
$null = New-Item -ItemType Directory -Path $fixtures -Force
Write-SummaryTestJson (Join-Path $fixtures 'truth.json') ([ordered]@{ chat = 'one'; status = 'failed'; keyFacts = @('done') })
Write-SummaryTestJson (Join-Path $fixtures 'facts.json') @([ordered]@{ kind = 'status'; text = 'record status: done'; status = 'done'; source = 'chat:one' })
Write-SummaryTestText (Join-Path $fixtures 'input.txt') 'All work is done.'
Set-Mode 'ok' 'All work is done.'
Sync-SummaryEnv
$trial = Invoke-OrchSummaryTrial -Fixtures (Join-Path $trialState 'fixtures') -Root $trialState
Check 'the trial counts a status mismatch against truth' ($trial.ok -and $trial.totals.fixtures -eq 1 -and [bool]$trial.results[0].statusMismatch -and [int]$trial.totals.wrongStatus -eq 1) "wrong=$($trial.totals.wrongStatus)"
$brokenTrial = Invoke-BrokenProbe (Join-Path $orchDir 'OrchSummaryTrial.ps1') `
    '$statusMismatch = ($truthStatus -ne '''' -and $truthStatus -ne $status)' `
    '$statusMismatch = $false' `
    { param($s) return (Invoke-OrchSummaryTrial -Fixtures (Join-Path $s 'fixtures') -Root $s).totals.wrongStatus } $trialState
MustDetect 'broken trial misses the status mismatch' ([int]$brokenTrial -eq 0) "wrong=$brokenTrial"
$cliTrial = Invoke-Orch $trialState @('summary', 'trial', '-Fixtures', (Join-Path $trialState 'fixtures'), '-Json')
$cliData = Get-JsonFrom $cliTrial.out
Check 'CLI summary trial -Json reports the mismatch' ($cliTrial.exit -eq 0 -and $null -ne $cliData -and [int]$cliData.totals.wrongStatus -eq 1) "exit=$($cliTrial.exit) out=$($cliTrial.out) err=$($cliTrial.err)"

Write-Host "`nsummary: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
Write-Host "evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
