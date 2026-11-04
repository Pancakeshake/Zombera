param(
    [Parameter(Mandatory = $true)][string]$AssetsDir,
    [Parameter(Mandatory = $true)][string]$OutputDir
)

$ErrorActionPreference = 'Stop'

function Get-FullPath([string]$path, [string]$baseDir) {
    if ([System.IO.Path]::IsPathRooted($path)) {
        return [System.IO.Path]::GetFullPath($path)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $baseDir $path))
}

function Find-CharIndex([string]$text, [char]$needle, [int]$start) {
    for ($i = $start; $i -lt $text.Length; $i++) {
        if ($text[$i] -eq $needle) { return $i }
    }
    return -1
}

function Get-MemberBlock([string]$text, [int]$start) {
    $open = Find-CharIndex $text '{' $start
    if ($open -lt 0) { throw "No opening brace after offset $start" }

    $depth = 0
    $inString = $false
    $inChar = $false
    $inLineComment = $false
    $inBlockComment = $false
    $escaped = $false

    for ($i = $open; $i -lt $text.Length; $i++) {
        $c = $text[$i]
        $next = if ($i + 1 -lt $text.Length) { $text[$i + 1] } else { [char]0 }

        if ($inLineComment) {
            if ($c -eq "`n") { $inLineComment = $false }
            continue
        }
        if ($inBlockComment) {
            if ($c -eq '*' -and $next -eq '/') { $inBlockComment = $false; $i++ }
            continue
        }
        if ($inString) {
            if ($escaped) { $escaped = $false; continue }
            if ($c -eq '\') { $escaped = $true; continue }
            if ($c -eq '"') { $inString = $false }
            continue
        }
        if ($inChar) {
            if ($escaped) { $escaped = $false; continue }
            if ($c -eq '\') { $escaped = $true; continue }
            if ($c -eq "'") { $inChar = $false }
            continue
        }

        if ($c -eq '/' -and $next -eq '/') { $inLineComment = $true; $i++; continue }
        if ($c -eq '/' -and $next -eq '*') { $inBlockComment = $true; $i++; continue }
        if ($c -eq '"') { $inString = $true; continue }
        if ($c -eq "'") { $inChar = $true; continue }

        if ($c -eq '{') { $depth++ }
        elseif ($c -eq '}') {
            $depth--
            if ($depth -eq 0) { return $text.Substring($start, $i - $start + 1) }
        }
    }

    throw "Unbalanced braces starting at offset $start"
}

function Find-MethodStart([string]$text, [string]$name, [int]$from) {
    $marker = "private static Vector3 $name("
    $index = $text.IndexOf($marker, $from, [System.StringComparison]::Ordinal)
    if ($index -lt 0) { throw "Missing method marker: $marker" }
    return $index
}

$assetsRoot = Get-FullPath $AssetsDir (Get-Location).Path
$editorDir = Join-Path $assetsRoot 'Editor'
$outRoot = Get-FullPath $OutputDir (Get-Location).Path
New-Item -ItemType Directory -Path $outRoot -Force | Out-Null

$mainPath = Join-Path $editorDir 'ModularSingleLevelHouseGeneratorTool.cs'
$buildingPath = Join-Path $editorDir 'ModularSingleLevelHouseGeneratorTool.Building.cs'
if (-not (Test-Path -LiteralPath $mainPath)) { throw "Missing source: $mainPath" }
if (-not (Test-Path -LiteralPath $buildingPath)) { throw "Missing source: $buildingPath" }

$mainText = [System.IO.File]::ReadAllText($mainPath)
$windowMarker = 'public sealed class ModularSingleLevelHouseGeneratorWindow'
$windowIndex = $mainText.IndexOf($windowMarker, [System.StringComparison]::Ordinal)
if ($windowIndex -lt 0) { throw "Missing window marker: $windowMarker" }

$head = $mainText.Substring(0, $windowIndex).TrimEnd()
$mainSlice = $head + "`r`n}`r`n#endif`r`n"
$mainOut = Join-Path $outRoot 'ModularSingleLevelHouseGeneratorTool.Sliced.cs'
[System.IO.File]::WriteAllText($mainOut, $mainSlice)

$buildingText = [System.IO.File]::ReadAllText($buildingPath)
$constMarker = 'private const float InteriorWallInset = 0.05f;'
$constIndex = $buildingText.IndexOf($constMarker, [System.StringComparison]::Ordinal)
if ($constIndex -lt 0) { throw "Missing const marker: $constMarker" }

$members = @('ThicknessPull', 'TowardCentre')
$memberTexts = New-Object System.Collections.Generic.List[string]
$searchFrom = 0
foreach ($name in $members) {
    $start = Find-MethodStart $buildingText $name $searchFrom
    $block = Get-MemberBlock $buildingText $start
    $memberTexts.Add($block.TrimEnd())
    $searchFrom = $start + $block.Length
}

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('#if UNITY_EDITOR')
[void]$sb.AppendLine('using UnityEngine;')
[void]$sb.AppendLine('')
[void]$sb.AppendLine('namespace Zombera.Editor')
[void]$sb.AppendLine('{')
[void]$sb.AppendLine('    public static partial class ModularSingleLevelHouseGeneratorTool')
[void]$sb.AppendLine('    {')
[void]$sb.AppendLine('        private const float InteriorWallInset = 0.05f;')
[void]$sb.AppendLine('')
foreach ($member in $memberTexts) {
    [void]$sb.AppendLine($member)
    [void]$sb.AppendLine('')
}
[void]$sb.AppendLine('    }')
[void]$sb.AppendLine('}')
[void]$sb.AppendLine('#endif')

$buildingOut = Join-Path $outRoot 'ModularSingleLevelHouseGeneratorTool.Building.Sliced.cs'
[System.IO.File]::WriteAllText($buildingOut, $sb.ToString())

Write-Host "Sliced generator sources -> $outRoot"
