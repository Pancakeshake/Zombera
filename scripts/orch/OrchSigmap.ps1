# OrchSigmap.ps1 - `orch sigmap`: compact read-only SigMap results for a question.
# No store event and no lock: this command writes nothing.
. (Join-Path $PSScriptRoot '..\agents\SigmapContext.ps1')
if (-not (Test-Path function:Get-OrchLiveRepoRoot)) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }

function Get-OrchSigmapRepo {
    $override = Get-SigmapTestOverride 'ORCH_TEST_SIGMAP_REPO'
    if ($override) { return $override }
    return (Get-OrchLiveRepoRoot)
}

function Format-OrchSigmapScore {
    param($Score)
    return ([double]$Score).ToString('0.###', [Globalization.CultureInfo]::InvariantCulture)
}

function Invoke-OrchSigmapCommand {
    param($Parsed)
    $question = Require-OrchValue (Get-OrchPositional $Parsed 0 '<question>') '<question>'
    $top = 8
    $rawTop = Get-OrchOpt $Parsed 'top'
    if (-not [string]::IsNullOrWhiteSpace($rawTop)) {
        $parsedTop = 0
        if (-not [int]::TryParse($rawTop, [ref]$parsedTop) -or $parsedTop -lt 1 -or $parsedTop -gt 50) {
            Throw-Orch 3 'usage: -Top must be an integer between 1 and 50'
        }
        $top = $parsedTop
    }
    $result = Get-SigmapQuery -Question $question -Repo (Get-OrchSigmapRepo) -Top $top
    if (-not $result.ok) {
        return (New-OrchOutput "sigmap: ok=false $($result.error)" $result)
    }
    $tied = @($result.tied | ForEach-Object { [int]$_ })
    $lines = @('SigMap retrieval hints only; verify AGENTS.md and source.')
    foreach ($r in @($result.results)) {
        $sigs = @($r.sigs | Select-Object -First 2 | ForEach-Object { [string]$_ }) -join '; '
        $line = 'rank {0}  {1,-5}  {2} sigs  {3}' -f [int]$r.rank, (Format-OrchSigmapScore $r.score), [int]$r.sigCount, $r.file
        if ([int]$r.nameMatch -eq 2) { $line += '  exact basename' }
        elseif ([int]$r.nameMatch -eq 1) { $line += '  name prefix/class' }
        if ($sigs) { $line += '  ' + $sigs }
        if ($tied -contains [int]$r.rank) { $line += '  tied' }
        $lines += $line
    }
    $text = ''
    foreach ($line in $lines) {
        $candidate = if ($text) { $text + "`n" + $line } else { $line }
        if ($candidate.Length -gt 2500) {
            $remaining = 2500 - $text.Length - 1
            if ($remaining -gt 3) { $text += "`n" + $line.Substring(0, $remaining - 3) + '...' }
            break
        }
        $text = $candidate
    }
    return (New-OrchOutput $text $result)
}

function Get-OrchSigmapHints {
    param([string] $ChangedFile)
    # Hints may only ADD a suite to the future `orch affected`: asmdef and csproj
    # mappings stay authoritative, because SigMap knows names, not build ownership.
    if ([string]::IsNullOrWhiteSpace($ChangedFile)) { return @() }
    if (-not $ChangedFile.EndsWith('.cs', [StringComparison]::OrdinalIgnoreCase)) { return @() }
    $repo = Get-OrchSigmapRepo
    if ([IO.Path]::IsPathRooted($ChangedFile)) { $full = [IO.Path]::GetFullPath($ChangedFile) }
    else { $full = [IO.Path]::GetFullPath((Join-Path $repo $ChangedFile)) }
    $repoRoot = [IO.Path]::GetFullPath($repo).TrimEnd('\') + '\'
    if (-not $full.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) { return @() }
    if (-not [IO.File]::Exists($full)) { return @() }
    $text = [IO.File]::ReadAllText($full, [Text.Encoding]::UTF8)
    $pattern = '(?m)^\s*public\s+(?:(?:static|virtual|override|abstract|sealed|async|extern|new|unsafe|partial)\s+)*(?:[A-Za-z_][\w<>,\.\?\[\]]*\s+)+([A-Za-z_]\w*)\s*(?:<[^>\r\n]+>)?\s*\('
    $names = @()
    foreach ($match in [regex]::Matches($text, $pattern)) {
        $name = [string]$match.Groups[1].Value
        if ($name -and $names -notcontains $name) { $names += $name }
        if ($names.Count -ge 5) { break }
    }
    $tests = @()
    foreach ($name in $names) {
        $result = Get-SigmapQuery -Question $name -Repo $repo -Top 8
        if (-not $result.ok) { continue }
        foreach ($r in @($result.results)) {
            $file = ([string]$r.file).Replace('\', '/')
            if ($file -match '/Tests/' -or $file -match 'Tests\.cs$') {
                if ($tests -notcontains $file) { $tests += $file }
            }
        }
    }
    return @($tests | Sort-Object)
}
