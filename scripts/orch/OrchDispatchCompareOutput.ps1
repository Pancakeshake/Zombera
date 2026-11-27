# OrchDispatchCompareOutput.ps1 - where a dispatch comparison may write.
# Contract: the real CLI writes <lab>\test-state\compare. A test process may write only
# under test-state, so a test-state -Root lands in the per-case <Root>\compare and can
# never overwrite the real folder. A test process that names a non-test-state root or
# -OutDir is refused (exit 3); it is never silently remapped to the lab folder.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Test-OrchUnderTestState)) {
    . (Join-Path $PSScriptRoot 'OrchStore.ps1')
}

function Test-OrchDispatchCompareTestProcess {
    if ($env:ORCH_TEST_COMPARE -eq '1') { return $true }
    $processVars = [Environment]::GetEnvironmentVariables('Process')
    foreach ($name in $processVars.Keys) {
        if ([string]$name -like 'ORCH_TEST_*') { return $true }
    }
    return $false
}

function Get-OrchDispatchCompareOutputRoot {
    param([string] $Root, [string] $OutDir)
    $isTest = Test-OrchDispatchCompareTestProcess
    if (-not [string]::IsNullOrWhiteSpace($OutDir)) {
        $outFull = [IO.Path]::GetFullPath($OutDir)
        if ($isTest -and -not (Test-OrchUnderTestState $outFull)) {
            $message = "compare: a test process cannot write outside test-state: $outFull"
            if ($null -ne (Get-Command Throw-Orch -ErrorAction SilentlyContinue)) { Throw-Orch 3 $message }
            throw $message
        }
        return $outFull
    }
    $rootValue = $Root
    if ([string]::IsNullOrWhiteSpace($rootValue)) { $rootValue = Get-OrchDefaultRoot }
    $rootFull = [IO.Path]::GetFullPath($rootValue)
    if (Test-OrchUnderTestState $rootFull) { return (Join-Path $rootFull 'compare') }
    if ($isTest) {
        $message = "compare: a test run needs a -Root under test-state (or a test-state -OutDir), not $rootFull"
        if ($null -ne (Get-Command Throw-Orch -ErrorAction SilentlyContinue)) { Throw-Orch 3 $message }
        throw $message
    }
    $lab = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
    return (Join-Path (Join-Path $lab 'test-state') 'compare')
}
