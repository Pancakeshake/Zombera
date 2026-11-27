# OrchSummaryCheck.ps1 - the mechanical grounding check. Windows PowerShell 5.1 only.
# The model may word a fact; it may not add a number, id, path, file name, chat name or status.

if (-not (Test-Path function:ConvertTo-OrchSummaryStatusWord)) { . (Join-Path $PSScriptRoot 'OrchSummaryStore.ps1') }

function Test-OrchSummaryTokenInHaystack {
    param([string] $Haystack, [string] $Token)
    if ([string]::IsNullOrWhiteSpace($Token)) { return $true }
    if ($Token -match '^[0-9][0-9.,]*$') {
        return [regex]::IsMatch($Haystack, '(?<![\d.])' + [regex]::Escape($Token) + '(?![\d.])')
    }
    $pattern = '(?<![A-Za-z0-9_])' + [regex]::Escape($Token) + '(?![A-Za-z0-9_])'
    if ([regex]::IsMatch($Haystack, $pattern)) { return $true }
    return ($Haystack.IndexOf($Token, [StringComparison]::OrdinalIgnoreCase) -ge 0)
}

function Get-OrchSummaryGrounding {
    param([string] $Summary, $Facts, [string] $Input = '', [string[]] $Names = @())
    $reasons = New-Object 'System.Collections.Generic.List[string]'
    $rejected = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    $parts = New-Object 'System.Collections.Generic.List[string]'
    $factsArray = @($Facts)
    foreach ($f in $factsArray) {
        $parts.Add([string]$f.text)
        $parts.Add([string]$f.source)
    }
    $parts.Add([string]$Input)
    $hay = ($parts.ToArray() -join "`n")
    $overall = ''
    foreach ($f in $factsArray) {
        if ([string]$f.kind -eq 'status' -and -not [string]::IsNullOrWhiteSpace([string]$f.status)) { $overall = [string]$f.status; break }
    }
    $text = [string]$Summary
    $add = {
        param([string] $Word, [string] $Why)
        $key = $Word.ToLowerInvariant()
        if (-not $seen.ContainsKey($key)) { $seen[$key] = $true; $rejected.Add($Word) }
        $reasons.Add(($Word + ': ' + $Why))
    }
    foreach ($m in [regex]::Matches($text, '(?<![\w.])[0-9]+(?:[.,][0-9]+)*(?![\w.])')) {
        $num = [string]$m.Value
        if (-not (Test-OrchSummaryTokenInHaystack $hay $num)) { & $add $num 'number not in facts or input' }
    }
    foreach ($m in [regex]::Matches($text, '(?i)\blocal_[A-Za-z0-9_-]+')) {
        $id = [string]$m.Value
        if (-not (Test-OrchSummaryTokenInHaystack $hay $id)) { & $add $id 'local id not in facts or input' }
    }
    foreach ($m in [regex]::Matches($text, '(?i)\bseq[:\s#-]*[0-9]+\b|\bsha[:\s-]*[0-9a-f]{7,40}\b')) {
        $id = [string]$m.Value
        if (-not (Test-OrchSummaryTokenInHaystack $hay $id)) { & $add $id 'sequence or sha id not in facts or input' }
    }
    foreach ($m in [regex]::Matches($text, '\b[0-9a-fA-F]{7,40}\b')) {
        $id = [string]$m.Value
        if ($id -match '^[0-9.,]+$') { continue }
        if (-not (Test-OrchSummaryTokenInHaystack $hay $id)) { & $add $id 'hex id not in facts or input' }
    }
    foreach ($m in [regex]::Matches($text, '(?:[A-Za-z]:\\|\\\\)[^\s"''<>|,;]+')) {
        $path = ([string]$m.Value).TrimEnd([char[]]@('\', '.', ',', ';', ':', ')', ']', '}'))
        if (-not (Test-OrchSummaryTokenInHaystack $hay $path)) { & $add $path 'path not in facts or input' }
    }
    foreach ($m in [regex]::Matches($text, '(?i)\b[A-Za-z0-9_.-]+\.(?:ps1|psm1|json|jsonl|md|txt|cs|js|ts|yml|yaml|png|jpe?g|log|exe|dll)\b')) {
        $file = [string]$m.Value
        if (-not (Test-OrchSummaryTokenInHaystack $hay $file)) { & $add $file 'file name not in facts or input' }
    }
    foreach ($m in [regex]::Matches($text, '(?i)\b(pass|passed|fail|failed|done|blocked|merged|landed|running|waiting)\b')) {
        $word = [string]$m.Value
        $canonical = ConvertTo-OrchSummaryStatusWord $word
        if (-not [string]::IsNullOrWhiteSpace($overall) -and $canonical -ne $overall) {
            & $add $word ('status word does not match record status ' + $overall)
        } elseif (-not (Test-OrchSummaryTokenInHaystack $hay $word)) {
            & $add $word 'status word not in facts or input'
        }
    }
    foreach ($name in @($Names)) {
        if ([string]::IsNullOrWhiteSpace($name) -or $name.Length -lt 4) { continue }
        if ($text.IndexOf($name, [StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
        if (-not (Test-OrchSummaryTokenInHaystack $hay $name)) { & $add $name 'chat name not in facts or input' }
    }
    return [pscustomobject]@{
        ok = ($rejected.Count -eq 0); rejected = @($rejected.ToArray()); reasons = @($reasons.ToArray()); status = $overall
    }
}

function Test-OrchSummaryGrounded {
    param([string] $Summary, $Facts, [string] $Input = '', [string[]] $Names = @())
    return [bool](Get-OrchSummaryGrounding -Summary $Summary -Facts $Facts -Input $Input -Names $Names).ok
}
