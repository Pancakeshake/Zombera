# OrchCost.ps1 - `orch cost`: one read-only count of Claude transcript and DeepSeek run tokens.
# It writes only the JSON report under <Root>\artifacts\orch\cost; no orch event, no state.

function Invoke-OrchCostCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    if ($parsed.Positionals.Count -gt 0) {
        Throw-Orch 3 'usage: orch cost [-Since yyyy-MM-dd] [-Until yyyy-MM-dd] [-TranscriptDir <dir>] [-RunsIndex <file>] [-Json]'
    }
    $since = Get-OrchOpt $parsed 'since'
    if ([string]::IsNullOrWhiteSpace($since)) { $since = (Get-Date).Date.AddDays(-7).ToString('yyyy-MM-dd') }
    $until = Get-OrchOpt $parsed 'until'
    foreach ($pair in @(@('Since', $since), @('Until', $until))) {
        if ([string]::IsNullOrWhiteSpace($pair[1])) { continue }
        $parsedDate = [DateTime]::MinValue
        if (-not [DateTime]::TryParseExact($pair[1], 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::None, [ref]$parsedDate)) {
            Throw-Orch 3 "usage: -$($pair[0]) must be yyyy-MM-dd"
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($until) -and $until -lt $since) {
        Throw-Orch 3 'usage: -Until must not be before -Since'
    }
    $transcripts = Get-OrchOpt $parsed 'transcriptdir'
    if ([string]::IsNullOrWhiteSpace($transcripts)) { $transcripts = Join-Path $env:USERPROFILE '.claude\projects\A--Zombera' }
    $runsIndex = Get-OrchOpt $parsed 'runsindex'
    if ([string]::IsNullOrWhiteSpace($runsIndex)) { $runsIndex = Join-Path $Root 'artifacts\orch\usage\totals.json' }

    $python = Get-Command python -ErrorAction SilentlyContinue
    if ($null -eq $python) {
        [Console]::Error.WriteLine('orch cost: python was not found on PATH')
        exit 4
    }
    $pythonExe = [string]$python.Source
    if ([string]::IsNullOrWhiteSpace($pythonExe)) { $pythonExe = [string]$python.Path }
    if ([string]::IsNullOrWhiteSpace($pythonExe)) { $pythonExe = [string]$python.Name }

    $outDir = Join-Path $Root 'artifacts\orch\cost'
    if (-not [IO.Directory]::Exists($outDir)) { $null = [IO.Directory]::CreateDirectory($outDir) }
    $untilName = $(if ([string]::IsNullOrWhiteSpace($until)) { 'now' } else { $until })
    $out = Join-Path $outDir ('cost-' + $since + '_' + $untilName + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.json')
    $script = Join-Path $PSScriptRoot 'orch_cost.py'
    $pyArgs = @($script, '--transcripts', $transcripts, '--runs-index', $runsIndex, '--since', $since, '--out', $out)
    if (-not [string]::IsNullOrWhiteSpace($until)) { $pyArgs += @('--until', $until) }
    $report = @(& $pythonExe @pyArgs)
    $code = $LASTEXITCODE
    if ($code -ne 0) { exit $code }

    $jsonText = [IO.File]::ReadAllText($out, [Text.Encoding]::UTF8)
    $data = ConvertFrom-Json -InputObject $jsonText
    if ((Get-OrchOpt $parsed 'json') -eq 'true') { return (New-OrchOutput $jsonText $data) }

    $marker = 'counts of tokens sent, not plan quota'
    $lines = New-Object 'System.Collections.Generic.List[string]'
    for ($i = 0; $i -lt $report.Count; $i++) {
        if ($i -eq $report.Count - 1 -and [string]$report[$i] -eq $marker) { continue }
        $lines.Add([string]$report[$i])
    }
    $lines.Add($out)
    $lines.Add($marker)
    return (New-OrchOutput (@($lines.ToArray()) -join "`n") $data)
}
