# Scales only explicit px font sizes in CSS declarations; URLs, strings and comments are shielded.
function Get-OrchTypographyScaledPx {
    param([string] $Value)
    $number = [double]::Parse($Value.Substring(0, $Value.Length - 2), [Globalization.CultureInfo]::InvariantCulture)
    if ($number -lt 8) { return $Value }
    $scaled = $number * 1.12
    if ($number -ge 9) { $scaled = [math]::Max(12.0, $scaled) }
    $scaled = [math]::Round($scaled * 2, 0, [MidpointRounding]::AwayFromZero) / 2
    return $scaled.ToString('0.#', [Globalization.CultureInfo]::InvariantCulture) + 'px'
}
function ConvertTo-OrchUsageTypographyCss {
    param([AllowNull()][string] $Css)
    if ($null -eq $Css -or $Css.Length -eq 0) { return $Css }
    $protected = New-Object 'System.Collections.Generic.List[string]'
    $tokenPrefix = '__ORCH_CSS_PROTECTED_' + [guid]::NewGuid().ToString('N') + '_'
    $protectPattern = @'
(?is)/\*.*?\*/|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|url\([^)]*\)
'@
    $Css = [regex]::Replace($Css, $protectPattern, [System.Text.RegularExpressions.MatchEvaluator]{
        param($match)
        $index = $protected.Count
        $protected.Add($match.Value)
        return $tokenPrefix + $index.ToString() + '__'
    })
    $shorthand = '(?i)(?<prefix>(?:^|[;{])\s*font\s*:\s*(?:(?:normal|italic|oblique|small-caps|bold|bolder|lighter|[1-9]00|condensed|expanded|ultra-condensed|extra-condensed|semi-condensed|semi-expanded|extra-expanded|ultra-expanded)\s+)*)(?<size>\d+(?:\.\d+)?px)(?![\w.-])'
    $Css = [regex]::Replace($Css, $shorthand, [System.Text.RegularExpressions.MatchEvaluator]{
        param($match)
        return $match.Groups['prefix'].Value + (Get-OrchTypographyScaledPx $match.Groups['size'].Value)
    })
    $Css = [regex]::Replace($Css, '(?i)(?<prefix>(?:^|[;{])\s*font-size\s*:\s*)(?<size>\d+(?:\.\d+)?px)(?![\w.-])', [System.Text.RegularExpressions.MatchEvaluator]{
        param($match)
        return $match.Groups['prefix'].Value + (Get-OrchTypographyScaledPx $match.Groups['size'].Value)
    })
    for ($i = 0; $i -lt $protected.Count; $i++) { $Css = $Css.Replace($tokenPrefix + $i.ToString() + '__', $protected[$i]) }
    return $Css
}
