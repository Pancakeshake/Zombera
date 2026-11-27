# WorkflowAcceptance.preflight.ps1 - fails closed in a separate native PowerShell 5.1
# process BEFORE the suite starts the server or writes chat fixtures. It imports the real
# production resolvers with the same test-state environment as the server child and checks
# source identity, resolver file identity and the exact fake executor resolution.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string] $LabRoot,
    [Parameter(Mandatory=$true)][string] $StateRoot,
    [Parameter(Mandatory=$true)][string] $SnapshotPath,
    [Parameter(Mandatory=$true)][string] $FakeWorker
)
$ErrorActionPreference = 'Stop'
try {
    . (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
    Assert-OrchLabSuite $PSScriptRoot
    . (Join-Path $PSScriptRoot 'WorkflowAcceptance.Guards.ps1')
    . (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchThreads.ps1')
    if (-not (Test-Path -LiteralPath $SnapshotPath -PathType Leaf)) { throw 'preflight: SOURCE-SNAPSHOT.json is missing' }
    $snapshot = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($SnapshotPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
    $expected = @{}
    foreach ($item in @($snapshot.files)) {
        $relative = [string]$item.path
        if ($relative -notmatch '^scripts/orch/' -or $relative -notmatch '\.(ps1|json|js)$') { continue }
        $key = $relative -replace '/', '\'
        $expected[$key] = ([string]$item.sha256).ToLowerInvariant()
    }
    if ($expected.Count -eq 0) { throw 'preflight: no production hashes were loaded from the snapshot' }
    $roots = Assert-WorkflowAcceptanceRoots -SourceRoot $LabRoot -CaseRoot $StateRoot
    $identity = Get-WorkflowAcceptanceSourceIdentity -SourceRoot $LabRoot -ExpectedSourceHashes $expected
    $executors = Assert-WorkflowAcceptanceExecutors -CaseRoot $StateRoot -FakeExecutors @{ codex = $FakeWorker; deepseek = $FakeWorker }
    $output = [ordered]@{
        ok = $true; sourceRoot = $roots.SourceRoot; caseRoot = $roots.CaseRoot
        productionFiles = $expected.Count; fingerprint = $identity.Fingerprint
        codex = [string]$executors.Executors['codex']; deepseek = [string]$executors.Executors['deepseek']
    }
    Write-Output (ConvertTo-Json -InputObject $output -Compress -Depth 5)
    exit 0
} catch {
    [Console]::Error.WriteLine('preflight refused: ' + $_.Exception.Message)
    exit 1
}

