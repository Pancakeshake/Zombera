# OrchQualityComplexity.ps1 - approximate cognitive complexity for C# methods.
# Approximate Sonar-style rules: comments and strings are stripped, then each
# branch/loop/catch/?:/goto scores 1 + nesting and each &&/|| sequence scores 1.
# The label "approx" travels with every metric produced here.

if (-not (Get-Command Get-OrchQualityGitFileText -ErrorAction SilentlyContinue)) {
    . (Join-Path $PSScriptRoot 'OrchQualityCode.ps1')
}

function Add-OrchQualityBlank {
    param($Builder, [string] $Text, [int] $Start, [int] $End)
    $length = $End - $Start
    if ($length -le 0) { return }
    $segment = $Text.Substring($Start, $length)
    [void]$Builder.Append([regex]::Replace($segment, '[^\n]', ' '))
}

function Get-OrchQualityLineCommentEnd {
    param([string] $Text, [int] $Start)
    $end = $Text.IndexOf("`n", $Start + 2)
    if ($end -lt 0) { return $Text.Length }
    return $end
}

function Get-OrchQualityBlockCommentEnd {
    param([string] $Text, [int] $Start)
    $end = $Text.IndexOf('*/', $Start + 2)
    if ($end -lt 0) { return $Text.Length }
    return $end + 2
}

function Get-OrchQualityStringEnd {
    param([string] $Text, [int] $Start)
    $i = $Start + 1
    while ($i -lt $Text.Length) {
        if ($Text[$i] -eq '\') { $i += 2; continue }
        if ($Text[$i] -eq '"') { return $i + 1 }
        $i++
    }
    return $Text.Length
}

function Get-OrchQualityVerbatimStringEnd {
    param([string] $Text, [int] $Start)
    $i = $Start + 2
    while ($i -lt $Text.Length) {
        if ($Text[$i] -eq '"' -and $i + 1 -lt $Text.Length -and $Text[$i + 1] -eq '"') { $i += 2; continue }
        if ($Text[$i] -eq '"') { return $i + 1 }
        $i++
    }
    return $Text.Length
}

function Get-OrchQualityCharLiteralEnd {
    param([string] $Text, [int] $Start)
    $i = $Start + 1
    while ($i -lt $Text.Length) {
        if ($Text[$i] -eq '\') { $i += 2; continue }
        if ($Text[$i] -eq "'") { return $i + 1 }
        if ($Text[$i] -eq "`n") { return $i }
        $i++
    }
    return $Text.Length
}

function Remove-OrchQualityCsharpNoise {
    param([string] $Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $specials = [char[]]@('/', '"', "'", '@')
    $builder = New-Object Text.StringBuilder($Text.Length)
    $last = 0
    $i = 0
    while ($i -lt $Text.Length) {
        $index = $Text.IndexOfAny($specials, $i)
        if ($index -lt 0) {
            [void]$builder.Append($Text, $last, $Text.Length - $last)
            break
        }
        if ($index -gt $last) { [void]$builder.Append($Text, $last, $index - $last) }
        $ch = $Text[$index]
        $next = ''
        if ($index + 1 -lt $Text.Length) { $next = $Text[$index + 1] }
        $end = -1
        if ($ch -eq '/' -and $next -eq '/') { $end = Get-OrchQualityLineCommentEnd $Text $index }
        elseif ($ch -eq '/' -and $next -eq '*') { $end = Get-OrchQualityBlockCommentEnd $Text $index }
        elseif ($ch -eq '@' -and $next -eq '"') { $end = Get-OrchQualityVerbatimStringEnd $Text $index }
        elseif ($ch -eq '"') { $end = Get-OrchQualityStringEnd $Text $index }
        elseif ($ch -eq "'") { $end = Get-OrchQualityCharLiteralEnd $Text $index }
        if ($end -gt $index) {
            Add-OrchQualityBlank $builder $Text $index $end
            $i = $end
            $last = $end
            continue
        }
        [void]$builder.Append($ch)
        $i = $index + 1
        $last = $i
    }
    return $builder.ToString()
}

function Get-OrchQualityComplexityScore {
    param([string] $Body)
    if ([string]::IsNullOrWhiteSpace($Body)) { return 0 }
    $score = 0
    foreach ($found in [regex]::Matches($Body, '\b(?:if|for|foreach|while|do|switch|catch|goto)\b')) {
        $before = $Body.Substring(0, $found.Index)
        $depth = ([regex]::Matches($before, '\{')).Count - ([regex]::Matches($before, '\}')).Count
        if ($depth -lt 0) { $depth = 0 }
        $score += 1 + $depth
    }
    $score += ([regex]::Matches($Body, '\belse\b(?!\s*if\b)')).Count
    foreach ($segment in ($Body -split '[;{}]')) {
        $operators = [regex]::Matches($segment, '&&|\|\|')
        if ($operators.Count -eq 0) { continue }
        $kinds = @{}
        foreach ($operator in $operators) { $kinds[$operator.Value] = $true }
        $score += $kinds.Count
    }
    $score += ([regex]::Matches($Body, '\?(?![\.\?])[^;{}]*?:')).Count
    return $score
}

function Get-OrchQualityCsharpMethods {
    param([string] $Text)
    $clean = Remove-OrchQualityCsharpNoise $Text
    $methods = New-Object System.Collections.Generic.List[object]
    $pattern = '(?m)^[ \t]*(?:\[[^\]]*\][ \t]*)*(?:(?:public|private|protected|internal|static|virtual|override|async|sealed|abstract|partial|extern|unsafe|new|readonly)\s+)+(?:[A-Za-z_][A-Za-z0-9_<>\[\],\.\?]*\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*\(([^;{}()]*)\)\s*(?:\r?\n[ \t]*)?\{'
    $line = 1
    $scannedTo = 0
    foreach ($found in [regex]::Matches($clean, $pattern)) {
        while ($scannedTo -lt $found.Index) {
            if ($clean[$scannedTo] -eq "`n") { $line++ }
            $scannedTo++
        }
        $open = $found.Index + $found.Length - 1
        $depth = 0
        $close = -1
        for ($i = $open; $i -lt $clean.Length; $i++) {
            if ($clean[$i] -eq '{') { $depth++ }
            elseif ($clean[$i] -eq '}') {
                $depth--
                if ($depth -eq 0) { $close = $i; break }
            }
        }
        if ($close -lt 0) { continue }
        $body = $clean.Substring($open + 1, $close - $open - 1)
        $paramText = $found.Groups[2].Value.Trim()
        $paramCount = 0
        if ($paramText.Length -gt 0) { $paramCount = @($paramText -split ',').Count }
        $name = $found.Groups[1].Value
        $methods.Add([pscustomobject]@{
            method = $name
            line = $line
            score = (Get-OrchQualityComplexityScore $body)
            key = ($name + '#' + $paramCount)
        })
    }
    return $methods.ToArray()
}

function Get-OrchQualityComplexityScan {
    param($CsFiles, [string] $RepoRoot, [string] $BaseRev = '', $Budget = $null)
    $partial = $false
    $offenders = New-Object System.Collections.Generic.List[object]
    foreach ($file in @($CsFiles)) {
        if (Test-OrchQualityBudgetExhausted $Budget) { $partial = $true; break }
        $text = $null
        try { $text = [IO.File]::ReadAllText($file.fullPath) } catch { $partial = $true; continue }
        foreach ($method in @(Get-OrchQualityCsharpMethods $text)) {
            if ($method.score -le 15) { continue }
            $offenders.Add([pscustomobject]@{
                file = $file.path; line = $method.line; method = $method.method
                score = $method.score; key = $method.key
            })
        }
    }

    $newOver = $null
    if (-not [string]::IsNullOrWhiteSpace($BaseRev)) {
        $newOver = 0
        $baseSets = @{}
        foreach ($offender in $offenders) {
            if (Test-OrchQualityBudgetExhausted $Budget) { $partial = $true; break }
            if (-not $baseSets.ContainsKey($offender.file)) {
                $baseText = Get-OrchQualityGitFileText $RepoRoot $BaseRev $offender.file
                $set = @{}
                if ($null -ne $baseText) {
                    foreach ($baseMethod in @(Get-OrchQualityCsharpMethods $baseText)) {
                        if ($baseMethod.score -gt 15) { $set[$baseMethod.key] = $true }
                    }
                }
                $baseSets[$offender.file] = $set
            }
            if (-not $baseSets[$offender.file].ContainsKey($offender.key)) { $newOver++ }
        }
    }

    $total = $offenders.Count
    return [pscustomobject]@{
        partial = $partial
        over15 = $total
        newOver15 = $newOver
        offenders = $offenders.ToArray()
    }
}
