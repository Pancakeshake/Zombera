# Validate-Corpus.ps1 - build, prove the control FAILS, then validate the real corpus.
#
# Exit codes: 0 = clean corpus, 7 = corpus has ERRORs, 3 = could not run / control did not fail.
# Only a clean real corpus (exit 0) produces artifacts/npc-dialogue/p1/lines.merged.json + .sha256.
param(
    [switch]$SelfTest
)

$ErrorActionPreference = 'Stop'

$here = $PSScriptRoot
$wt = (Resolve-Path (Join-Path $here '..\..')).Path
$project = Join-Path $here 'validator\NpcLineValidator.csproj'
$dll = Join-Path $here 'validator\bin\Release\net10.0\NpcLineValidator.dll'
$deny = Join-Path $here 'validator\denylist.txt'
$raw = Join-Path $here 'corpus\raw'
$control = Join-Path $here 'corpus\control'
$out = Join-Path $wt 'artifacts\npc-dialogue\p1'
$controlOut = Join-Path $out 'control'
$merged = Join-Path $out 'lines.merged.json'
$sha = Join-Path $out 'lines.merged.sha256'

function Stop-Run([string]$message) {
    [Console]::Error.WriteLine("Validate-Corpus: $message")
    exit 3
}

Write-Host "== build =="
& dotnet build $project -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { Stop-Run "build failed (exit $LASTEXITCODE)" }

if ($SelfTest) {
    Write-Host "== selftest =="
    & dotnet $dll --selftest --denylist $deny
    exit $LASTEXITCODE
}

# A stale merge from an earlier clean run must not survive a failing run.
if (Test-Path -LiteralPath $merged) { Remove-Item -LiteralPath $merged -Force }
if (Test-Path -LiteralPath $sha) { Remove-Item -LiteralPath $sha -Force }

Write-Host "== control corpus (must fail with 7) =="
& dotnet $dll --input $control --out $controlOut --denylist $deny
$controlExit = $LASTEXITCODE
if ($controlExit -ne 7) { Stop-Run "control did not fail (exit $controlExit, expected 7)" }

$controlReport = Get-Content -LiteralPath (Join-Path $controlOut 'validate.json') -Raw | ConvertFrom-Json
$hit = @{}
foreach ($violation in $controlReport.violations) { $hit[$violation.rule] = $true }
$missing = @()
for ($n = 1; $n -le 12; $n++) {
    $rule = 'R{0:D2}' -f $n
    if (-not $hit.ContainsKey($rule)) { $missing += $rule }
}
if ($missing.Count -gt 0) {
    Stop-Run "control did not report $($missing -join ', ')"
}

Write-Host "== real corpus =="
& dotnet $dll --input $raw --out $out --denylist $deny
$realExit = $LASTEXITCODE
if ($realExit -eq 0) {
    Write-Host "== merge (clean corpus) =="
    & dotnet $dll --input $raw --merge $merged --sha $sha --denylist $deny
    if ($LASTEXITCODE -ne 0) { Stop-Run "merge failed (exit $LASTEXITCODE)" }
} elseif ($realExit -ne 7) {
    Stop-Run "real corpus run could not complete (exit $realExit)"
}

exit $realExit
