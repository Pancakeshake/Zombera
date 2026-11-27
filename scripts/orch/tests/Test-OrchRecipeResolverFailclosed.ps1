<#
.SYNOPSIS
    Static-ish fail-closed resolver test with a throwing production tripwire.
.DESCRIPTION
    No installed binary is launched. Get-Command is overridden to throw if production resolution is
    reached; a test-state root must refuse before that, and a validated fake must resolve directly.
#>
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$case = Join-Path $testState ('resolver-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $case -Force
$fake = Join-Path $case 'fake.ps1'
[IO.File]::WriteAllText($fake, '# fake', (New-Object Text.UTF8Encoding($false)))

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipePaths.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeProcess.ps1')
# The module's $PSScriptRoot is the caller's tests folder when dot-sourced; pin the real root.
function Get-OrchRecipeTestStateRoot { return $testState }
function Get-Command { param([string] $Name, [string] $CommandType) throw 'PRODUCTION_RESOLVER_TOUCHED' }
$script:passes = 0; $script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
$unity = [pscustomobject]@{ kind = 'unity'; id = 'unity.editor-version' }
$blender = [pscustomobject]@{ kind = 'blender'; id = 'blender.fbx-audit' }
foreach ($recipe in @($unity, $blender)) {
    $message = ''
    try { $null = Resolve-OrchRecipeExecutable -Recipe $recipe -TestExecutorPath '' -StateRoot $case }
    catch { $message = $_.Exception.Message }
    Check "$($recipe.kind) test-state without fake refuses before production" ($message -match 'requires an explicit -TestExecutorPath') $message
    Check "$($recipe.kind) did not touch production resolver" ($message -notmatch 'PRODUCTION_RESOLVER_TOUCHED') $message
    $resolved = Resolve-OrchRecipeExecutable -Recipe $recipe -TestExecutorPath $fake -StateRoot $case
    Check "$($recipe.kind) validated fake resolves directly" ([IO.Path]::GetFullPath($resolved) -eq [IO.Path]::GetFullPath($fake)) $resolved
}
$message = ''
try { $null = Resolve-OrchRecipeExecutable -Recipe $unity -TestExecutorPath $fake -StateRoot (Join-Path $labRoot 'artifacts') }
catch { $message = $_.Exception.Message }
Check 'fake cannot redirect a non-test-state root' ($message -match 'only with an ownlab test-state root') $message
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $case"
if ($script:failures -gt 0) { exit 1 }
exit 0
