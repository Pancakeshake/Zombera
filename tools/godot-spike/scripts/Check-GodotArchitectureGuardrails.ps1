<#
.SYNOPSIS
  Fast (< 1s) Windows PowerShell 5.1 static architecture guardrail validator for Zombera Godot 4.7.2:
  enforces <MaxLines per C# script, 0 'using UnityEngine;' references, and audits Tier-1 shared C#
  reuse coverage across Zombera.Sim, WorldSim, PlaytestHost, Road/Terrain builders, and UnityCore.
#>
[CmdletBinding()]
param(
    [string]$ProjectDir = "",
    [int]$MaxLines = 500
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($ProjectDir)) {
    $ProjectDir = Split-Path -Parent $PSScriptRoot
}

$scriptsDir = Join-Path $ProjectDir 'scripts'
if (-not (Test-Path -LiteralPath $scriptsDir)) {
    throw "Scripts directory not found: $scriptsDir"
}

$tier1Regex = '(Zombera\.Sim|ZomberaOrchHub\.WorldSim|PlaytestHost|PlaytestStateSnapshot|TerrainRoadLotGrader|RoadMeshStreamBuilder|Zombera\.Core|Zombera\.World)'
$unityRegex = '(?m)^\s*using\s+UnityEngine\b'

$csFiles = @(Get-ChildItem -LiteralPath $scriptsDir -Recurse -Filter '*.cs' -File | Sort-Object FullName)
$oversized = New-Object System.Collections.ArrayList
$unityViolations = New-Object System.Collections.ArrayList
$tier1Files = New-Object System.Collections.ArrayList
$maxLineCount = 0
$maxFile = ''
$tier1RefCount = 0

foreach ($f in $csFiles) {
    $rel = $f.FullName.Substring($ProjectDir.Length).TrimStart('\', '/')
    $allLines = [System.IO.File]::ReadAllLines($f.FullName)
    $lineCount = $allLines.Length
    if ($lineCount -gt $maxLineCount) {
        $maxLineCount = $lineCount
        $maxFile = $rel
    }
    if ($lineCount -ge $MaxLines) {
        [void]$oversized.Add("${rel}:${lineCount}L")
    }

    $text = $allLines -join "`n"
    if ([regex]::IsMatch($text, $unityRegex)) {
        [void]$unityViolations.Add($rel)
    }

    $matches = [regex]::Matches($text, $tier1Regex)
    if ($matches.Count -gt 0) {
        [void]$tier1Files.Add($rel)
        $tier1RefCount += $matches.Count
    }
}

# EXP-056: Lightweight static PS 5.1 AST + <MaxLines guardrail over tools/godot-spike/scripts/*.ps1
$psFiles = @(Get-ChildItem -LiteralPath $scriptsDir -Filter '*.ps1' -File | Sort-Object FullName)
$psOversized = New-Object System.Collections.ArrayList
$psAstErrors = New-Object System.Collections.ArrayList
$psMaxLines = 0
foreach ($pf in $psFiles) {
    $pRel = $pf.FullName.Substring($ProjectDir.Length).TrimStart('\', '/')
    $pLines = ([System.IO.File]::ReadAllLines($pf.FullName)).Length
    if ($pLines -gt $psMaxLines) { $psMaxLines = $pLines }
    if ($pLines -ge $MaxLines) { [void]$psOversized.Add("${pRel}:${pLines}L") }
    $tok = $null; $errs = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($pf.FullName, [ref]$tok, [ref]$errs)
    if ($errs.Count -gt 0) {
        [void]$psAstErrors.Add("${pRel}:$($errs[0].Extent.StartLineNumber): $($errs[0].Message)")
    }
}

$pass = ($oversized.Count -eq 0 -and $unityViolations.Count -eq 0 -and $psOversized.Count -eq 0 -and $psAstErrors.Count -eq 0)
$summary = [ordered]@{
    FilesScanned = $csFiles.Count
    MaxLinesLimit = $MaxLines
    MaxLineCount = $maxLineCount
    MaxFile = $maxFile
    OversizedFiles = @($oversized.ToArray())
    UnityEngineViolations = $unityViolations.Count
    UnityViolationFiles = @($unityViolations.ToArray())
    Tier1LinkedFiles = $tier1Files.Count
    Tier1RefCount = $tier1RefCount
    PsFilesScanned = $psFiles.Count
    PsMaxLineCount = $psMaxLines
    PsOversizedFiles = @($psOversized.ToArray())
    PsAstErrorCount = $psAstErrors.Count
    PsAstErrors = @($psAstErrors.ToArray())
    Pass = $pass
}

$summary | ConvertTo-Json -Depth 4
if (-not $pass) { exit 1 }
