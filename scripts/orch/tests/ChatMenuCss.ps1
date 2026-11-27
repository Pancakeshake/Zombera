# ChatMenuCss.ps1 - shared CSS/hidden-rule helpers for the Chat menu tests.
# Dot-source only: functions only, no top-level action, no output, no lab guard call.

function Get-ChatCssRules([string] $Css) {
    $rules = New-Object System.Collections.Generic.List[object]
    # Drop /* ... */ comments first: a brace in prose (e.g. "e.g. .x{display:flex}")
    # would otherwise be parsed as a rule and hide the rule that follows it.
    $clean = [regex]::Replace($Css, '(?s)/\*.*?\*/', '')
    foreach ($m in [regex]::Matches($clean, '(?s)([^{}]+)\{([^{}]*)\}')) {
        $selector = $m.Groups[1].Value.Trim()
        $declarations = $m.Groups[2].Value.Trim()
        if ($selector.Length -eq 0) { continue }
        if ($selector.StartsWith('@')) { continue }
        $rules.Add([pscustomobject]@{ Selector = $selector; Declarations = $declarations })
    }
    return $rules.ToArray()
}

function Test-ChatPageHiddenRule([string] $Css) {
    $rulePattern = '(?i)(^|;)\s*display\s*:\s*none\s*!important\s*(;|$)'
    foreach ($rule in (Get-ChatCssRules $Css)) {
        if ($rule.Selector -notmatch '^\s*\*?\[hidden\]\s*$') { continue }
        if ($rule.Declarations -match $rulePattern) { return $true }
    }
    return $false
}

function Test-ChatClassHiddenRule([string] $Css, [string] $Class) {
    if ([string]::IsNullOrWhiteSpace($Class)) { return $false }
    $selectorPattern = '\.' + [regex]::Escape($Class.Trim()) + '\[hidden\]'
    $displayPattern = '(?i)(^|;)\s*display\s*:\s*none\s*(?:!important\s*)?(;|$)'
    foreach ($rule in (Get-ChatCssRules $Css)) {
        if ($rule.Selector -notmatch $selectorPattern) { continue }
        if ($rule.Declarations -match $displayPattern) { return $true }
    }
    return $false
}

function Get-ChatHiddenScope([string] $Js, $Scopes, [int] $Index) {
    $best = $Js
    $bestLength = [int]::MaxValue
    foreach ($s in $Scopes) {
        if ($s.Start -lt $Index -and $Index -lt $s.End) {
            $length = $s.End - $s.Start
            if ($length -lt $bestLength) {
                $bestLength = $length
                $best = $Js.Substring($s.Start, $length + 1)
            }
        }
    }
    return $best
}

function Get-ChatHiddenToggledClasses([string] $Html, [string] $Js) {
    $set = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

    # Function bodies let a q() lookup be scoped: init's menu=q("chat-menu") must not
    # borrow a menu.hidden that actually belongs to actionMenu's el()-created menu.
    $scopes = New-Object System.Collections.Generic.List[object]
    foreach ($fm in [regex]::Matches($Js, '(?i)\bfunction\b[^{};]*\{')) {
        $open = $fm.Index + $fm.Length - 1
        $depth = 0
        for ($i = $open; $i -lt $Js.Length; $i++) {
            if ($Js[$i] -eq '{') { $depth++ }
            elseif ($Js[$i] -eq '}') {
                $depth--
                if ($depth -eq 0) {
                    $scopes.Add([pscustomobject]@{ Start = $open; End = $i })
                    break
                }
            }
        }
    }

    # 1. var NAME = el("tag", "class list") where NAME.hidden is used.
    $elPattern = '(?i)\b(?:var|let|const)\s+([A-Za-z_$][\w$]*)\s*=\s*el\s*\(\s*["''][^"'']*["'']\s*,\s*["'']([^"'']*)["'']\s*\)'
    foreach ($m in [regex]::Matches($Js, $elPattern)) {
        $name = $m.Groups[1].Value
        $hiddenPattern = '(?<![\w$])' + [regex]::Escape($name) + '\s*\.\s*hidden\b'
        $scope = Get-ChatHiddenScope $Js $scopes $m.Index
        if (-not [regex]::IsMatch($scope, $hiddenPattern)) { continue }
        foreach ($token in ($m.Groups[2].Value -split '\s+')) {
            if (-not [string]::IsNullOrWhiteSpace($token)) { [void]$set.Add($token) }
        }
    }

    # Build id -> class map from rendered tags that carry both id and class.
    $idClasses = @{}
    foreach ($tagMatch in [regex]::Matches($Html, '<[A-Za-z][^<>]*>')) {
        $tagText = $tagMatch.Value
        $idMatch = [regex]::Match($tagText, '(?i)\sid\s*=\s*(?:"([^"]*)"|''([^'']*)'')')
        if (-not $idMatch.Success) { continue }
        $id = $(if ($idMatch.Groups[1].Success) { $idMatch.Groups[1].Value } else { $idMatch.Groups[2].Value })
        if ([string]::IsNullOrWhiteSpace($id)) { continue }
        $classMatch = [regex]::Match($tagText, '(?i)\sclass\s*=\s*(?:"([^"]*)"|''([^'']*)'')')
        if (-not $classMatch.Success) { continue }
        $classText = $(if ($classMatch.Groups[1].Success) { $classMatch.Groups[1].Value } else { $classMatch.Groups[2].Value })
        if ([string]::IsNullOrWhiteSpace($classText)) { continue }
        if (-not $idClasses.ContainsKey($id)) {
            $idClasses[$id] = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        }
        foreach ($token in ($classText -split '\s+')) {
            if (-not [string]::IsNullOrWhiteSpace($token)) { [void]$idClasses[$id].Add($token) }
        }
    }

    # 2. NAME = q("id") or NAME = document.getElementById("id") where NAME.hidden is used.
    #    The negative lookbehind also catches later names in a comma-separated var list.
    $idPattern = '(?i)(?<![\w$.])([A-Za-z_$][\w$]*)\s*=\s*(?:q|document\s*\.\s*getElementById)\s*\(\s*["'']([^"'']+)["'']\s*\)'
    foreach ($m in [regex]::Matches($Js, $idPattern)) {
        $name = $m.Groups[1].Value
        $hiddenPattern = '(?<![\w$])' + [regex]::Escape($name) + '\s*\.\s*hidden\b'
        $scope = Get-ChatHiddenScope $Js $scopes $m.Index
        if (-not [regex]::IsMatch($scope, $hiddenPattern)) { continue }
        $id = $m.Groups[2].Value.Trim()
        if (-not $idClasses.ContainsKey($id)) { continue }
        foreach ($token in $idClasses[$id]) { [void]$set.Add($token) }
    }

    # 3. querySelectorAll(".class") with .hidden in the following ~300 characters.
    foreach ($m in [regex]::Matches($Js, '(?i)querySelectorAll\s*\(\s*["'']\.([A-Za-z_][\w-]*)["'']\s*\)')) {
        $start = $m.Index + $m.Length
        $length = [Math]::Min(300, $Js.Length - $start)
        if ($length -le 0) { continue }
        if ($Js.Substring($start, $length) -match '(?i)\.\s*hidden\b') {
            [void]$set.Add($m.Groups[1].Value)
        }
    }

    $sorted = [string[]]@($set | Sort-Object)
    return $sorted
}

function Get-ChatHiddenViolations([string] $Css, [string] $Html, [string] $Js) {
    $violations = New-Object System.Collections.Generic.List[string]
    if (-not (Test-ChatPageHiddenRule $Css)) {
        $rules = Get-ChatCssRules $Css
        foreach ($class in (Get-ChatHiddenToggledClasses $Html $Js)) {
            if (Test-ChatClassHiddenRule $Css $class) { continue }
            $hasDisplay = $false
            foreach ($rule in $rules) {
                $tokens = [regex]::Matches($rule.Selector, '\.([A-Za-z_][\w-]*)')
                $named = $false
                foreach ($token in $tokens) {
                    if ([string]::Equals($token.Groups[1].Value, $class, [StringComparison]::OrdinalIgnoreCase)) {
                        $named = $true
                        break
                    }
                }
                if (-not $named) { continue }
                foreach ($d in [regex]::Matches($rule.Declarations, '(?i)(?:^|;)\s*display\s*:\s*([^;]*)')) {
                    $value = $d.Groups[1].Value.Trim()
                    $value = ($value -replace '(?i)\s*!important\s*$', '').Trim()
                    if ($value.Length -gt 0 -and $value -ne 'none') {
                        $hasDisplay = $true
                        break
                    }
                }
                if ($hasDisplay) { break }
            }
            if ($hasDisplay) { [void]$violations.Add($class) }
        }
    }
    $sorted = [string[]]@($violations | Sort-Object)
    return $sorted
}
