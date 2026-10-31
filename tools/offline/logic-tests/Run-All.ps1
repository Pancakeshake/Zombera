<#
  Run-All.ps1 -- run every no-Unity logic suite and print a single gate line.
  Windows PowerShell 5.1 compatible. Native stderr is captured, never promoted.
#>
[CmdletBinding()]
param(
    [string]$Suite
)

$ErrorActionPreference = 'Stop'
$ArtifactsDir = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..\artifacts\offline-tests'))

function Get-Suites {
    param([string]$Name)

    $items = @()
    foreach ($dir in @(Get-ChildItem -LiteralPath $PSScriptRoot -Directory)) {
        if ($Name -and $dir.Name -ne $Name) { continue }
        $projects = @(Get-ChildItem -LiteralPath $dir.FullName -Filter '*.csproj' -File -ErrorAction SilentlyContinue)
        if ($projects.Count -eq 0) { continue }
        if ($projects.Count -gt 1) { throw "Suite '$($dir.Name)' contains more than one csproj." }
        $items += [pscustomobject]@{ Name = $dir.Name; Project = $projects[0].FullName }
    }
    return $items
}

function Invoke-Dotnet {
    param([string[]]$Arguments)

    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        # One compile at a time across all suites and agents: the machine is shared with Unity play slots.
        $gate = New-Object System.Threading.Mutex($false, 'Global\ZomberaLogicTestsDotnet')
        try {
            try { [void]$gate.WaitOne() } catch [System.Threading.AbandonedMutexException] { }
            $raw = & dotnet @Arguments -m:1 -nodeReuse:false 2>&1
            $code = $LASTEXITCODE
        } finally {
            $gate.ReleaseMutex()
            $gate.Dispose()
        }
    } finally {
        $ErrorActionPreference = $previous
    }
    return [pscustomobject]@{
        Code   = $code
        Output = @($raw | ForEach-Object { [string]$_ })
    }
}

function Get-TrxSummary {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) { return $null }

    try {
        $doc = New-Object System.Xml.XmlDocument
        $doc.Load($Path)
        $ns = New-Object System.Xml.XmlNamespaceManager -ArgumentList $doc.NameTable
        $ns.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
        $nodes = $doc.SelectNodes('//t:UnitTestResult', $ns)
    } catch {
        return $null
    }

    $passed = 0
    $failed = 0
    $skipped = 0
    $passedNames = @()
    $failedNames = @()
    foreach ($node in $nodes) {
        $outcome = $node.GetAttribute('outcome')
        if ($outcome -eq 'Passed') {
            $passed++
            $passedNames += $node.GetAttribute('testName')
        } elseif ($outcome -eq 'Failed' -or $outcome -eq 'Error' -or $outcome -eq 'Timeout' -or $outcome -eq 'Aborted') {
            $failed++
            $failedNames += $node.GetAttribute('testName')
        } else {
            $skipped++
        }
    }

    return [pscustomobject]@{
        Passed      = $passed
        Failed      = $failed
        Skipped     = $skipped
        PassedNames = $passedNames
        FailedNames = $failedNames
    }
}

function Get-FirstBuildError {
    param([string[]]$Lines)

    foreach ($line in $Lines) {
        if ($line -match '(?i)\berror\s+[A-Za-z]+\d+') { return $line.Trim() }
    }
    foreach ($line in $Lines) {
        if ($line -match '(?i)\berror\b') { return $line.Trim() }
    }
    return 'build failed (no compiler error line found)'
}

function Format-Seconds {
    param([double]$Seconds)

    return $Seconds.ToString('0.0', [System.Globalization.CultureInfo]::InvariantCulture) + 's'
}

$suiteSpecs = @(Get-Suites -Name $Suite)
if ($Suite -and $suiteSpecs.Count -eq 0) { throw "No suite named '$Suite' was found." }

$records = @()
$totalPass = 0
$totalFail = 0
$totalKnownBug = 0
$totalSkip = 0

foreach ($spec in $suiteSpecs) {
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $resultsDir = Join-Path (Join-Path $PSScriptRoot 'out') $spec.Name
    New-Item -ItemType Directory -Force -Path $resultsDir | Out-Null

    $trx = Join-Path $resultsDir ($spec.Name + '.trx')
    $knownTrx = Join-Path $resultsDir ($spec.Name + '.knownbug.trx')
    Remove-Item -LiteralPath $trx, $knownTrx -Force -ErrorAction SilentlyContinue

    $testArgs = @(
        'test', $spec.Project,
        '--nologo', '-v', 'q',
        '--logger', ('trx;LogFileName={0}.trx' -f $spec.Name),
        '--results-directory', $resultsDir,
        '--filter', 'TestCategory!=KnownBug'
    )
    $run = Invoke-Dotnet -Arguments $testArgs
    $summary = Get-TrxSummary -Path $trx

    if ($null -eq $summary) {
        $watch.Stop()
        $errorLine = Get-FirstBuildError -Lines $run.Output
        Write-Host ('{0} pass=0 fail=1 knownBug=0 skip=0 build-error={1} {2}' -f $spec.Name, $errorLine, (Format-Seconds $watch.Elapsed.TotalSeconds))
        $records += [pscustomobject]@{
            name = $spec.Name; pass = 0; fail = 1; knownBug = 0; skip = 0
            fixed = @(); seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1); buildError = $errorLine
        }
        $totalFail++
        continue
    }

    $knownArgs = @(
        'test', $spec.Project,
        '--nologo', '-v', 'q', '--no-build',
        '--logger', ('trx;LogFileName={0}.knownbug.trx' -f $spec.Name),
        '--results-directory', $resultsDir,
        '--filter', 'TestCategory=KnownBug'
    )
    Invoke-Dotnet -Arguments $knownArgs | Out-Null
    $knownSummary = Get-TrxSummary -Path $knownTrx

    $fixed = @()
    $knownPassed = 0
    $knownFailed = 0
    $knownSkipped = 0
    if ($null -ne $knownSummary) {
        $fixed = @($knownSummary.PassedNames)
        $knownPassed = $knownSummary.Passed
        $knownFailed = $knownSummary.Failed
        $knownSkipped = $knownSummary.Skipped
    }

    $pass = $summary.Passed + $knownPassed
    $fail = $summary.Failed
    $skip = $summary.Skipped + $knownSkipped
    $watch.Stop()

    $fixedText = ''
    if ($fixed.Count -gt 0) { $fixedText = ' fixed=' + ($fixed -join ',') }
    Write-Host ('{0} pass={1} fail={2} knownBug={3} skip={4}{5} {6}' -f $spec.Name, $pass, $fail, $knownFailed, $skip, $fixedText, (Format-Seconds $watch.Elapsed.TotalSeconds))

    $records += [pscustomobject]@{
        name = $spec.Name; pass = $pass; fail = $fail; knownBug = $knownFailed; skip = $skip
        fixed = $fixed; seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1); buildError = $null
    }
    $totalPass += $pass
    $totalFail += $fail
    $totalKnownBug += $knownFailed
    $totalSkip += $skip
}

$verdict = 'PASS'
if ($totalFail -gt 0) { $verdict = 'FAIL' }

$payload = [ordered]@{
    generatedAt = (Get-Date).ToString('o')
    suites      = $records
    totals      = [ordered]@{
        suites = $records.Count; pass = $totalPass; fail = $totalFail
        knownBug = $totalKnownBug; skip = $totalSkip; verdict = $verdict
    }
}
New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null
$payload | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $ArtifactsDir 'last-run.json') -Encoding UTF8

Write-Host ('LOGIC-TESTS suites={0} pass={1} fail={2} knownBug={3} skip={4} verdict={5}' -f $records.Count, $totalPass, $totalFail, $totalKnownBug, $totalSkip, $verdict)
if ($verdict -eq 'FAIL') { exit 1 }
exit 0
