# Windows PowerShell 5.1. Cache persistence must not turn already-read chats into unavailable.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$caseRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-cache-failure-' + [guid]::NewGuid().ToString('N'))
$sessions = Join-Path $caseRoot 'sessions\acct\org'
$projects = Join-Path $caseRoot 'projects'
$state = Join-Path $caseRoot 'state'
$usage = Join-Path $state 'usage'
foreach ($path in @($sessions,$projects,$usage)) { $null = [IO.Directory]::CreateDirectory($path) }
. (Join-Path $labRoot 'scripts\orch\OrchChats.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatView.ps1')
$script:passes = 0; $script:failures = 0; $script:logged = @()
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host ('PASS ' + $Name) }
    else { $script:failures++; Write-Host ('FAIL ' + $Name + ' ' + $Detail) }
}
function Add-OrchUsageLog([string] $Root, [string] $Text) { $script:logged += $Text }
function Write-Json([string] $Path, $Value) {
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
}

$oldSessions = $env:ORCH_TEST_CHATS_SESSIONS_ROOT
$oldProjects = $env:ORCH_TEST_CHATS_PROJECTS_ROOT
$env:ORCH_TEST_CHATS_SESSIONS_ROOT = $sessions
$env:ORCH_TEST_CHATS_PROJECTS_ROOT = $projects
$now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
$session = [ordered]@{
    sessionId='local_cachefixture'; cliSessionId='cli-cachefixture'; title='cache write fixture'
    branch='fixture'; cwd='A:\Zombera'; originCwd='A:\Zombera'; worktreeName='cachefixture'
    isArchived=$false; createdAt=$now; lastActivityAt=$now; lastTurnEdgeAt=$now; latestUserFrameAt=$now
    completedTurns=1; model='fixture'; postTurnSummary=[ordered]@{ status_detail='ready'; needs_action='' }
    lastTurnReport='ready'; interruptedAwaitingPerson=''; spawnedFrom=[ordered]@{ sessionId=''; title='' }
}
Write-Json (Join-Path $sessions 'local_cachefixture.json') $session
$cachePath = Join-Path $usage 'chats-cache.json'
$goodCache = '{"version":1,"sessions":{},"transcripts":{}}'
[IO.File]::WriteAllText($cachePath, $goodCache, (New-Object Text.UTF8Encoding($false)))
$cacheBefore = [IO.File]::ReadAllText($cachePath)

$originalSave = (Get-Command Save-OrchChatRowsCache -ErrorAction Stop).ScriptBlock
function Save-OrchChatRowsCache { throw (New-Object IO.IOException 'synthetic cache replace lock') }
$view = Get-OrchUsageChatViewResult -Root $state
Check 'cache replace failure preserves freshly read row' (@($view.rows).Count -eq 1 -and [string]$view.rows[0].title -eq 'cache write fixture') "rows=$(@($view.rows).Count)"
Check 'cache replace failure does not set chatsError' ([string]::IsNullOrWhiteSpace([string]$view.error)) ([string]$view.error)
Check 'cache replace failure emits a warning through usage logging' (@($script:logged | Where-Object { $_ -match '^chat cache write failed; freshly read rows retained$' }).Count -eq 1) ($script:logged -join ';')
Check 'failed cache write leaves the prior cache untouched' ([IO.File]::ReadAllText($cachePath) -ceq $cacheBefore) ''

Set-Item -Path Function:Save-OrchChatRowsCache -Value $originalSave
$transcriptDir = Join-Path $projects 'A--Zombera--claude-worktrees-cachefixture'
$null = [IO.Directory]::CreateDirectory($transcriptDir)
[IO.File]::WriteAllText((Join-Path $transcriptDir 'cli-cachefixture.jsonl'), '{"type":"user"}', (New-Object Text.UTF8Encoding($false)))
function Read-OrchChatTranscriptRecord { param([string] $Path,$Cache) throw (New-Object IO.IOException 'synthetic transcript read failure') }
$readFailure = Get-OrchUsageChatViewResult -Root $state
Check 'source transcript read failure remains unavailable' (@($readFailure.rows).Count -eq 0 -and -not [string]::IsNullOrWhiteSpace([string]$readFailure.error)) "rows=$(@($readFailure.rows).Count) errorPresent=$(-not [string]::IsNullOrWhiteSpace([string]$readFailure.error))"
Check 'source read failure keeps its visible unavailable diagnostic' (@($script:logged | Where-Object { $_ -like 'chats unavailable:*synthetic transcript read failure*' }).Count -eq 1) ''

$env:ORCH_TEST_CHATS_SESSIONS_ROOT = $oldSessions
$env:ORCH_TEST_CHATS_PROJECTS_ROOT = $oldProjects
Write-Host ("chat cache write failure: {0} passed, {1} failed" -f $script:passes,$script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
