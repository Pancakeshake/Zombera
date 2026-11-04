# Parses unified diffs into per-file / per-hunk added & removed line lists.
# Used by the combat-commit attribution step (read-only analysis).
param(
    [Parameter(Mandatory=$true)][string[]]$Path,
    [string]$OutJson
)

function Parse-DiffFile {
    param([string]$Text)
    $files = [ordered]@{}
    $cur = $null; $hunk = $null; $fileNo = 0
    foreach ($line in ($Text -split "`r?`n")) {
        if ($line -match '^diff --git a/(.+?) b/(.+)$') {
            $p = $Matches[2]
            $cur = [pscustomobject]@{ Path = $p; Hunks = New-Object System.Collections.ArrayList }
            $files[$p] = $cur
            $hunk = $null
            continue
        }
        if ($line -match '^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@(.*)$') {
            $fileNo++
            $hunk = [pscustomobject]@{
                Id        = $fileNo
                OldStart  = [int]$Matches[1]
                OldCount  = if ($Matches[2] -eq '') { 1 } else { [int]$Matches[2] }
                NewStart  = [int]$Matches[3]
                NewCount  = if ($Matches[4] -eq '') { 1 } else { [int]$Matches[4] }
                Header    = $Matches[5].Trim()
                Added     = New-Object System.Collections.ArrayList
                Removed   = New-Object System.Collections.ArrayList
                Raw       = New-Object System.Collections.ArrayList
            }
            [void]$cur.Hunks.Add($hunk)
            continue
        }
        if ($null -eq $hunk) { continue }
        if ($line.StartsWith('+++') -or $line.StartsWith('---')) { continue }
        if ($line.StartsWith('+')) { [void]$hunk.Added.Add($line.Substring(1)); [void]$hunk.Raw.Add($line) }
        elseif ($line.StartsWith('-')) { [void]$hunk.Removed.Add($line.Substring(1)); [void]$hunk.Raw.Add($line) }
        else { [void]$hunk.Raw.Add($line) }
    }
    return $files
}

$all = [ordered]@{}
foreach ($p in $Path) {
    $text = Get-Content -LiteralPath $p -Raw
    $files = Parse-DiffFile -Text $text
    $all[(Split-Path -Leaf $p)] = [pscustomobject]@{ Source = $p; Files = $files }
}

if ($OutJson) {
    $all | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $OutJson -Encoding UTF8
    Write-Host "wrote $OutJson"
}
return $all
