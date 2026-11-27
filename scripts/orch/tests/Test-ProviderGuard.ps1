# Windows PowerShell 5.1 only. Direct guard tests; no provider process or network.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$ErrorActionPreference = 'Stop'
$guard = Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchTestProviderGuard.ps1'
. $guard
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$case = Join-Path (Join-Path $repo 'test-state') ('provider-guard-case-' + [guid]::NewGuid().ToString('N'))
$testRoot = Join-Path $case 'test-state-41c9a1'
$fixtureDir = Join-Path $case 'fixtures'
$null = New-Item -ItemType Directory -Path $testRoot, $fixtureDir -Force
$fake = Join-Path $fixtureDir 'fake-provider.ps1'
[IO.File]::WriteAllText($fake, '# no-op fixture')
$fakeJs = Join-Path $fixtureDir 'fake-dsh.js'
[IO.File]::WriteAllText($fakeJs, '// no-op fixture')
$checks = @(
    [pscustomobject]@{ Name='missing executor'; Root=$testRoot; Executor=''; Expected=$false },
    [pscustomobject]@{ Name='real default bridge'; Root=$testRoot; Executor='A:\Zombera\scripts\agents\Invoke-DeepSeek.ps1'; Expected=$false },
    [pscustomobject]@{ Name='real Antigravity bridge'; Root=$testRoot; Provider='Antigravity'; Executor='A:\Zombera\scripts\agents\Invoke-Agy.ps1'; Expected=$false },
    [pscustomobject]@{ Name='named test-state escaped root'; Root=(Join-Path $testRoot '..\test-state-escaped\orch'); Executor=''; Expected=$false },
    [pscustomobject]@{ Name='explicit fake fixture'; Root=$testRoot; Executor=$fake; Expected=$true },
    [pscustomobject]@{ Name='DeepSeek DshEntry fake JS'; Root=$testRoot; Provider='DeepSeek'; Executor=$fakeJs; Expected=$true },
    [pscustomobject]@{ Name='Codex fake JS denied'; Root=$testRoot; Provider='Codex'; Executor=$fakeJs; Expected=$false },
    [pscustomobject]@{ Name='Antigravity fake JS denied'; Root=$testRoot; Provider='Antigravity'; Executor=$fakeJs; Expected=$false },
    [pscustomobject]@{ Name='ordinary production store'; Root='A:\Zombera\artifacts\orch'; Executor=''; Expected=$true },
    [pscustomobject]@{ Name='corrupt root'; Root=('bad' + [char]0); Executor=$fake; Expected=$false },
    [pscustomobject]@{ Name='missing root'; Root=''; Executor=$fake; Expected=$false },
    [pscustomobject]@{ Name='drive-relative root'; Root='C:relative\test-state'; Executor=$fake; Expected=$false },
    [pscustomobject]@{ Name='current-drive root'; Root='\relative\test-state'; Executor=$fake; Expected=$false },
    [pscustomobject]@{ Name='relative root'; Root='relative\test-state'; Executor=$fake; Expected=$false }
)
$failures = @()
foreach ($check in $checks) {
    $passed = $true
    $provider = if ($check.PSObject.Properties['Provider']) { [string]$check.Provider } else { 'DeepSeek' }
    try {
        $output = @(Assert-OrchTestProviderExecutor -Root $check.Root -Provider $provider -ExecutorPath $check.Executor)
        if ($output.Count -gt 0) { $passed = $false }
    }
    catch { $passed = $false }
    if ($passed -ne $check.Expected) { $failures += $check.Name }
}
Remove-Item -LiteralPath $case -Recurse -Force
if ($failures.Count) { throw ('provider guard failures: ' + ($failures -join ', ')) }

# Exercise the real async entry points against an unrecognized test-state suffix.
. (Join-Path $repo 'scripts\orch\OrchStore.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
$tripCase = Join-Path (Join-Path $repo 'test-state') ('provider-entry-case-' + [guid]::NewGuid().ToString('N'))
$tripRoot = Join-Path $repo 'test-state-9e6a\child'
$tripLab = Join-Path $tripCase 'lab'
$taskFile = Join-Path $tripCase 'task.md'
$null = New-Item -ItemType Directory -Path $tripLab -Force
[IO.File]::WriteAllText($taskFile, 'provider guard tripwire')
$envNames = @('ORCH_TEST_THREAD_LAUNCHER','ORCH_TEST_THREAD_CODEX_LAUNCHER','ORCH_TEST_THREAD_AGY_LAUNCHER','ORCH_THREAD_BRIDGE_PATH','ORCH_THREAD_CODEX_BRIDGE_PATH','ORCH_THREAD_AGY_BRIDGE_PATH','ORCH_REPO_ROOT')
$savedEnv = @{}
foreach ($envName in $envNames) {
    $savedEnv[$envName] = [Environment]::GetEnvironmentVariable($envName, 'Process')
    [Environment]::SetEnvironmentVariable($envName, $null, 'Process')
}
$script:guardStartCount = 0
function Start-Process { $script:guardStartCount++; throw 'TRIPWIRE_PROCESS_START' }
try {
    $deepseekError = ''; $codexError = ''; $agyError = ''
    try { $null = Invoke-OrchThreadDeepSeek -Root $tripRoot -Name 'guard-trip' -TaskFile $taskFile -Lab $tripLab }
    catch { $deepseekError = [string]$_.Exception.Message }
    try { $null = Invoke-OrchThreadCodex -Root $tripRoot -Name 'guard-trip' -TaskFile $taskFile -Lab $tripLab }
    catch { $codexError = [string]$_.Exception.Message }
    try { $null = Invoke-OrchThreadAgy -Root $tripRoot -Name 'guard-trip' -TaskFile $taskFile -Lab $tripLab }
    catch { $agyError = [string]$_.Exception.Message }
} finally {
    Remove-Item Function:\Start-Process -ErrorAction SilentlyContinue
    foreach ($envName in $envNames) { [Environment]::SetEnvironmentVariable($envName, $savedEnv[$envName], 'Process') }
}
if ($script:guardStartCount -ne 0 -or $deepseekError -notmatch 'provider guard' -or $codexError -notmatch 'provider guard' -or $agyError -notmatch 'provider guard') {
    throw "entry guard failure: starts=$script:guardStartCount DeepSeek='$deepseekError' Codex='$codexError' Antigravity='$agyError'"
}
$claudeSource = [IO.File]::ReadAllText((Join-Path $repo 'scripts\orch\OrchThreadsClaude.ps1'))
$claudeEntry = $claudeSource.Substring($claudeSource.IndexOf('function Invoke-OrchThreadClaude'))
$claudeGuardAt = $claudeEntry.IndexOf('Assert-OrchTestProviderExecutor')
$claudeStartAt = $claudeEntry.IndexOf('$null = $p.Start()')
if ($claudeGuardAt -lt 0 -or $claudeStartAt -lt 0 -or $claudeGuardAt -gt $claudeStartAt) {
    throw 'Claude entry guard is missing or occurs after Process.Start'
}

. (Join-Path $repo 'scripts\orch\OrchOllama.ps1')
$originalRequestCompat = (Get-Command Invoke-OrchOllamaRequestCompat -ErrorAction Stop).ScriptBlock
$script:ollamaRequestCount = 0
$requestMock = {
    param($Method,$Path,$Body,$TimeoutSec,$Root,$Backend,$BaseUrl)
    $script:ollamaRequestCount++
    throw 'TRIPWIRE_HTTP_REQUEST'
}.GetNewClosure()
Set-Item -Path Function:\Invoke-OrchOllamaRequestCompat -Value $requestMock
try { $ollamaError = ''; try { $null = Invoke-OrchOllamaChat -Model 'fixture-model' -Messages @() -Root $tripRoot } catch { $ollamaError = [string]$_.Exception.Message } }
finally { Set-Item -Path Function:\Invoke-OrchOllamaRequestCompat -Value $originalRequestCompat }
if ($ollamaError -notmatch 'provider guard' -or $script:ollamaRequestCount -ne 0) {
    throw "Ollama guard failure: requestCount=$script:ollamaRequestCount error='$ollamaError'"
}
Remove-Item -LiteralPath $tripCase -Recurse -Force
Write-Host ('PASS: ' + $checks.Count + ' direct cases, 2 real async entry tripwires, Claude source boundary, Ollama HTTP tripwire; Start-Process/HTTP counts=0')
