<#
.SYNOPSIS
    Offline tests for the shared unity CLI stdout parser.

.DESCRIPTION
    Uses the real byte-for-byte fixtures under fixtures\unity-cli plus synthetic rows for the
    shapes the fixtures do not cover. State stays under <lab>\test-state\cli-<stamp>.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('cli-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

$fixtures = Join-Path $PSScriptRoot 'fixtures\unity-cli'
function Get-Fixture([string] $Name) {
    return [IO.File]::ReadAllText((Join-Path $fixtures $Name), [Text.Encoding]::UTF8)
}

# Stubs keep OrchMcp.ps1 from pulling in a store; only Get-OrchMcpResultLine is exercised.
function Get-OrchUtc { return '2026-11-08T00:00:00.000Z' }
function Get-OrchLiveRepoRoot { return $labRoot }
function Write-OrchTextAtomic { param([string] $Path, [string] $Text) }
function Throw-Orch { param([int] $Code, [string] $Message) throw $Message }
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchUnityCliOutput.ps1')
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchMcp.ps1')
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchRecipeOps.ps1')
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchRecipeValidate.ps1')

function Test-RealFixtures {
    Write-Host '1: real unity CLI fixtures'
    $r = ConvertFrom-OrchUnityCliOutput -Text (Get-Fixture 'table-eval-devbuild-queued.txt')
    Check 'real dev-build: table' ($r.Format -eq 'table') $r.Format
    Check 'real dev-build: command eval' ($r.Command -eq 'eval') $r.Command
    Check 'real dev-build: success true' ($r.Success -eq $true) ([string]$r.Success)
    Check 'real dev-build: QUEUED result' (([string]$r.Result).StartsWith('QUEUED development build')) ([string]$r.Result)

    $r = ConvertFrom-OrchUnityCliOutput -Text (Get-Fixture 'table-runscript-dryrun.txt')
    Check 'real dry run: table' ($r.Format -eq 'table') $r.Format
    Check 'real dry run: run_script' ($r.Command -eq 'run_script') $r.Command
    Check 'real dry run: success true' ($r.Success -eq $true) ([string]$r.Success)
    Check 'real dry run: result is null' ($null -eq $r.Result) ([string]$r.Result)
    Check 'real dry run: compiled message' (([string]$r.Json.message).StartsWith('Compiled successfully')) ([string]$r.Json.message)

    $r = ConvertFrom-OrchUnityCliOutput -Text (Get-Fixture 'json-console-failed.json')
    Check 'real console-failed: envelope' ($r.Format -eq 'envelope') $r.Format
    Check 'real console-failed: success false' ($r.Success -eq $false) ([string]$r.Success)
    Check 'real console-failed: error is kept' (([string]$r.Error).Contains('Connection reset by server')) ([string]$r.Error)
    Check 'real console-failed: Document is the envelope' ($null -ne $r.Document -and $r.Document.success -eq $false) ([string]$r.Document.success)
    Check 'real console-failed: Document keeps errors' (([string]$r.Document.errors[0].message).Contains('Connection reset by server')) ([string]$r.Document.errors[0].message)
}

function Test-Synthetic {
    Write-Host '2: synthetic shapes'
    $r = ConvertFrom-OrchUnityCliOutput -Text 'MCP_OK x'
    Check 'synthetic bare line: format bare' ($r.Format -eq 'bare') $r.Format
    Check 'synthetic bare line: result is the line' ($r.Result -eq 'MCP_OK x') ([string]$r.Result)

    $r = ConvertFrom-OrchUnityCliOutput -Text '{"result":"x"}'
    Check 'synthetic bare JSON: format bare' ($r.Format -eq 'bare') $r.Format
    Check 'synthetic bare JSON: result x' ($r.Result -eq 'x') ([string]$r.Result)

    $envelope = '{"success":true,"command":"run_script","data":{"result":{"result":"s","diagnostics":[],"success":true}},"errors":[],"warnings":[]}'
    $r = ConvertFrom-OrchUnityCliOutput -Text $envelope
    Check 'synthetic envelope: format envelope' ($r.Format -eq 'envelope') $r.Format
    Check 'synthetic envelope: success true' ($r.Success -eq $true) ([string]$r.Success)
    Check 'synthetic envelope: drills data.result.result' ($r.Result -eq 's') ([string]$r.Result)

    $noisy = 'stderr noise before' + "`n" + $envelope + "`n" + '[warn] stderr noise after'
    $r = ConvertFrom-OrchUnityCliOutput -Text $noisy
    Check 'noisy envelope: format envelope' ($r.Format -eq 'envelope') $r.Format
    Check 'noisy envelope: Document parses' ($null -ne $r.Document -and $r.Document.command -eq 'run_script') ([string]$r.Format)

    $boom = 'Command' + "`t" + 'Success' + "`t" + 'Result' + "`t" + 'Parameters' + "`r`n" +
        'run_script' + "`t" + 'false' + "`t" + 'boom' + "`t" + '{}'
    $r = ConvertFrom-OrchUnityCliOutput -Text $boom
    Check 'synthetic table failure: success false' ($r.Success -eq $false) ([string]$r.Success)
    Check 'synthetic table failure: error is boom' ($r.Error -eq 'boom') ([string]$r.Error)

    $two = 'Command' + "`t" + 'Success' + "`t" + 'Result' + "`t" + 'Parameters' + "`r`n" +
        'eval' + "`t" + 'true' + "`t" + '{"result":"first"}' + "`t" + '{}' + "`r`n" +
        'run_script' + "`t" + 'true' + "`t" + '{"result":"second"}' + "`t" + '{}'
    $r = ConvertFrom-OrchUnityCliOutput -Text $two
    Check 'synthetic two-row table: last wins' ($r.Command -eq 'run_script' -and $r.Result -eq 'second') ([string]$r.Command + '/' + [string]$r.Result)
    Check 'synthetic two-row table: Rows.Count 2' ((@($r.Rows).Count) -eq 2) ([string](@($r.Rows).Count))

    $bom = [string][char]0xFEFF
    $bom += 'Command' + "`t" + 'Success' + "`t" + 'Result' + "`t" + 'Parameters' + "`r`n" +
        'eval' + "`t" + 'true' + "`t" + '{"result":"bom"}' + "`t" + '{}' + "`r`n"
    $r = ConvertFrom-OrchUnityCliOutput -Text $bom
    Check 'synthetic BOM+CRLF: table' ($r.Format -eq 'table') $r.Format
    Check 'synthetic BOM+CRLF: result bom' ($r.Result -eq 'bom') ([string]$r.Result)

    $banner = 'unity 6.0 banner' + "`r`n" + '[info] still banner' + "`r`n" + "`r`n" +
        'Command' + "`t" + 'Success' + "`t" + 'Result' + "`t" + 'Parameters' + "`r`n" +
        'eval' + "`t" + 'true' + "`t" + '{"result":"after-banner"}' + "`t" + '{}' + "`r`n"
    $r = ConvertFrom-OrchUnityCliOutput -Text $banner
    Check 'synthetic banner: header is found' ($r.Format -eq 'table' -and $r.Result -eq 'after-banner') ([string]$r.Format + '/' + [string]$r.Result)

    $r = ConvertFrom-OrchUnityCliOutput -Text ''
    Check 'synthetic empty: format empty' ($r.Format -eq 'empty') $r.Format
}

function Test-OldParseControl {
    Write-Host '3: old-parse negative control'
    $dev = Get-Fixture 'table-eval-devbuild-queued.txt'
    $dry = Get-Fixture 'table-runscript-dryrun.txt'
    try {
        $env:ORCH_TEST_CLI_OLD_PARSE = '1'
        $oldDev = ConvertFrom-OrchUnityCliOutput -Text $dev -TestStateRoot $StateRoot
        Check 'control dev-build: old parse is bare' ($oldDev.Format -eq 'bare') $oldDev.Format
        Check 'control dev-build: old parse loses success/QUEUED' (-not ($oldDev.Success -eq $true -and ([string]$oldDev.Result).StartsWith('QUEUED'))) ([string]$oldDev.Success + '/' + [string]$oldDev.Result)
        $oldDry = ConvertFrom-OrchUnityCliOutput -Text $dry -TestStateRoot $StateRoot
        Check 'control dry run: old parse is bare' ($oldDry.Format -eq 'bare') $oldDry.Format
        Check 'control dry run: old parse loses the null result' (-not ($oldDry.Success -eq $true -and $null -eq $oldDry.Result)) ([string]$oldDry.Success + '/' + [string]$oldDry.Result)

        $okDev = ConvertFrom-OrchUnityCliOutput -Text $dev
        Check 'control dev-build: no -TestStateRoot still parses' ($okDev.Format -eq 'table' -and $okDev.Success -eq $true -and ([string]$okDev.Result).StartsWith('QUEUED development build')) ([string]$okDev.Format + '/' + [string]$okDev.Success)
        $okDry = ConvertFrom-OrchUnityCliOutput -Text $dry
        Check 'control dry run: no -TestStateRoot still parses' ($okDry.Format -eq 'table' -and $okDry.Success -eq $true -and $null -eq $okDry.Result) ([string]$okDry.Format + '/' + [string]$okDry.Success)
    } finally {
        Remove-Item Env:\ORCH_TEST_CLI_OLD_PARSE -ErrorAction SilentlyContinue
    }
}

function Test-GetResultLine {
    Write-Host '4: Get-OrchMcpResultLine on the shared parser'
    $row = 'run_script' + "`t" + 'true' + "`t" + '{"diagnostics":[],"success":true,"result":"MCP_OK total=40","message":"Executed"}' + "`t" + '{}'
    $table = 'Command' + "`t" + 'Success' + "`t" + 'Result' + "`t" + 'Parameters' + "`r`n" + $row
    $line = Get-OrchMcpResultLine $table
    Check 'result line: table returns the MCP_OK line' ($line -eq 'MCP_OK total=40') ([string]$line)

    $line = Get-OrchMcpResultLine (Get-Fixture 'table-runscript-dryrun.txt')
    Check 'result line: dry-run fixture returns null' ($null -eq $line) ([string]$line)
}

function Test-RoutedCallers {
    Write-Host '5: routed recipe callers'
    $dev = Get-Fixture 'table-eval-devbuild-queued.txt'
    $dry = Get-Fixture 'table-runscript-dryrun.txt'
    $devResult = Get-OrchRecipeResultText $dev
    Check 'routed dev-build: Text starts QUEUED' (([string]$devResult.Text).StartsWith('QUEUED development build')) ([string]$devResult.Text)
    $dryResult = Get-OrchRecipeResultText $dry
    Check 'routed dry run: Text is empty' ($dryResult.Text -eq '') ([string]$dryResult.Text)
    $dryJson = ConvertFrom-OrchRecipeJsonText $dry
    Check 'routed dry run: Json.message compiled' (([string]$dryJson.message).StartsWith('Compiled successfully')) ([string]$dryJson.message)
    try {
        $env:ORCH_TEST_CLI_OLD_PARSE = '1'
        $oldResult = Get-OrchRecipeResultText $dev -TestStateRoot $StateRoot
        Check 'routed dev-build: old parse does not start QUEUED' (-not ([string]$oldResult.Text).StartsWith('QUEUED')) ([string]$oldResult.Text)
    } finally {
        Remove-Item Env:\ORCH_TEST_CLI_OLD_PARSE -ErrorAction SilentlyContinue
    }
}

try {
    Test-RealFixtures
    Test-Synthetic
    Test-OldParseControl
    Test-GetResultLine
    Test-RoutedCallers
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
