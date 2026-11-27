# Test-WorkflowAcceptance.ps1 - one reproducible connected acceptance journey:
# send -> route -> real fake worker child -> production collector -> progress -> result -> review stage.
# Real: production orch.ps1 serve on a private loopback port, HTTP, generated Chat client,
#       routing, nonce receipt, collector, progress and result readers.
# Fake: only the provider/model child behind the existing test launcher seam and external effects.
# Windows PowerShell 5.1 only. No live listener, provider, editor, Unity, Blender or browser call.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
if ($PSVersionTable.PSVersion.Major -ne 5) { [Console]::Error.WriteLine('refused: this suite requires native Windows PowerShell 5.1'); exit 9 }
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$runId = (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID
$stateRoot = Join-Path $testBase ('workflow-' + $runId)
if ($labRoot -notmatch '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*$' -or -not $testBase.StartsWith($labRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'workflow acceptance: lab/test-state roots are not trusted' }
foreach ($trustedPath in @($labRoot, (Join-Path $labRoot 'scripts'), (Join-Path $labRoot 'scripts\orch'), (Join-Path $labRoot 'scripts\orch\tests'))) {
    if (Test-Path -LiteralPath $trustedPath) { $item = Get-Item -LiteralPath $trustedPath -Force; if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "workflow acceptance: reparse point in initial trusted path: $trustedPath" } }
}
. (Join-Path $PSScriptRoot 'WorkflowAcceptance.Guards.ps1')
$guardRoots = Assert-WorkflowAcceptanceRoots -SourceRoot $labRoot -CaseRoot $stateRoot
$null = New-Item -ItemType Directory -Path $stateRoot -Force
function State-Path([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside the lab test-state: $full" }
    return $full
}
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $PSScriptRoot 'WorkflowAcceptance.helpers.ps1')
. (Join-Path $PSScriptRoot 'WorkflowAcceptance.cases.ps1')
$fakeWorker = Join-Path $PSScriptRoot 'WorkflowAcceptance.fake-worker.ps1'
$clientScript = Join-Path $PSScriptRoot 'WorkflowAcceptance.client.js'
$domScript = Join-Path $PSScriptRoot 'WorkflowAcceptance.dom.js'
$preflightScript = Join-Path $PSScriptRoot 'WorkflowAcceptance.preflight.ps1'
foreach ($required in @($fakeWorker, $clientScript, $domScript, $preflightScript)) { if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw "workflow acceptance: missing $required" } }
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$nodeExe = 'C:\Program Files\nodejs\node.exe'
if (-not (Test-Path -LiteralPath $psExe -PathType Leaf)) { throw 'workflow acceptance: pinned native Windows PowerShell 5.1 is unavailable' }
if (-not (Test-Path -LiteralPath $nodeExe -PathType Leaf)) { throw 'workflow acceptance: pinned node.exe is unavailable' }
$script:WfAllowedExe = @($psExe, $nodeExe)

# ---- fail-closed guard: source identity and resolvers BEFORE fixtures/actions ----
$snapshotPath = Join-Path $labRoot 'SOURCE-SNAPSHOT.json'
if (-not (Test-Path -LiteralPath $snapshotPath -PathType Leaf)) { throw 'workflow acceptance: SOURCE-SNAPSHOT.json is missing' }
$snapshot = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($snapshotPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
$expectedSourceHashes = @{}
foreach ($item in @($snapshot.files)) {
    $relative = [string]$item.path
    if ($relative -notmatch '^scripts/orch/' -or $relative -notmatch '\.(ps1|json|js)$') { continue }
    $expectedSourceHashes[($relative -replace '/', '\')] = ([string]$item.sha256).ToLowerInvariant()
}
if ($expectedSourceHashes.Count -eq 0) { throw 'workflow acceptance: no expected production hashes came from the snapshot' }
$guardBefore = Get-WorkflowAcceptanceSourceIdentity -SourceRoot $labRoot -ExpectedSourceHashes $expectedSourceHashes
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
$guardAfter = Assert-WorkflowAcceptanceSourcesUnchanged -Before $guardBefore
$caseFakeWorker = State-Path (Join-Path $stateRoot 'fake-workflow-worker.ps1')
$fakeWorkerHash = (Get-FileHash -LiteralPath $fakeWorker -Algorithm SHA256).Hash
Copy-Item -LiteralPath $fakeWorker -Destination $caseFakeWorker -Force
if ((Get-FileHash -LiteralPath $caseFakeWorker -Algorithm SHA256).Hash -ne $fakeWorkerHash) {
    throw 'workflow acceptance: copied fake executor does not match its trusted test template'
}
$savedCodexLauncher = [Environment]::GetEnvironmentVariable('ORCH_TEST_THREAD_CODEX_LAUNCHER')
$savedThreadLauncher = [Environment]::GetEnvironmentVariable('ORCH_TEST_THREAD_LAUNCHER')
$savedCaptureDir = [Environment]::GetEnvironmentVariable('WF_CAPTURE_DIR')
$savedFakeStateRoot = [Environment]::GetEnvironmentVariable('WF_STATE_ROOT')
$env:ORCH_TEST_THREAD_CODEX_LAUNCHER = $caseFakeWorker
$env:ORCH_TEST_THREAD_LAUNCHER = $caseFakeWorker
try {
    $guardExecutors = Assert-WorkflowAcceptanceExecutors -CaseRoot $stateRoot -FakeExecutors @{ codex = $caseFakeWorker; deepseek = $caseFakeWorker }
    $env:ORCH_TEST_THREAD_CODEX_LAUNCHER = ''
    $env:ORCH_TEST_THREAD_LAUNCHER = ''
    $unsetCodex = [string](Get-OrchThreadCodexBridgePath -Root $stateRoot)
    $unsetDeepSeekRefused = $false
    $probeCaptureDir = State-Path (Join-Path $stateRoot 'preflight-unset-captures')
    $probeThreadDir = Join-Path (Join-Path $stateRoot 'threads') 'wf-preflight-unset'
    $env:WF_CAPTURE_DIR = $probeCaptureDir
    $env:WF_STATE_ROOT = $stateRoot
    try { $null = Invoke-OrchThreadDeepSeek -Root $stateRoot -Name 'wf-preflight-unset' -TaskFile (Join-Path $stateRoot 'none.md') -Lab (Join-Path $stateRoot 'wf-preflight-unset') -TimeoutSec 1 }
    catch {
        $reason = [string]$_.Exception.Message
        $unsetDeepSeekRefused = ($reason -ceq 'chat: no DeepSeek launcher seam is set under test-state') -or
            ($reason -ceq 'provider guard: production provider bridge cannot be used as a test fake')
    }
    $probeRunOutputs = @()
    if (Test-Path -LiteralPath $probeThreadDir -PathType Container) {
        $probeRunOutputs = @(Get-ChildItem -LiteralPath $probeThreadDir -Filter '.run-*.*.txt' -File -ErrorAction SilentlyContinue)
    }
    $noExecutorEffects = (-not (Test-Path -LiteralPath $probeCaptureDir)) -and ($probeRunOutputs.Count -eq 0)
    if (-not [string]::IsNullOrWhiteSpace($unsetCodex) -or -not $unsetDeepSeekRefused -or -not $noExecutorEffects) {
        throw 'acceptance boundary: unset executors must fail closed with no run output or worker capture'
    }
} finally {
    if ($null -eq $savedCodexLauncher) { Remove-Item Env:\ORCH_TEST_THREAD_CODEX_LAUNCHER -ErrorAction SilentlyContinue } else { $env:ORCH_TEST_THREAD_CODEX_LAUNCHER = $savedCodexLauncher }
    if ($null -eq $savedThreadLauncher) { Remove-Item Env:\ORCH_TEST_THREAD_LAUNCHER -ErrorAction SilentlyContinue } else { $env:ORCH_TEST_THREAD_LAUNCHER = $savedThreadLauncher }
    if ($null -eq $savedCaptureDir) { Remove-Item Env:\WF_CAPTURE_DIR -ErrorAction SilentlyContinue } else { [Environment]::SetEnvironmentVariable('WF_CAPTURE_DIR', $savedCaptureDir, 'Process') }
    if ($null -eq $savedFakeStateRoot) { Remove-Item Env:\WF_STATE_ROOT -ErrorAction SilentlyContinue } else { [Environment]::SetEnvironmentVariable('WF_STATE_ROOT', $savedFakeStateRoot, 'Process') }
}

# ---- isolated under-test state and synthetic provider roots (fixtures only) ----
$fixtureBase = State-Path (Join-Path $stateRoot 'fixture-roots')
foreach ($name in @('claude','bridge','chats-sessions','chats-projects','chats-notes','chats-bridge','thread-bridge','thread-transcripts','codex-sessions')) { $null = New-Item -ItemType Directory -Path (Join-Path $fixtureBase $name) -Force }
$job = Join-Path $fixtureBase 'last-job.txt'; Save-WfText $job ''
$codexHome = State-Path (Join-Path $stateRoot 'codex-home'); $null = New-Item -ItemType Directory -Path $codexHome -Force
$models = [ordered]@{ models = @(
    [ordered]@{ slug='gpt-6.2-astra'; supported_in_api=$true; supported_reasoning_levels=@([ordered]@{effort='medium'},[ordered]@{effort='high'}); input_modalities=@('text','image') }
) }
Save-WfJson (Join-Path $codexHome 'models_cache.json') $models
$usage = State-Path (Join-Path $stateRoot 'usage'); $null = New-Item -ItemType Directory -Path $usage -Force
$nowUtc = (Get-Date).ToUniversalTime()
$weekly = [ordered]@{ version=1; readings=@(
    [ordered]@{ provider='codex'; windowMinutes=10080; usedPercent=20; observedUtc=$nowUtc.ToString('o'); resetsAt=$nowUtc.AddDays(7).ToString('o'); source='workflow-acceptance-fixture'; note='synthetic under-test quota' },
    [ordered]@{ provider='claude'; windowMinutes=10080; usedPercent=20; observedUtc=$nowUtc.ToString('o'); resetsAt=$nowUtc.AddDays(7).ToString('o'); source='workflow-acceptance-fixture'; note='synthetic under-test quota' }
) }
Save-WfJson (Join-Path $usage 'weekly-left-manual.json') $weekly
Save-WfJson (Join-Path $usage 'orchestrator-profiles.json') ([ordered]@{ selectedProfile='gpt62-astra-high'; lowUsageThresholdPercent=15; workerAuto=$false; workers=@('luna') })

$nonces = [ordered]@{}
foreach ($key in @('happy','image','reconnect','duplicate','failure','late')) { $nonces[$key] = ([guid]::NewGuid().ToString('N')).Substring(0, 12) }
$threads = [ordered]@{}
foreach ($key in @($nonces.Keys)) { $threads[$key] = 'wf-work-' + [string]$nonces[$key] }
$plan = [ordered]@{}
foreach ($key in @($nonces.Keys)) { $plan[[string]$nonces[$key]] = [ordered]@{ fail=($key -eq 'failure'); holdForReload=($key -eq 'reconnect') } }
Save-WfJson (State-Path (Join-Path $stateRoot 'wf-plan.json')) $plan
$handoffDir = State-Path (Join-Path $stateRoot 'handoff'); $null = New-Item -ItemType Directory -Path $handoffDir -Force
$labs = @((Join-Path $stateRoot 'threads-labs\grandplan'))
foreach ($name in @($threads.Values)) { $labs += (Join-Path $stateRoot ('threads-labs\' + $name)) }
foreach ($lab in $labs) { $null = New-Item -ItemType Directory -Path $lab -Force }
Save-WfText (Join-Path $handoffDir 'workflow-acceptance.md') ("# Workflow acceptance fixture`r`n`r`n## Labs and paths`r`n" + (($labs | ForEach-Object { '- ' + $_ }) -join "`r`n") + "`r`n")
$captureDir = State-Path (Join-Path $stateRoot 'captures'); $null = New-Item -ItemType Directory -Path $captureDir -Force
$clientDir = State-Path (Join-Path $stateRoot 'client'); $null = New-Item -ItemType Directory -Path $clientDir -Force
$binDir = State-Path (Join-Path $stateRoot 'bin'); $null = New-Item -ItemType Directory -Path $binDir -Force
Save-WfText (Join-Path $binDir 'dsh.cmd') "@echo off`r`nif `"%~1`"==`"--profile`" if `"%~2`"==`"headless`" if `"%~3`"==`"--dump-config`" (`r`n  echo provider: deepseek-official`r`n  echo model: deepseek-flash`r`n  exit /b 0`r`n)`r`nexit /b 1`r`n"
# Mode is initial fixture data under the guarded test root; this suite does not
# exercise the mode-switch user-word gate and records no synthetic user.say.
Save-WfJson (State-Path (Join-Path $stateRoot 'orchestrator.json')) ([ordered]@{ mode='deepseek'; since=(Get-Date).ToUniversalTime().ToString('o'); by='fixture' })
$env = @{
    CODEX_HOME = $codexHome
    ORCH_REPO_ROOT = $labRoot
    PATH = ($binDir + ';' + [string]$env:PATH)
    WF_STATE_ROOT = $stateRoot
    WF_CAPTURE_DIR = $captureDir
    ORCH_TEST_THREAD_CODEX_LAUNCHER = $caseFakeWorker
    ORCH_TEST_THREAD_LAUNCHER = $caseFakeWorker
    ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $fixtureBase 'claude')
    ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $fixtureBase 'bridge')
    ORCH_TEST_USAGE_EDITOR_JOB = $job
    ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $fixtureBase 'chats-sessions')
    ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $fixtureBase 'chats-projects')
    ORCH_TEST_CHATS_NOTES_ROOT = (Join-Path $fixtureBase 'chats-notes')
    ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $fixtureBase 'chats-bridge')
    ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $fixtureBase 'thread-bridge')
    ORCH_TEST_THREAD_TRANSCRIPTS_ROOT = (Join-Path $fixtureBase 'thread-transcripts')
    ORCH_TEST_CODEX_SESSIONS_ROOT = (Join-Path $fixtureBase 'codex-sessions')
    ORCH_TEST_SERVE_SKIP_HOST = ''
    ORCH_TEST_USAGE_ALLOW_REAL_ROOTS = '0'
    ORCH_TEST_BALANCE_KEY = ''
    ORCH_TEST_BALANCE_FETCH_MODE = ''
}
$ctx = [pscustomobject]@{
    LabRoot=$labRoot; StateRoot=$stateRoot; TestBase=$testBase; Orch=(Join-Path $labRoot 'scripts\orch\orch.ps1')
    PsExe=$psExe; NodeExe=$nodeExe; ClientScript=$clientScript; CaseFakeWorker=$caseFakeWorker
    ClientDir=$clientDir; CaptureDir=$captureDir; Env=$env; Nonces=$nonces; Threads=$threads
    Server=$null; Token=''; NodeRuns=0; Cases=@(); NodeEnv=@{ WF_DOM_MODULE=$domScript }
    GuardFingerprint=$guardAfter.Fingerprint; Executors=$guardExecutors.Executors
}
$sourcePaths = @()
$sourcePaths += @(Get-ChildItem -LiteralPath (Join-Path $labRoot 'scripts\orch') -Filter '*.ps1' -File | ForEach-Object { $_.FullName })
$sourcePaths += @(Get-ChildItem -LiteralPath (Join-Path $labRoot 'scripts\orch\tests') -Filter 'WorkflowAcceptance*' -File | ForEach-Object { $_.FullName })
$sourcePaths += @($clientScript, $PSCommandPath, (Join-Path $PSScriptRoot 'Test-WorkflowAcceptanceGuards.ps1'), (Join-Path $PSScriptRoot 'Test-WorkflowAcceptanceHarness.ps1'))
$sourcePaths = @($sourcePaths | Sort-Object -Unique)
$fingerprintBefore = Get-WfFingerprint $sourcePaths

# ---- generate the real Chat client from production sources ----
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
$clientJs = Get-OrchUsageChatScript
if ([string]::IsNullOrWhiteSpace($clientJs) -or $clientJs.Contains('/*__ORCH_CHAT_')) { throw 'workflow acceptance: generated client is empty or has an unreplaced placeholder' }
$generatedClient = State-Path (Join-Path $clientDir 'generated-client.js')
Save-WfText $generatedClient $clientJs
$ctx | Add-Member -NotePropertyName GeneratedClient -NotePropertyValue $generatedClient -Force

# ---- child preflight in the same production import context as the server child ----
# A cold child validates actual production resolver files against the fixture environment;
# the server's own cold CLI startup separately exercises its lazy imports.
$preflight = $null; $preflightJson = $null; $preflightOk = $false; $preflightErr = ''
try {
    $preflight = Start-WfCliProcess -Exe $psExe -Arguments @('-NoProfile','-ExecutionPolicy','Bypass','-File',$preflightScript,'-LabRoot',$labRoot,'-StateRoot',$stateRoot,'-SnapshotPath',$snapshotPath,'-FakeWorker',$caseFakeWorker) -WorkDir $labRoot -Env $env -TimeoutMs 180000
    try { $preflightJson = ConvertFrom-Json -InputObject ([string]$preflight.Out).Trim() -ErrorAction Stop } catch { }
    $preflightOk = ([int]$preflight.Exit -eq 0 -and $null -ne $preflightJson -and [bool]$preflightJson.ok)
    if (-not $preflightOk) { $preflightErr = [string]$preflight.Err }
} catch { $preflightErr = [string]$_.Exception.Message }

$setupCase = New-WfCase 'setup' 'Guard, source identity, pinned executables and server-context preflight'
$null = Add-WfCheck $setupCase 'SOURCE-SNAPSHOT production hashes match the lab before imports' ($guardBefore.Fingerprint.Length -gt 0) "files=$($expectedSourceHashes.Count)"
$null = Add-WfCheck $setupCase 'production sources are unchanged after the resolver imports' ($guardAfter.Fingerprint -ceq $guardBefore.Fingerprint)
$null = Add-WfCheck $setupCase 'codex/deepseek resolvers are the real production files and resolve only the case fake' ($null -ne $guardExecutors -and [IO.Path]::GetFileName([string]$guardExecutors.Executors['codex']) -eq 'fake-workflow-worker.ps1' -and $guardExecutors.Executors['codex'] -eq $caseFakeWorker) "codex=$($guardExecutors.Executors['codex'])"
$null = Add-WfCheck $setupCase 'unset provider executors fail closed before any launch' ($unsetDeepSeekRefused -and $noExecutorEffects -and [string]::IsNullOrWhiteSpace($unsetCodex))
    $null = Add-WfCheck $setupCase 'a cold native PowerShell child validates production resolvers with the fixture environment' $preflightOk "exit=$(if($preflight){$preflight.Exit}) error=$preflightErr"
$setupCase.status = if (@($setupCase.checks | Where-Object { -not [bool]$_.ok }).Count -gt 0) { 'failed' } else { 'passed' }
$setupCase.durationMs = 0
$ctx.Cases = @($setupCase)
foreach ($definition in @(
    @{id='happy';title='Happy path'}, @{id='image';title='Image path'}, @{id='reconnect';title='Reconnect/reload'},
    @{id='duplicate';title='Ambiguous acknowledgement'}, @{id='failure';title='Failure/retry'}, @{id='late';title='Late reads'})) {
    $placeholder = New-WfCase ([string]$definition.id) ([string]$definition.title); $placeholder.status = 'not-run'; $ctx.Cases += $placeholder
}

$setupError = ''
$closure = $null
$overall = 'FAIL'
$watch = [Diagnostics.Stopwatch]::StartNew()
try {
    if (-not $preflightOk) { throw ('workflow acceptance: server-context preflight refused: ' + $preflightErr) }
    $ctx.Server = Start-WfServer -Ctx $ctx
    $ctx.Token = Get-WfToken -Port $ctx.Server.Port
    $null = Wait-WfStateChat -Ctx $ctx -TimeoutMs 120000
    $modeState = Read-WfJson (Join-Path $stateRoot 'orchestrator.json')
    if ($null -eq $modeState -or [string]$modeState.mode -ne 'deepseek' -or [string]$modeState.by -ne 'fixture') { throw 'workflow acceptance: the under-test fixture mode is not deepseek' }
    $userSay = @(Get-WfThreadEvents -Ctx $ctx -Name 'grandplan' -Cmd 'user.say')
    if ($userSay.Count -ne 0) { throw 'workflow acceptance: the suite must not create user.say events' }
    $null = Set-WfCaseResult $ctx (Invoke-WfHappyCase -Ctx $ctx)
    $null = Set-WfCaseResult $ctx (Invoke-WfImageCase -Ctx $ctx)
    $null = Set-WfCaseResult $ctx (Invoke-WfReconnectCase -Ctx $ctx)
    $null = Set-WfCaseResult $ctx (Invoke-WfDuplicateCase -Ctx $ctx)
    $null = Set-WfCaseResult $ctx (Invoke-WfFailureCase -Ctx $ctx)
    $null = Set-WfCaseResult $ctx (Invoke-WfLateCase -Ctx $ctx)
} catch {
    $setupError = [string]$_.Exception.Message
    $existing = @($ctx.Cases | Where-Object { [string]$_.id -eq 'setup' })[0]
    if ($null -eq $existing) {
        $failed = New-WfCase 'setup' 'Suite setup and connected server'
        $ctx.Cases += $failed
    } else { $failed = $existing }
    $null = Add-WfCheck $failed 'suite setup completed' $false $setupError
    $failed.status = 'failed'; $failed.durationMs = [int]$watch.ElapsedMilliseconds
} finally {
    try { $closure = Stop-WfServer -Ctx $ctx } catch { $closure = [pscustomobject]@{ ok=$false; errors=@([string]$_.Exception.Message); stopped=@(); survivors=@(); tree=@() } }
}
$fingerprintAfter = Get-WfFingerprint $sourcePaths
$stable = ($fingerprintBefore -eq $fingerprintAfter)
$allChecks = @(); foreach ($case in @($ctx.Cases)) { $allChecks += @($case.checks) }
$failedChecks = @($allChecks | Where-Object { -not [bool]$_.ok })
$statuses = @($ctx.Cases | ForEach-Object { [string]$_.status })
$failedCaseCount = @($statuses | Where-Object { $_ -eq 'failed' }).Count
$blockedCaseCount = @($statuses | Where-Object { $_ -eq 'blocked' }).Count
$closureOk = ($null -ne $closure -and [bool]$closure.ok)
$overall = Get-WfOverallStatus -Stable $stable -ClosureOk $closureOk -SetupError $setupError -Cases @($ctx.Cases)
$blocked = @(); foreach ($case in @($ctx.Cases)) { foreach ($b in @($case.blocked)) { $blocked += $b } }
$report = [ordered]@{
    suite = 'workflow-acceptance'; status = $overall; generatedUtc = (Get-Date).ToUniversalTime().ToString('o')
    durationMs = [int]$watch.ElapsedMilliseconds; labRoot = $labRoot; stateRoot = $stateRoot
    server = [ordered]@{ port = $(if ($ctx.Server) { $ctx.Server.Port } else { 0 }); token = 'ephemeral; not reported'; host = '127.0.0.1 only' }
    layers = [ordered]@{
        production = @('orch.ps1 serve on private loopback','HttpListener token/Host/Origin checks','/api/action chat-send + nonce idempotency','profile/worker resolution','OrchThreadGrandPlanReply action dispatch','Start-OrchThreadWorkerTurn','OrchThreadsCollect terminal collection','/api/progress reader','/api/chat-jobs result reader','/api/thread persistence','generated Chat client JS in Node VM','OrchChatJobRetry gates','orch review verify command')
        fake = @('Codex provider child behind ORCH_TEST_THREAD_CODEX_LAUNCHER','provider/model artifacts (run.json, final.txt, events.ndjson)','synthetic CODEX_HOME model catalog','synthetic weekly quota fixture','private dsh metadata shim on the server child PATH','initial fixture orchestrator.json (mode=deepseek)')
    }
    cases = @($ctx.Cases); blocked = @($blocked); setupError = $setupError
    guard = [ordered]@{ snapshot = $snapshotPath; expectedProductionFiles = $expectedSourceHashes.Count; stableAfterImports = ($guardAfter.Fingerprint -ceq $guardBefore.Fingerprint); preflightOk = $preflightOk; executors = $guardExecutors.Executors; pinnedPowerShell = $psExe; pinnedNode = $nodeExe }
    counts = [ordered]@{ cases = @($ctx.Cases).Count; scenarios = @($ctx.Cases | Where-Object { [string]$_.id -ne 'setup' }).Count; passed = @($statuses | Where-Object { $_ -eq 'passed' }).Count; failed = @($statuses | Where-Object { $_ -eq 'failed' }).Count; blocked = @($statuses | Where-Object { $_ -eq 'blocked' }).Count; notRun = @($statuses | Where-Object { $_ -eq 'not-run' }).Count; checks = $allChecks.Count; failedChecks = $failedChecks.Count }
    fingerprint = [ordered]@{ stable = $stable; before = $fingerprintBefore; after = $fingerprintAfter; files = $sourcePaths.Count }
    processClosure = $closure
    limitations = @('Node VM with a synthetic DOM models the generated client operations; it does not prove browser layout, clipboard decoding, CSS paint or pixel rendering.','The provider/model child is local and fake; no real provider, paid call or editor/Unity/Blender/browser action was run.','A real browser and real provider verification remain unrun.','Review is a BLOCKED product stage: chat results are not fleet jobs; no fleet fixture was seeded.','Mode is seeded initial fixture data under the guarded test-state root; the mode-switch user-word gate is not exercised or claimed.','final.txt and run.json are bridge result evidence from the fake child, not an implemented, approved or reviewed code artifact.')
    artifacts = [ordered]@{ reportJson = (Join-Path $labRoot 'workflow-acceptance-report.json'); reportMd = (Join-Path $labRoot 'WORKFLOW-ACCEPTANCE-MATRIX.md'); stateRoot = $stateRoot; captures = $captureDir; generatedClient = $generatedClient }
}
$reportPath = Join-Path $labRoot 'workflow-acceptance-report.json'
Save-WfJson $reportPath $report
$matrix = @()
$matrix += '# Workflow Acceptance — stage matrix'
$matrix += ''
$matrix += ('Run: ' + $report.generatedUtc + ' · status: **' + $overall + '** · duration: ' + [string][int]($watch.ElapsedMilliseconds / 1000) + 's')
$matrix += ''
$matrix += '| case | status | send/pending | upload | route/worker | progress | result | reconnect | retry | review |'
$matrix += '|---|---|---|---|---|---|---|---|---|---|'
foreach ($case in @($ctx.Cases)) {
    if ([string]$case.id -eq 'setup') { continue }
    $send = Get-WfStageStatus $case @('pending|POST carries|user row|original words|user\.chat|exact|acknowledg|visible send|automatic replay')
    $upload = Get-WfStageStatus $case @('upload|/media|media metadata|attachment error|preview')
    $route = Get-WfStageStatus $case @('coordinator|worker|launch|lineage|profile/model|collector|job')
    $progress = Get-WfStageStatus $case @('progress')
    $result = Get-WfStageStatus $case @('result|artifact|job|collected|terminal')
    $reconnect = if ([string]$case.id -eq 'reconnect') { Get-WfStageStatus $case @('reload|recover|duplicate') } else { 'not run' }
    $retry = if ([string]$case.id -eq 'failure') { Get-WfStageStatus $case @('retry|unsafe') } else { 'not run' }
    $review = 'not reached'
    if (@($case.blocked | Where-Object { [string]$_.stage -eq 'review' }).Count -gt 0) { $review = 'BLOCKED (chat→fleet gap)' }
    elseif (@($case.checks | Where-Object { [string]$_.name -match 'review verify|review transition|existing review' }).Count -gt 0) { $review = Get-WfStageStatus $case @('review verify|review transition|existing review') }
    if ([string]$case.id -eq 'image' -and @($case.blocked | Where-Object { [string]$_.stage -eq 'image-to-worker' }).Count -gt 0) { $upload = $upload + '; worker input BLOCKED' }
    if ([string]$case.id -eq 'failure' -and @($case.blocked | Where-Object { [string]$_.stage -eq 'retry-dispatch' }).Count -gt 0) { $retry = 'FAIL (server retry dispatch defect)' }
    $matrix += ('| ' + $case.id + ' | ' + $case.status + ' | ' + $send + ' | ' + $upload + ' | ' + $route + ' | ' + $progress + ' | ' + $result + ' | ' + $reconnect + ' | ' + $retry + ' | ' + $review + ' |')
}
$matrix += ''
$matrix += '## Guard and layer map'
$matrix += ('- Guard: SOURCE-SNAPSHOT hashes (' + [string]$expectedSourceHashes.Count + ' production files), resolver ScriptBlock.File identity, exact case-root fake executor, unset-executor refusal, separate native PowerShell preflight.')
$matrix += '- Production: `orch.ps1 serve`, real loopback HTTP, token/Host/Origin gates, chat-send nonce receipt, profile/worker routing, action dispatch, production collector, progress/result readers, generated Chat client in Node VM, retry gates.'
$matrix += '- Fake: the Codex provider/model child behind `ORCH_TEST_THREAD_CODEX_LAUNCHER`, its bridge result evidence (`final.txt`, `run.json`, `events.ndjson`), synthetic model catalog/quota, private dsh metadata shim and initial fixture `orchestrator.json`.'
$matrix += '- Not claimed: native browser layout/clipboard/image decoding; real provider; real review transition. Bridge result evidence is not an implemented, approved or reviewed code artifact.'
$matrix += ''
$matrix += '## Honest blocked or failed stages'
foreach ($b in @($blocked)) { $matrix += ('- **' + $b.stage + '** (' + $b.status + '): ' + $b.defect) }
$matrix += ''
$matrix += '## Evidence'
$matrix += ('- state root: `' + $stateRoot + '`')
$matrix += ('- captures: `' + $captureDir + '`')
$matrix += ('- JSON report: `' + $reportPath + '`')
$matrix += ('- checks: ' + [string]$allChecks.Count + ' total, ' + [string]$failedChecks.Count + ' failed; process closure ok: ' + [string]$closureOk + '; survivors: ' + [string]@($closure.survivors).Count)
Save-WfText (Join-Path $labRoot 'WORKFLOW-ACCEPTANCE-MATRIX.md') (($matrix -join "`n") + "`n")
Write-Host ("workflow acceptance: status=$overall cases=$(@($ctx.Cases).Count) checks=$($allChecks.Count) failed=$($failedChecks.Count) blocked=$(@($blocked).Count)")
foreach ($case in @($ctx.Cases)) { Write-Host ("  {0,-10} {1,-8} checks={2} failed={3}" -f $case.id, $case.status, @($case.checks).Count, @($case.checks | Where-Object { -not $_.ok }).Count) }
foreach ($check in @($failedChecks)) { Write-Host ("  FAIL {0}: {1}" -f $check.name, $check.detail) }
foreach ($b in @($blocked)) { Write-Host ("  BLOCKED {0}: {1}" -f $b.stage, $b.defect.Substring(0, [Math]::Min(160, $b.defect.Length))) }
Write-Host ("evidence: " + $reportPath)
if ($overall -ne 'PASS') { exit 1 }
exit 0


