# C3 slot runbook -> source gate.
# Parses every `--file $var --entry Namespace.Class.Method` pair in slot-runbook.md, resolves $var from the
# runbook's own variable block, and checks that the file declares that namespace/class plus
# `public static string Method`. Prints one OK/FAIL line per pair. Exit 1 on any FAIL.
#
# Usage: powershell -File AgentScripts\crafting\C3SlotCheckRunbook.ps1 [-Runbook <path>]
[CmdletBinding()]
param(
    [string]$Runbook
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Runbook)) {
    $Runbook = Join-Path $PSScriptRoot '..\..\artifacts\crafting\c3\slot\slot-runbook.md'
}
$Runbook = (Resolve-Path -Path $Runbook).Path
$text = Get-Content -LiteralPath $Runbook -Raw

# ---- variable block: $name="value" / $name='value' anywhere in the runbook.
$values = @{}
foreach ($m in [regex]::Matches($text, '(?m)\$(\w+)\s*=\s*(?:"([^"]*)"|''([^'']*)'')')) {
    $name = $m.Groups[1].Value
    $values[$name] = if ($m.Groups[2].Success) { $m.Groups[2].Value } else { $m.Groups[3].Value }
}

function Resolve-Variable {
    param([string]$Value)
    if ($null -eq $Value) { return $null }
    $current = $Value
    # Longest name first so $save never eats the prefix of $saves.
    $names = @($values.Keys | Sort-Object { $_.Length } -Descending)
    for ($pass = 0; $pass -lt 10; $pass++) {
        $before = $current
        foreach ($name in $names) {
            $current = $current.Replace('$' + $name, $values[$name])
        }
        if ($current -eq $before) { break }
    }
    if ($current -match '\$\w+') { return $null }
    return $current
}

function Test-ClassAndEntry {
    param([string]$Path, [string]$Namespace, [string]$Class, [string]$Method)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return 'file missing' }
    $source = Get-Content -LiteralPath $Path -Raw
    if ($source -notmatch ('namespace\s+' + [regex]::Escape($Namespace) + '\b')) { return "namespace $Namespace missing" }
    if ($source -notmatch ('class\s+' + [regex]::Escape($Class) + '\b')) { return "class $Class missing" }
    if ($source -notmatch ('public\s+static\s+string\s+' + [regex]::Escape($Method) + '\s*\(')) {
        return "public static string $Method missing"
    }
    return $null
}

$pairs = [regex]::Matches($text, '--file\s+\$(\w+)\s+--entry\s+([A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+)')
if ($pairs.Count -eq 0) { throw "no --file/--entry pairs found in $Runbook" }

$failed = 0
foreach ($pair in $pairs) {
    $var = $pair.Groups[1].Value
    $entry = $pair.Groups[2].Value
    $lastDot = $entry.LastIndexOf('.')
    $method = $entry.Substring($lastDot + 1)
    $owner = $entry.Substring(0, $lastDot)
    $prevDot = $owner.LastIndexOf('.')
    if ($prevDot -lt 1) { throw "entry is not Namespace.Class.Method: $entry" }
    $className = $owner.Substring($prevDot + 1)
    $namespace = $owner.Substring(0, $prevDot)

    $path = Resolve-Variable $values[$var]
    if (-not $path) {
        Write-Host ("FAIL  `$$var -> $entry  (variable unresolved)")
        $failed++
        continue
    }

    $problem = Test-ClassAndEntry $path $namespace $className $method
    $leaf = Split-Path -Leaf $path
    if ($problem) {
        Write-Host ("FAIL  `$$var -> $entry  [${leaf}: $problem]")
        $failed++
    } else {
        Write-Host ("OK    `$$var -> $entry  [$leaf]")
    }
}

Write-Host ''
Write-Host ("runbook pairs={0} failed={1}" -f $pairs.Count, $failed)
if ($failed -gt 0) { exit 1 }
exit 0
