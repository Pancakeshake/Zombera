# Read-only resolver and boundary self-checks; never launches an executor or server.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot 'WorkflowAcceptance.Guards.ps1')
$sourceRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$caseRoot = Join-Path $sourceRoot ('test-state\workflow-guard-selftest-' + [guid]::NewGuid().ToString('N'))
$roots = Assert-WorkflowAcceptanceRoots -SourceRoot $sourceRoot -CaseRoot $caseRoot
$null = New-Item -ItemType Directory -Path (Join-Path $caseRoot 'executors') -Force
$codexFake = Join-Path $caseRoot 'executors\codex.ps1'
$deepseekFake = Join-Path $caseRoot 'executors\deepseek.ps1'
[IO.File]::WriteAllText($codexFake, '# inert fake path; this test never invokes it', (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($deepseekFake, '# inert fake path; this test never invokes it', (New-Object Text.UTF8Encoding($false)))

$script:passed = 0; $script:failed = 0
function Check([string] $Name, [bool] $Ok) {
    if ($Ok) { $script:passed++; Write-Host "  ok    $Name" }
    else { $script:failed++; Write-Host "  FAIL  $Name" }
}
function Expect-Rejection([string] $Name, [scriptblock] $Action) {
    $rejected = $false
    try { $null = & $Action } catch { $rejected = $true }
    Check $Name $rejected
}
function Get-Hashes([string[]] $RelativePaths) {
    $map = [ordered]@{}
    foreach ($rel in $RelativePaths) {
        $map[$rel] = (Get-FileHash -LiteralPath (Join-Path $sourceRoot $rel) -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    return $map
}

$envNames = @('ORCH_TEST_THREAD_CODEX_LAUNCHER','ORCH_TEST_THREAD_LAUNCHER','ORCH_THREAD_CODEX_BRIDGE_PATH','ORCH_THREAD_BRIDGE_PATH')
$saved = @{}; foreach ($name in $envNames) { $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
try {
    $sourceFiles = @('scripts\orch\OrchStore.ps1','scripts\orch\OrchThreadsCodex.ps1','scripts\orch\OrchThreadsTurns.ps1')
    $expected = Get-Hashes $sourceFiles
    $before = Get-WorkflowAcceptanceSourceIdentity -SourceRoot $sourceRoot -ExpectedSourceHashes $expected
    Expect-Rejection 'source hash mismatch is rejected before imports' {
        $bad = [ordered]@{}; foreach ($key in $expected.Keys) { $bad[$key] = ('0' * 64) }
        Get-WorkflowAcceptanceSourceIdentity -SourceRoot $sourceRoot -ExpectedSourceHashes $bad
    }

    $env:ORCH_TEST_THREAD_CODEX_LAUNCHER = $codexFake
    $env:ORCH_TEST_THREAD_LAUNCHER = $deepseekFake
    Remove-Item Env:ORCH_THREAD_CODEX_BRIDGE_PATH,Env:ORCH_THREAD_BRIDGE_PATH -ErrorAction SilentlyContinue
    . (Join-Path $sourceRoot 'scripts\orch\OrchStore.ps1')
    . (Join-Path $sourceRoot 'scripts\orch\OrchThreadsCodex.ps1')
    . (Join-Path $sourceRoot 'scripts\orch\OrchThreadsTurns.ps1')
    $after = Assert-WorkflowAcceptanceSourcesUnchanged $before
    $fakes = [ordered]@{ codex=$codexFake; deepseek=$deepseekFake }
    $resolved = Assert-WorkflowAcceptanceExecutors -CaseRoot $caseRoot -FakeExecutors $fakes
    Check 'production imports retain expected source hashes' ($before.Fingerprint -ceq $after.Fingerprint)
    Check 'both production resolvers select only their explicit inert fake paths' ($resolved.Executors.codex -eq $codexFake -and $resolved.Executors.deepseek -eq $deepseekFake)

    Remove-Item Env:ORCH_TEST_THREAD_CODEX_LAUNCHER,Env:ORCH_TEST_THREAD_LAUNCHER -ErrorAction SilentlyContinue
    Expect-Rejection 'unset Codex executor is detected without a launch' { Assert-WorkflowAcceptanceExecutors -CaseRoot $caseRoot -FakeExecutors ([ordered]@{ codex=$codexFake }) }
    Expect-Rejection 'unset DeepSeek executor fallback is detected without a launch' { Assert-WorkflowAcceptanceExecutors -CaseRoot $caseRoot -FakeExecutors ([ordered]@{ deepseek=$deepseekFake }) }

    $env:ORCH_TEST_THREAD_CODEX_LAUNCHER = $codexFake
    function Get-OrchThreadCodexBridgePath { param([string] $Root) return $codexFake }
    Expect-Rejection 'import-overridden resolver is detected before any launch' { Assert-WorkflowAcceptanceExecutors -CaseRoot $caseRoot -FakeExecutors ([ordered]@{ codex=$codexFake }) }
    . (Join-Path $sourceRoot 'scripts\orch\OrchThreadsCodex.ps1')
    Expect-Rejection 'fake executor outside case or suite allowlist is rejected' { Assert-WorkflowAcceptanceExecutors -CaseRoot $caseRoot -FakeExecutors ([ordered]@{ codex=(Join-Path $sourceRoot 'scripts\orch\OrchThreadsCodex.ps1') }) }
    Expect-Rejection 'case root outside source test-state is rejected' { Assert-WorkflowAcceptanceRoots -SourceRoot $sourceRoot -CaseRoot $PSScriptRoot }
    $base = Assert-WorkflowAcceptanceHttpBaseUri 'http://127.0.0.1:54321/'
    Check 'ephemeral private loopback server origin is accepted' ($base.Port -eq 54321)
    $target = Assert-WorkflowAcceptanceHttpTarget -BaseUri ([string]$base) -Target '/api/state'
    Check 'relative client URL remains on the owned origin' ($target.AbsolutePath -eq '/api/state')
    Expect-Rejection 'live 8790 port is rejected' { Assert-WorkflowAcceptanceHttpBaseUri 'http://127.0.0.1:8790/' }
    Expect-Rejection 'non-loopback server origin is rejected' { Assert-WorkflowAcceptanceHttpBaseUri 'http://example.test:54321/' }
    Expect-Rejection 'absolute client URL to another origin is rejected' { Assert-WorkflowAcceptanceHttpTarget -BaseUri 'http://127.0.0.1:54321/' -Target 'http://127.0.0.1:8790/api/state' }
    Check 'no executor marker or process was created by resolver checks' (-not (Test-Path -LiteralPath (Join-Path $caseRoot 'executors\launched.txt')))
} finally {
    foreach ($name in $envNames) { [Environment]::SetEnvironmentVariable($name, [string]$saved[$name], 'Process') }
}

Write-Host ("workflow acceptance guards: {0} passed, {1} failed" -f $script:passed, $script:failed)
if ($script:failed -gt 0) { exit 1 }
