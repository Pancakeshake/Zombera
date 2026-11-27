# Test-ProcessTreeLint.ps1 - no script may walk a process tree by parent id outside the
# one helper and the read-only liveness allow-list. Windows PowerShell 5.1 only.
# The must-detect injects the old Stop-OwnTree under test-state and expects file:line.
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('tree-lint-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force

$script:passes = 0
$script:failures = 0
$script:mustDetects = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}

# A file reads a tree by parent id when it names the parent field. The helper is the only
# writer; OrchUsageLive.ps1 only reads liveness.
function Get-ProcessTreeLintViolations([string[]] $Files) {
    $token = 'Parent' + 'ProcessId'
    $violations = @()
    foreach ($file in @($Files)) {
        if ([string]::IsNullOrWhiteSpace($file) -or -not [IO.File]::Exists($file)) { continue }
        $name = [IO.Path]::GetFileName($file)
        if ($name -ieq 'OrchProcessTree.ps1') { continue }
        if ($name -ieq 'OrchUsageLive.ps1') { continue }
        $lineNo = 0
        foreach ($line in [IO.File]::ReadLines($file)) {
            $lineNo++
            if ($line.IndexOf($token, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $violations += [pscustomobject]@{ File = $file; Line = $lineNo; Text = $line.Trim() }
            }
        }
    }
    return @($violations)
}

Write-Host "`n[lab-scripts]"
$scanRoots = @(
    (Join-Path $labRoot 'scripts\orch'),
    (Join-Path $labRoot 'scripts\agents')
)
$files = @()
foreach ($scanRoot in $scanRoots) {
    $files += @(Get-ChildItem -LiteralPath $scanRoot -Recurse -File -Filter '*.ps1' -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
}
$violations = @(Get-ProcessTreeLintViolations $files)
$detail = (@($violations | ForEach-Object { "$($_.File):$($_.Line) $($_.Text)" }) -join ' | ')
Check 'no parent-id tree walk outside the helper and the read-only allow-list' ($violations.Count -eq 0) $detail
Check 'the helper itself is in the scan' ($files -contains (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')) "scanned=$($files.Count)"

Write-Host "`n[injected-old-walk]"
$injected = Join-Path $root 'InjectedOldTree.ps1'
$key = 'Parent' + 'ProcessId'
$oldLines = @(
    'function Stop-OwnTree([int] $RootId) {',
    ('    foreach ($c in @(Get-CimInstance Win32_Process -Filter "' + $key + '=$RootId" -ErrorAction SilentlyContinue)) { Stop-OwnTree ([int]$c.ProcessId) }'),
    '    Stop-Process -Id $RootId -Force -ErrorAction SilentlyContinue',
    '}'
)
[IO.File]::WriteAllLines($injected, $oldLines)
$injectedViolations = @(Get-ProcessTreeLintViolations @($injected))
$first = $null
if ($injectedViolations.Count -gt 0) { $first = $injectedViolations[0] }
MustDetect 'an injected old Stop-OwnTree fails the lint' ($injectedViolations.Count -ge 1) "count=$($injectedViolations.Count)"
MustDetect 'the lint names the injected file and the parent-id line' ($null -ne $first -and [string]$first.File -eq $injected -and [int]$first.Line -eq 2) "file=$(if ($null -ne $first) { $first.File }) line=$(if ($null -ne $first) { $first.Line })"

Write-Host "`nprocesstree-lint: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
