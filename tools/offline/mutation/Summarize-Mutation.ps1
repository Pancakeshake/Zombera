<#
.SYNOPSIS
    Summarise a Stryker.NET mutation-report.json: per-file score + every surviving mutant with its
    source line quoted. Re-runnable; reads only the report and the linked source text.

.DESCRIPTION
    Mutation score is Stryker's own definition: (Killed + Timeout) / (Killed + Timeout + Survived +
    NoCoverage). CompileError and Ignored mutants are excluded from the denominator (reported separately).
#>
[CmdletBinding()]
param(
    [string]$ReportPath,
    [string]$OutFile,
    [string]$SurvivorsCsv
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 can leave $PSScriptRoot empty under `powershell -File .\script.ps1`.
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $ReportPath) { $ReportPath = Join-Path $here 'stryker-output\reports\mutation-report.json' }
if (-not $OutFile) { $OutFile = Join-Path $here 'mutation-summary.md' }
if (-not $SurvivorsCsv) { $SurvivorsCsv = Join-Path $here 'survivors.csv' }
if (-not (Test-Path $ReportPath)) { throw "Report not found: $ReportPath. Run Run-Mutation.ps1 first." }

$report = Get-Content $ReportPath -Raw | ConvertFrom-Json
$rows = New-Object System.Collections.Generic.List[object]
$survivors = New-Object System.Collections.Generic.List[object]

foreach ($prop in $report.files.PSObject.Properties) {
    # Normalise the '..\..\..\' path Stryker reports for linked files.
    $full = [System.IO.Path]::GetFullPath($prop.Name)
    $name = Split-Path $full -Leaf
    $mutants = @($prop.Value.mutants)
    $sourceLines = @($prop.Value.source -split "`r?`n")

    $killed = @($mutants | Where-Object status -eq 'Killed').Count
    $survived = @($mutants | Where-Object status -eq 'Survived').Count
    $noCoverage = @($mutants | Where-Object status -eq 'NoCoverage').Count
    $timeout = @($mutants | Where-Object status -eq 'Timeout').Count
    $compileError = @($mutants | Where-Object status -eq 'CompileError').Count
    $ignored = @($mutants | Where-Object status -eq 'Ignored').Count

    $den = $killed + $timeout + $survived + $noCoverage
    $score = if ($den -gt 0) { [math]::Round(100.0 * ($killed + $timeout) / $den, 1) } else { $null }

    $rows.Add([pscustomobject]@{
        File         = $name
        Considered   = $mutants.Count
        Killed       = $killed
        Survived     = $survived
        NoCoverage   = $noCoverage
        Timeout      = $timeout
        CompileError = $compileError
        Ignored      = $ignored
        ScorePct     = $score
    })

    foreach ($m in $mutants) {
        if ($m.status -ne 'Survived' -and $m.status -ne 'NoCoverage') { continue }
        $line = [int]$m.location.start.line
        $code = if ($line -ge 1 -and $line -le $sourceLines.Count) { $sourceLines[$line - 1].Trim() } else { '' }
        $survivors.Add([pscustomobject]@{
            File         = $name
            Line         = $line
            Column       = [int]$m.location.start.column
            Status       = $m.status
            Mutator      = $m.mutatorName
            Replacement  = $m.replacement
            CoveredBy    = @($m.coveredBy).Count
            Code         = $code
        })
    }
}

$ordered = $rows | Sort-Object -Property @{ Expression = 'ScorePct'; Descending = $false }, File
$totK = ($rows | Measure-Object Killed -Sum).Sum
$totS = ($rows | Measure-Object Survived -Sum).Sum
$totN = ($rows | Measure-Object NoCoverage -Sum).Sum
$totT = ($rows | Measure-Object Timeout -Sum).Sum
$totC = ($rows | Measure-Object CompileError -Sum).Sum
$totI = ($rows | Measure-Object Ignored -Sum).Sum
$totDen = $totK + $totT + $totS + $totN
$totScore = if ($totDen -gt 0) { [math]::Round(100.0 * ($totK + $totT) / $totDen, 1) } else { 0 }

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('# Mutation summary (Stryker.NET 5.0.0)')
[void]$sb.AppendLine('')
[void]$sb.AppendLine("Report: ``$ReportPath``")
[void]$sb.AppendLine('')
[void]$sb.AppendLine("Overall: **$totScore%** - killed $totK, timeout $totT, survived $totS, no coverage $totN, compile error $totC, ignored $totI.")
[void]$sb.AppendLine('')
[void]$sb.AppendLine('| File | Killed | Timeout | Survived | NoCoverage | CompileError | Ignored | Score |')
[void]$sb.AppendLine('|---|---:|---:|---:|---:|---:|---:|---:|')
foreach ($r in $ordered) {
    $s = if ($null -eq $r.ScorePct) { 'n/a' } else { "$($r.ScorePct)%" }
    [void]$sb.AppendLine("| $($r.File) | $($r.Killed) | $($r.Timeout) | $($r.Survived) | $($r.NoCoverage) | $($r.CompileError) | $($r.Ignored) | $s |")
}
[void]$sb.AppendLine('')
[void]$sb.AppendLine('## Surviving / uncovered mutants')
[void]$sb.AppendLine('')
foreach ($s in ($survivors | Sort-Object File, Line, Column)) {
    [void]$sb.AppendLine("- $($s.File):$($s.Line):$($s.Column) [$($s.Status)] $($s.Mutator) -> ``$($s.Replacement)``")
    [void]$sb.AppendLine("  - code: ``$($s.Code)``")
}
$sb.ToString() | Set-Content -Path $OutFile -Encoding UTF8
$survivors | Sort-Object File, Line, Column | Export-Csv -Path $SurvivorsCsv -NoTypeInformation -Encoding UTF8

"Overall: $totScore% (killed=$totK timeout=$totT survived=$totS noCoverage=$totN compileError=$totC ignored=$totI)"
$ordered | Format-Table File, Killed, Timeout, Survived, NoCoverage, CompileError, Ignored, ScorePct -AutoSize
"Survivors written: $($survivors.Count) -> $SurvivorsCsv"
"Summary written: $OutFile"

