<#
  Run-All.ps1 -- the UMA-zombies offline gate.

  Runs, in order:
    compile  tools\offline\compile\Build-Offline.ps1   (baseline vs ours, dotnet build)
    tests    tools\offline\uma-tests\Zombera.UmaZombieTests.csproj (dotnet test / NUnit)
    lint     tools\offline\lint\run-lint.ps1           (AGENTS.md rules)
    audit    tools\offline\audit\run-audit.ps1         (spawn-guard audit)

  Prints exactly one line per tool and exits non-zero if any tool fails.
  Full output of each tool is written to tools\offline\out\<tool>.log.
#>
[CmdletBinding()]
param(
    # Defaults to this worktree; computed after binding because $PSScriptRoot is not set
    # yet while an advanced script's parameter defaults are evaluated (Windows PowerShell 5.1).
    [string]$Root,
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Root)) { $Root = Join-Path $PSScriptRoot '..\..' }
$Root = (Resolve-Path -Path $Root).Path
$outDir = Join-Path $PSScriptRoot 'out'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

function Invoke-OfflineTool {
    param(
        [string]$Name,
        [string]$FilePath,
        [string[]]$Arguments
    )

    $log = Join-Path $outDir ($Name + '.log')
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    # Native stderr (git/dotnet warnings) must be captured, not promoted to a terminating
    # error by the caller's $ErrorActionPreference = 'Stop'.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $FilePath @Arguments 2>&1
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previous
    }
    $watch.Stop()
    $text = ($output | ForEach-Object { "$_" }) -join "`n"
    Set-Content -LiteralPath $log -Value $text -Encoding UTF8
    return [pscustomobject]@{
        Name    = $Name
        Code    = $code
        Output  = $text
        Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1)
    }
}

$failures = 0

# ---------------------------------------------------------------- compile
$compileScript = Join-Path $PSScriptRoot 'compile\Build-Offline.ps1'
$compile = Invoke-OfflineTool 'compile' 'powershell' @(
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $compileScript,
    '-Worktree', $Root, '-Only', 'all', '-LiveRoot', 'A:\Zombera'
)
if ($compile.Code -eq 0) {
    Write-Host ("compile OK   {0}s" -f $compile.Seconds)
} else {
    Write-Host ("compile FAIL {0}s (exit {1})" -f $compile.Seconds, $compile.Code)
    $failures++
}

# ------------------------------------------------------------------ tests
$testProject = Join-Path $PSScriptRoot 'uma-tests\Zombera.UmaZombieTests.csproj'
$tests = Invoke-OfflineTool 'tests' 'dotnet' @(
    'test', $testProject, '--nologo', '-v', 'q', '-c', $Configuration
)
$passed = 0
$failed = 0
$summary = [regex]::Match($tests.Output, 'Failed:\s*(\d+),\s*Passed:\s*(\d+)')
if ($summary.Success) {
    $failed = [int]$summary.Groups[1].Value
    $passed = [int]$summary.Groups[2].Value
}
if ($tests.Code -ne 0) {
    Write-Host ("tests {0} passed {1} failed {2}s (exit {3})" -f $passed, $failed, $tests.Seconds, $tests.Code)
    $failures++
} else {
    Write-Host ("tests {0} passed {1} failed {2}s" -f $passed, $failed, $tests.Seconds)
}

# ------------------------------------------------------------------- lint
$lintScript = Join-Path $PSScriptRoot 'lint\run-lint.ps1'
$lint = Invoke-OfflineTool 'lint' 'powershell' @(
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $lintScript, '-Root', $Root
)
$lintCounts = @{ BUG = 0; RISK = 0; NOTE = 0; LEGACY = 0 }
foreach ($match in [regex]::Matches($lint.Output, '(?m)^\s*(BUG|RISK|NOTE|LEGACY)\s+(\d+)\s*$')) {
    $lintCounts[$match.Groups[1].Value] = [int]$match.Groups[2].Value
}
if ($lint.Code -ne 0 -or $lintCounts.BUG -gt 0) {
    Write-Host ("lint FAIL BUG={0} RISK={1} NOTE={2} {3}s (exit {4})" -f $lintCounts.BUG, $lintCounts.RISK, $lintCounts.NOTE, $lint.Seconds, $lint.Code)
    $failures++
} else {
    Write-Host ("lint OK BUG={0} RISK={1} NOTE={2} LEGACY={3} {4}s" -f $lintCounts.BUG, $lintCounts.RISK, $lintCounts.NOTE, $lintCounts.LEGACY, $lint.Seconds)
}

# ------------------------------------------------------------------ audit
$auditScript = Join-Path $PSScriptRoot 'audit\run-audit.ps1'
$audit = Invoke-OfflineTool 'audit' 'powershell' @(
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $auditScript, '-Root', $Root
)
$guarded = 0
$unguarded = 0
$unsure = 0
$auditSummary = [regex]::Match($audit.Output, 'GUARDED=(\d+)\s+COVERED=(\d+)\s+UNGUARDED=(\d+)\s+UNSURE=(\d+)')
if ($auditSummary.Success) {
    $guarded = [int]$auditSummary.Groups[1].Value
    $unguarded = [int]$auditSummary.Groups[3].Value
    $unsure = [int]$auditSummary.Groups[4].Value
}
if ($audit.Code -ne 0) {
    Write-Host ("audit FAIL GUARDED={0} UNGUARDED={1} UNSURE={2} {3}s (exit {4})" -f $guarded, $unguarded, $unsure, $audit.Seconds, $audit.Code)
    $failures++
} else {
    Write-Host ("audit OK GUARDED={0} UNGUARDED={1} UNSURE={2} {3}s" -f $guarded, $unguarded, $unsure, $audit.Seconds)
}

if ($failures -gt 0) { exit 1 }
exit 0
