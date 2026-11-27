# OrchDispatchCode.ps1 - dispatch code scoring and the mechanical grounding check. Windows PowerShell 5.1 only.
# Reads state and returns objects only: no file, record, thread, mailbox or launch write lives here.

if (-not (Test-Path function:Get-OrchSummaryGrounding)) {
    $s = Join-Path $PSScriptRoot 'OrchSummaryCheck.ps1'
    if ([IO.File]::Exists($s)) { . $s }
}

function Get-OrchDispatchCodeValue {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) { if ($Object.Contains($Name)) { return $Object[$Name] }; return $Default }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -ne $property) { return $property.Value }
    return $Default
}

function Add-OrchDispatchCodeFact {
    param($List, $Seen, [string] $Text, [string] $Source)
    $value = ([string]$Text).Trim()
    if ($value -eq '' -or $Seen.ContainsKey($value.ToLowerInvariant())) { return }
    $Seen[$value.ToLowerInvariant()] = $true
    $null = $List.Add([pscustomobject]@{ text = $value; source = [string]$Source })
}

function ConvertTo-OrchDispatchPathKey {
    param([string] $Path)
    $text = ([string]$Path).Trim()
    if ($text -eq '') { return '' }
    $text = [regex]::Replace($text.Replace('\', '/'), '/{2,}', '/').Trim()
    $text = $text.TrimStart([char[]]@('"', "'", '`', '(', '[', '{', '<'))
    $text = $text.TrimEnd([char[]]@('"', "'", '`', ')', ']', '}', '>', ',', ';', ':', '.', '|'))
    return $text.Trim().ToLowerInvariant()
}

function Get-OrchDispatchBaseName {
    param([string] $Path)
    $text = ([string]$Path).Replace('\', '/')
    $index = $text.LastIndexOf('/')
    if ($index -ge 0) { return $text.Substring($index + 1).ToLowerInvariant() }
    return $text.ToLowerInvariant()
}

function Test-OrchDispatchPathMatch {
    param([string] $Left, [string] $Right)
    if ([string]::IsNullOrWhiteSpace($Left) -or [string]::IsNullOrWhiteSpace($Right)) { return $false }
    if ($Left -eq $Right) { return $true }
    # A bare basename is a basename hit (+4), not an exact path hit (+6).
    $short = $Left; $long = $Right
    if ($Left.Length -gt $Right.Length) { $short = $Right; $long = $Left }
    if (-not $short.Contains('/')) { return $false }
    return $long.EndsWith('/' + $short, [StringComparison]::Ordinal)
}

function Test-OrchDispatchFolderMatch {
    param([string] $TaskPath, [string] $Folder)
    $left = ([string]$TaskPath).TrimEnd('/')
    $right = ([string]$Folder).TrimEnd('/')
    if ($left -eq '' -or $right -eq '') { return $false }
    if ($left -eq $right) { return $true }
    return ($left.StartsWith($right + '/', [StringComparison]::Ordinal) -or $left.IndexOf('/' + $right + '/', [StringComparison]::Ordinal) -ge 0 -or $right.StartsWith($left + '/', [StringComparison]::Ordinal))
}

function Test-OrchDispatchTermInText {
    param([string] $Text, [string] $Term)
    if ([string]::IsNullOrWhiteSpace($Text) -or [string]::IsNullOrWhiteSpace($Term)) { return $false }
    if ($Term -match '^[A-Za-z0-9_]+$') { return [regex]::IsMatch($Text, '(?i)(?<![A-Za-z0-9_])' + [regex]::Escape($Term) + '(?![A-Za-z0-9_])') }
    return ($Text.IndexOf($Term, [StringComparison]::OrdinalIgnoreCase) -ge 0)
}

function Get-OrchDispatchTaskPaths {
    param([string] $Task, $Files)
    $out = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    $add = { param([string] $value) $key = ConvertTo-OrchDispatchPathKey $value; if ($key -ne '' -and -not $seen.ContainsKey($key)) { $seen[$key] = $true; $null = $out.Add($key) } }
    foreach ($item in @($Files)) { if ($null -eq $item) { continue }; foreach ($part in ([string]$item -split '[\r\n;,]+')) { & $add $part } }
    $patterns = @(
        '(?i)\b[A-Za-z]:[\\/][^\s"''<>|,;]+',
        '(?i)\\\\[^\s"''<>|,;]+',
        '(?i)(?<![\w/\\])[A-Za-z0-9_.@-]+(?:[\\/][A-Za-z0-9_.@-]+)+',
        '(?i)(?<![\w./\\-])[A-Za-z0-9_.-]+\.(?:ps1|psm1|json|jsonl|md|txt|cs|js|ts|yml|yaml|png|jpe?g|log|exe|dll|prefab|asset|unity|shader|css|html)(?![\w/\\-])'
    )
    foreach ($pattern in $patterns) { foreach ($match in [regex]::Matches([string]$Task, $pattern)) { & $add ([string]$match.Value) } }
    return @($out.ToArray())
}

function Get-OrchDispatchCodeScore {
    param([string] $Task, $Files, $Profile)
    $out = [ordered]@{ score = 0.0; fileHits = 0; folderHits = 0; wordHits = 0; labHits = 0; facts = @() }
    if ($null -eq $Profile) { return [pscustomobject]$out }
    $facts = New-Object 'System.Collections.Generic.List[object]'
    $seen = @{}; $usedFiles = @{}; $usedFolders = @{}
    $paths = @(Get-OrchDispatchTaskPaths -Task $Task -Files $Files)
    $profileFiles = @(Get-OrchDispatchCodeValue $Profile 'files' @())
    $profileFolders = @(Get-OrchDispatchCodeValue $Profile 'folders' @())
    $profileSystems = @(Get-OrchDispatchCodeValue $Profile 'systems' @())
    $profileLabs = @(Get-OrchDispatchCodeValue $Profile 'labs' @())
    if ($profileLabs.Count -eq 0) {
        $singleLab = [string](Get-OrchDispatchCodeValue $Profile 'lab' '')
        if (-not [string]::IsNullOrWhiteSpace($singleLab)) { $profileLabs = @($singleLab) }
    }
    foreach ($path in $paths) {
        $bestFile = ''; $bestKey = ''; $points = 0
        foreach ($file in $profileFiles) {
            $key = ConvertTo-OrchDispatchPathKey ([string]$file)
            if ($key -ne '' -and (Test-OrchDispatchPathMatch $path $key)) { $bestFile = [string]$file; $bestKey = $key; $points = 6; break }
        }
        if ($bestFile -eq '') {
            $base = Get-OrchDispatchBaseName $path
            if ($base.Contains('.')) {
                foreach ($file in $profileFiles) {
                    $key = ConvertTo-OrchDispatchPathKey ([string]$file)
                    if ((Get-OrchDispatchBaseName $key) -eq $base) { $bestFile = [string]$file; $bestKey = $key; $points = 4; break }
                }
            }
        }
        if ($bestFile -ne '' -and -not $usedFiles.ContainsKey($bestKey)) {
            $usedFiles[$bestKey] = $true; $out.score += $points; $out.fileHits++
            Add-OrchDispatchCodeFact -List $facts -Seen $seen -Text $bestFile -Source 'file'
        }
        $bestFolder = ''; $bestRaw = ''
        foreach ($folder in $profileFolders) {
            $key = (ConvertTo-OrchDispatchPathKey ([string]$folder)).TrimEnd('/')
            if ($key -ne '' -and (Test-OrchDispatchFolderMatch $path $key) -and $key.Length -gt $bestFolder.Length) { $bestFolder = $key; $bestRaw = [string]$folder }
        }
        if ($bestFolder -ne '' -and -not $usedFolders.ContainsKey($bestFolder)) {
            $usedFolders[$bestFolder] = $true; $out.score += 2; $out.folderHits++
            Add-OrchDispatchCodeFact -List $facts -Seen $seen -Text $bestRaw -Source 'folder'
        }
    }
    $hay = [string]$Task
    if ($paths.Count -gt 0) { $hay += "`n" + ($paths -join "`n") }
    $usedWords = @{}
    foreach ($system in $profileSystems) {
        $term = ([string]$system).Trim()
        if ($term.Length -lt 2 -or $usedWords.ContainsKey($term.ToLowerInvariant())) { continue }
        if (-not (Test-OrchDispatchTermInText -Text $hay -Term $term)) { continue }
        $usedWords[$term.ToLowerInvariant()] = $true; $out.wordHits++; $out.score += 1
        Add-OrchDispatchCodeFact -List $facts -Seen $seen -Text $term -Source 'system'
        if ($out.wordHits -ge 6) { break }
    }
    $labHay = ([string]$Task).Replace('\', '/').ToLowerInvariant()
    foreach ($lab in $profileLabs) {
        $key = (ConvertTo-OrchDispatchPathKey ([string]$lab)).TrimEnd('/')
        if ($key.Length -lt 2) { continue }
        $hit = ($labHay.IndexOf($key, [StringComparison]::Ordinal) -ge 0)
        if (-not $hit) { foreach ($path in $paths) { if (Test-OrchDispatchFolderMatch $path $key) { $hit = $true; break } } }
        if (-not $hit) { continue }
        $out.labHits++; $out.score += 3
        Add-OrchDispatchCodeFact -List $facts -Seen $seen -Text ([string]$lab) -Source 'lab'
    }
    $out.facts = @($facts.ToArray())
    return [pscustomobject]$out
}

function Get-OrchDispatchCodeReason {
    param([string] $Task, $Profile, $Facts)
    $items = @()
    foreach ($fact in @($Facts)) {
        if ($null -eq $fact) { continue }
        if ($fact -is [string]) { $items += [pscustomobject]@{ text = ([string]$fact).Trim(); source = '' } }
        else { $items += [pscustomobject]@{ text = ([string](Get-OrchDispatchCodeValue $fact 'text' '')).Trim(); source = ([string](Get-OrchDispatchCodeValue $fact 'source' '')).ToLowerInvariant() } }
    }
    if ($items.Count -eq 0 -and $null -ne $Profile) { $items = @((Get-OrchDispatchCodeScore -Task $Task -Profile $Profile).facts) }
    if ($items.Count -eq 0) { return '' }
    $notes = @()
    foreach ($kind in @('file', 'folder', 'system', 'lab')) {
        $limit = 2
        if ($kind -eq 'lab') { $limit = 1 }
        $notes += @($items | Where-Object { $_.source -eq $kind } | Select-Object -First $limit | ForEach-Object { $kind + ' ' + $_.text })
    }
    if ($notes.Count -eq 0) { $notes = @($items | Select-Object -First 4 | ForEach-Object { 'match ' + $_.text }) }
    while ((('code: ' + ($notes -join '; ')).Length -gt 260) -and $notes.Count -gt 1) { $notes = @($notes | Select-Object -First ($notes.Count - 1)) }
    $line = 'code: ' + ($notes -join '; ')
    if ($line.Length -gt 260) { $line = 'code: ' + (Get-OrchDispatchBaseName ($notes[0] -replace '^\w+ ', '')) }
    return ([regex]::Replace($line, '[\r\n]+', ' ')).Trim()
}

function Test-OrchDispatchReasonGrounded {
    param([string] $Reason, $Profile, [string] $Task, $Facts)
    if ([string]::IsNullOrWhiteSpace($Reason) -or -not (Test-Path function:Get-OrchSummaryGrounding)) { return $false }
    $list = New-Object 'System.Collections.Generic.List[object]'
    $seen = @{}; $names = @(); $state = ''
    if ($null -ne $Profile) {
        foreach ($field in @('name', 'title')) { Add-OrchDispatchCodeFact -List $list -Seen $seen -Text ([string](Get-OrchDispatchCodeValue $Profile $field '')) -Source ('profile.' + $field) }
        foreach ($field in @('systems', 'files', 'folders', 'labs', 'commits')) {
            foreach ($value in @(Get-OrchDispatchCodeValue $Profile $field @())) { Add-OrchDispatchCodeFact -List $list -Seen $seen -Text ([string]$value) -Source ('profile.' + $field) }
        }
        foreach ($field in @('sessionId', 'lab', 'baseSha', 'status')) { Add-OrchDispatchCodeFact -List $list -Seen $seen -Text ([string](Get-OrchDispatchCodeValue $Profile $field '')) -Source ('profile.' + $field) }
        $name = [string](Get-OrchDispatchCodeValue $Profile 'name' '')
        if ($name -ne '') { $names = @($name) }
        $state = [string](Get-OrchDispatchCodeValue $Profile 'state' '')
    }
    foreach ($fact in @($Facts)) {
        if ($null -eq $fact) { continue }
        if ($fact -is [string]) { Add-OrchDispatchCodeFact -List $list -Seen $seen -Text ([string]$fact) -Source 'code' }
        elseif ([string](Get-OrchDispatchCodeValue $fact 'kind' '') -ne 'status') { Add-OrchDispatchCodeFact -List $list -Seen $seen -Text ([string](Get-OrchDispatchCodeValue $fact 'text' '')) -Source ([string](Get-OrchDispatchCodeValue $fact 'source' 'code')) }
    }
    $status = ''
    switch ($state.Trim().ToLowerInvariant()) { 'running' { $status = 'running' }; 'waiting' { $status = 'waiting-on-user' } }
    $stateText = 'state unknown'
    if ($state -ne '') { $stateText = 'state ' + $state }
    $null = $list.Add([pscustomobject]@{ kind = 'status'; status = $status; text = $stateText; source = 'profile.state' })
    try { return [bool](Get-OrchSummaryGrounding -Summary $Reason -Facts @($list.ToArray()) -Input $Task -Names $names).ok }
    catch { return $false }
}
