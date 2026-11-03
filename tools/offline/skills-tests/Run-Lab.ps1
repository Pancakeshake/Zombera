param(
    [string]$Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -Path $Root).Path
$lab = $PSScriptRoot
$outRoot = Join-Path $lab 'out'
$baseline = Join-Path $outRoot 'baseline'
$fixtures = Join-Path $lab 'fixtures'
$dayOneProject = Join-Path $lab 'dayone\DayOneDump.csproj'
$testProject = Join-Path $lab 'Zombera.SkillsTests.csproj'
$tar = Join-Path $env:SystemRoot 'System32\tar.exe'
if (-not (Test-Path $tar)) { $tar = 'tar' }

function Stop-Lab([string]$message)
{
    Write-Host "FAIL: $message"
    exit 1
}

New-Item -ItemType Directory -Force -Path $outRoot | Out-Null

# ── 1. DayOne at f92de5daa and this tree: its lines in order, every extra line declared ───────
$expectedBaseline = [System.IO.Path]::GetFullPath((Join-Path $lab 'out\baseline'))
$resolvedBaseline = [System.IO.Path]::GetFullPath($baseline)
if ($resolvedBaseline -ne $expectedBaseline) { Stop-Lab "refusing to clean unexpected baseline path $resolvedBaseline" }
if (Test-Path $baseline) { Remove-Item -Recurse -Force $baseline }
New-Item -ItemType Directory -Force -Path $baseline | Out-Null

$archive = Join-Path $baseline 'baseline.tar'
$sourcePaths = @(
    'Assets/01_Game/03_Characters/Stats',
    'Assets/01_Game/00_Framework/Core/Skills',
    'Assets/01_Game/00_Framework/Core/Population',
    'Assets/01_Game/01_Core/Systems/SaveData',
    'Assets/01_Game/02_World/SaveIntegration/PlayerSaveProvider.Stats.cs',
    'Assets/01_Game/02_World/Population/Scripts/Model/PopulationIds.cs'
)
& git -C $root archive --format=tar -o $archive f92de5daa -- $sourcePaths
if ($LASTEXITCODE -ne 0) { Stop-Lab 'git archive f92de5daa failed' }
& $tar -xf $archive -C $baseline
if ($LASTEXITCODE -ne 0) { Stop-Lab 'baseline tar extraction failed' }
Remove-Item -Force $archive

$baselineOut = Join-Path $outRoot 'dayone-baseline.txt'
$currentOut = Join-Path $outRoot 'dayone-current.txt'
$baselineBin = Join-Path $outRoot 'dayone-baseline-bin'
$baselineObj = Join-Path $outRoot 'dayone-baseline-obj'
$currentBin = Join-Path $outRoot 'dayone-current-bin'
$currentObj = Join-Path $outRoot 'dayone-current-obj'
$baselineLog = Join-Path $outRoot 'dayone-baseline-build.log'
$currentLog = Join-Path $outRoot 'dayone-current-build.log'

& dotnet build $dayOneProject -c Release -v:q `
    "-p:SkillsSourceRoot=$baseline" "-p:BaseOutputPath=$baselineBin\" "-p:BaseIntermediateOutputPath=$baselineObj\" `
    > $baselineLog 2>&1
if ($LASTEXITCODE -ne 0) { Get-Content $baselineLog | Write-Host; Stop-Lab 'baseline DayOne did not build' }
$baselineDll = Join-Path $baselineBin 'Release\net10.0\DayOneDump.dll'
& dotnet $baselineDll $fixtures > $baselineOut
if ($LASTEXITCODE -ne 0) { Stop-Lab 'baseline DayOne did not run' }

& dotnet build $dayOneProject -c Release -v:q `
    "-p:SkillsSourceRoot=$root" "-p:BaseOutputPath=$currentBin\" "-p:BaseIntermediateOutputPath=$currentObj\" `
    > $currentLog 2>&1
if ($LASTEXITCODE -ne 0) { Get-Content $currentLog | Write-Host; Stop-Lab 'current DayOne did not build' }
$currentDll = Join-Path $currentBin 'Release\net10.0\DayOneDump.dll'
& dotnet $currentDll $fixtures > $currentOut
if ($LASTEXITCODE -ne 0) { Stop-Lab 'current DayOne did not run' }

$baselineLines = @(Get-Content -LiteralPath $baselineOut)
$currentLines = @(Get-Content -LiteralPath $currentOut)
$additionsPath = Join-Path $lab 'dayone\additions.txt'
if (-not (Test-Path -LiteralPath $additionsPath)) { Stop-Lab "missing additions file $additionsPath" }
$declaredLines = @(Get-Content -LiteralPath $additionsPath)
$replacementsPath = Join-Path $lab 'dayone\replacements.txt'
if (-not (Test-Path -LiteralPath $replacementsPath)) { Stop-Lab "missing replacements file $replacementsPath" }
$replacementLines = @(Get-Content -LiteralPath $replacementsPath | Where-Object { $_.Length -gt 0 })

# Each declared line replaces one baseline line before the in-order check.
$replacementMap = [System.Collections.Generic.Dictionary[string,string]]::new([System.StringComparer]::Ordinal)
foreach ($declaration in $replacementLines)
{
    $parts = $declaration -split "`t", 2
    if ($parts.Count -ne 2) { Stop-Lab "replacements.txt is stale: '$declaration' has no tab" }

    $from = $parts[0]
    $hits = @($baselineLines | Where-Object { [string]::Equals($_, $from, [System.StringComparison]::Ordinal) })
    if ($hits.Count -ne 1)
    {
        Stop-Lab "replacements.txt is stale: '$from' is in the baseline $($hits.Count) times"
    }
    if ($replacementMap.ContainsKey($from)) { Stop-Lab "replacements.txt is stale: '$from' is declared twice" }
    $replacementMap[$from] = $parts[1]
}

$replacedBaselineLines = [System.Collections.Generic.List[string]]::new()
foreach ($line in $baselineLines)
{
    if ($replacementMap.ContainsKey($line)) { $replacedBaselineLines.Add($replacementMap[$line]) }
    else { $replacedBaselineLines.Add($line) }
}

# The baseline commit never moves, so its lines must still appear in the current dump, in order.
$addedLines = [System.Collections.Generic.List[string]]::new()
$baselineIndex = 0
foreach ($line in $currentLines)
{
    if ($baselineIndex -lt $replacedBaselineLines.Count -and
        [string]::Equals($line, $replacedBaselineLines[$baselineIndex], [System.StringComparison]::Ordinal))
    {
        $baselineIndex++
        continue
    }

    $addedLines.Add($line)
}
if ($baselineIndex -ne $replacedBaselineLines.Count)
{
    Stop-Lab "baseline line $($baselineIndex + 1) is missing or out of order: '$($replacedBaselineLines[$baselineIndex])'"
}

# Both ways: every line that is not in the baseline is declared, and every declared line is dumped once.
$remainingAdded = [System.Collections.Generic.List[string]]::new()
foreach ($line in $addedLines) { $remainingAdded.Add($line) }
foreach ($declared in $declaredLines)
{
    $index = $remainingAdded.IndexOf($declared)
    if ($index -lt 0) { Stop-Lab "additions.txt is stale: '$declared' is not in the current dump" }
    $remainingAdded.RemoveAt($index)
}
if ($remainingAdded.Count -gt 0)
{
    Stop-Lab "undeclared line in the current dump: '$($remainingAdded[0])'"
}

Write-Host "[1/4] dayone $($baselineLines.Count) baseline ($($replacementLines.Count) replaced) + $($declaredLines.Count) declared = $($currentLines.Count) lines"

# ── 2. Offline tests ───────────────────────────────────────────────────────────────────────────
$testResults = Join-Path $outRoot 'test-results'
$rollResults = Join-Path $outRoot 'roll-results'
$testLog = Join-Path $outRoot 'dotnet-test.log'
$rollLog = Join-Path $outRoot 'dotnet-roll.log'
New-Item -ItemType Directory -Force -Path $testResults | Out-Null

& dotnet test $testProject -c Release --nologo --results-directory $testResults `
    --logger "trx;LogFileName=skills.trx" > $testLog 2>&1
$testExit = $LASTEXITCODE
$trx = Join-Path $testResults 'skills.trx'
if (-not (Test-Path $trx))
{
    Get-Content $testLog | Write-Host
    Stop-Lab 'dotnet test produced no TRX result file'
}
$summary = ([xml](Get-Content -Raw -LiteralPath $trx)).TestRun.ResultSummary.Counters
if ($testExit -ne 0 -or [int]$summary.failed -ne 0)
{
    Get-Content $testLog | Write-Host
    Stop-Lab 'offline test run failed'
}
Write-Host "[2/4] tests passed=$($summary.passed) failed=$($summary.failed)"

# ── 3. Frozen raw roll hash ───────────────────────────────────────────────────────────────────
New-Item -ItemType Directory -Force -Path $rollResults | Out-Null
& dotnet test $testProject -c Release --nologo --no-build --results-directory $rollResults `
    --filter "FullyQualifiedName~RollHashIsFrozenAcrossTheTableAppend" `
    --logger "trx;LogFileName=roll.trx" > $rollLog 2>&1
$rollExit = $LASTEXITCODE
$rollTrx = Join-Path $rollResults 'roll.trx'
if (-not (Test-Path $rollTrx))
{
    Get-Content $rollLog | Write-Host
    Stop-Lab 'roll test produced no TRX result file'
}
$rollSummary = ([xml](Get-Content -Raw -LiteralPath $rollTrx)).TestRun.ResultSummary.Counters
if ($rollExit -ne 0 -or [int]$rollSummary.failed -ne 0)
{
    Get-Content $rollLog | Write-Host
    Stop-Lab 'person-roll hash changed'
}

Write-Host "[3/4] roll check passed"

# ── 4. Changed .cs files stay below 500 lines ─────────────────────────────────────────────────
# By commit subject, not a diff against the baseline: a rebase brings in other chats' files.
$changed = @(& git -C $root log --grep='^Skills S' --name-only --format= f92de5daa..HEAD -- '*.cs')
$changed += @(& git -C $root diff --name-only HEAD -- '*.cs')
$untracked = @(& git -C $root ls-files --others --exclude-standard -- '*.cs')
$files = @($changed + $untracked | Sort-Object -Unique)
$tooLong = @()
foreach ($relative in $files)
{
    $path = Join-Path $root $relative
    if (-not (Test-Path -LiteralPath $path)) { continue }
    $count = (Get-Content -LiteralPath $path).Count
    if ($count -ge 500) { $tooLong += "$relative ($count lines)" }
}
if ($tooLong.Count -gt 0) { Stop-Lab ("over 500 lines: " + ($tooLong -join '; ')) }
Write-Host "[4/4] line-count ok $($files.Count) files"
exit 0
