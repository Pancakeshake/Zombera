# OrchWorkerAutoJson.ps1 - bounded, reparse-safe JSON reads for Worker Auto evidence.
# Windows PowerShell 5.1 only. No network, key, auth file or test-state import.

$script:OrchWorkerAutoFutureToleranceSeconds = 60
$script:OrchWorkerAutoAssignmentsMaxBytes = 262144
$script:OrchWorkerAutoTrialsMaxBytes = 4194304
$script:OrchWorkerAutoTrialMaxLines = 20000
$script:OrchWorkerAutoTrialMaxLineChars = 16384

function Get-OrchWorkerAutoMember {
    param($Object, [string] $Name)
    if ($null -eq $Object -or $Object -is [string] -or $Object -is [ValueType]) {
        return [pscustomobject]@{ present = $false; value = $null }
    }
    if ($Object -is [System.Collections.IDictionary]) {
        foreach ($key in @($Object.Keys)) {
            if ([string]$key -eq $Name) { return [pscustomobject]@{ present = $true; value = $Object[$key] } }
        }
        return [pscustomobject]@{ present = $false; value = $null }
    }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return [pscustomobject]@{ present = $false; value = $null } }
    return [pscustomobject]@{ present = $true; value = $property.Value }
}

function ConvertTo-OrchWorkerAutoNumber {
    param($Value, [double] $Min, [double] $Max)
    if ($null -eq $Value -or $Value -is [bool] -or $Value -is [string] -or
        $Value -is [DateTime] -or $Value -is [char]) { return [pscustomobject]@{ ok = $false; value = $null } }
    try { $number = [double]$Value } catch { return [pscustomobject]@{ ok = $false; value = $null } }
    if ([double]::IsNaN($number) -or [double]::IsInfinity($number)) {
        return [pscustomobject]@{ ok = $false; value = $null }
    }
    if ($number -lt $Min -or $number -gt $Max) { return [pscustomobject]@{ ok = $false; value = $null } }
    return [pscustomobject]@{ ok = $true; value = $number }
}

function ConvertTo-OrchWorkerAutoInteger {
    param($Value, [double] $Max)
    $number = ConvertTo-OrchWorkerAutoNumber $Value 0 $Max
    if (-not $number.ok) { return [pscustomobject]@{ ok = $false; value = $null } }
    if ([math]::Floor([double]$number.value) -ne [double]$number.value) {
        return [pscustomobject]@{ ok = $false; value = $null }
    }
    return [pscustomobject]@{ ok = $true; value = [long]$number.value }
}

function ConvertTo-OrchWorkerAutoUtc {
    param($Value)
    $when = [DateTime]::MinValue
    if ($Value -is [DateTime]) { $when = ([DateTime]$Value).ToUniversalTime() }
    elseif ($Value -is [string]) {
        $text = [string]$Value
        if ([string]::IsNullOrWhiteSpace($text) -or $text.Length -gt 64) { return $null }
        try {
            $when = [DateTime]::Parse($text, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
        } catch { return $null }
    } else { return $null }
    if ($when -eq [DateTime]::MinValue -or $when.Year -lt 2000) { return $null }
    return $when
}

function Test-OrchWorkerAutoFreshUtc {
    param([DateTime] $When, [DateTime] $NowUtc, [int] $MaxAgeSeconds)
    if ($When -eq [DateTime]::MinValue) { return $false }
    $age = ($NowUtc.ToUniversalTime() - $When.ToUniversalTime()).TotalSeconds
    if ($age -lt (-1 * $script:OrchWorkerAutoFutureToleranceSeconds)) { return $false }
    if ($age -gt $MaxAgeSeconds) { return $false }
    return $true
}

function Test-OrchWorkerAutoSafePath {
    param([string] $Root, [string] $Path, [long] $MaxBytes)
    try {
        $rootFull = [IO.Path]::GetFullPath([string]$Root).TrimEnd('\')
        $full = [IO.Path]::GetFullPath([string]$Path)
        if ([string]::IsNullOrWhiteSpace($rootFull) -or $full.Length -le ($rootFull.Length + 1)) { return $false }
        if (-not $full.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)) { return $false }
        $cursor = $full
        while ($true) {
            $attributes = [IO.File]::GetAttributes($cursor)
            if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
            $parent = [IO.Path]::GetDirectoryName($cursor)
            if ([string]::IsNullOrEmpty($parent) -or $parent.Length -lt $rootFull.Length -or $parent -eq $cursor) { break }
            $cursor = $parent
        }
        $attributes = [IO.File]::GetAttributes($rootFull)
        if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
        $info = New-Object IO.FileInfo($full)
        if (-not $info.Exists -or $info.Length -gt $MaxBytes) { return $false }
        return $true
    } catch { return $false }
}

function Read-OrchWorkerAutoText {
    param([string] $Root, [string] $Path, [long] $MaxBytes)
    $full = $null
    try { $full = [IO.Path]::GetFullPath($Path) } catch { return [pscustomobject]@{ ok = $false; text = '' } }
    if (-not (Test-OrchWorkerAutoSafePath -Root $Root -Path $full -MaxBytes $MaxBytes)) {
        return [pscustomobject]@{ ok = $false; text = '' }
    }
    $stream = $null
    try {
        $stream = [IO.File]::Open($full, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($stream.Length -gt $MaxBytes) { return [pscustomobject]@{ ok = $false; text = '' } }
        $bytes = New-Object byte[] ([int]$stream.Length)
        $read = 0
        while ($read -lt $bytes.Length) {
            $count = $stream.Read($bytes, $read, $bytes.Length - $read)
            if ($count -le 0) { break }
            $read += $count
        }
        return [pscustomobject]@{ ok = $true; text = (New-Object Text.UTF8Encoding($false, $false)).GetString($bytes, 0, $read) }
    } catch { return [pscustomobject]@{ ok = $false; text = '' } } finally {
        if ($null -ne $stream) { $stream.Dispose() }
    }
}

function Read-OrchWorkerAutoJson {
    param([string] $Root, [string] $Path, [long] $MaxBytes)
    $text = Read-OrchWorkerAutoText -Root $Root -Path $Path -MaxBytes $MaxBytes
    if (-not $text.ok -or [string]::IsNullOrWhiteSpace($text.text)) {
        return [pscustomobject]@{ ok = $false; value = $null; reason = 'missing, oversized or unsafe' }
    }
    if (Test-OrchWorkerAutoDuplicateJsonKeys $text.text) {
        return [pscustomobject]@{ ok = $false; value = $null; reason = 'duplicate key' }
    }
    try {
        $value = ConvertFrom-Json -InputObject $text.text -ErrorAction Stop
        if ($null -eq $value) { return [pscustomobject]@{ ok = $false; value = $null; reason = 'empty' } }
        return [pscustomobject]@{ ok = $true; value = $value; reason = '' }
    } catch { return [pscustomobject]@{ ok = $false; value = $null; reason = 'invalid json' } }
}

# Decode one JSON string body (the text between quotes) so an escaped duplicate key
# such as "\u0073core" is still recognised as "score".
function ConvertFrom-OrchWorkerAutoJsonKey {
    param([string] $Text)
    $builder = New-Object Text.StringBuilder
    $index = 0
    while ($index -lt $Text.Length) {
        $character = $Text[$index]
        if ($character -ne '\') { [void]$builder.Append($character); $index++; continue }
        if ($index + 1 -ge $Text.Length) { return $null }
        $next = $Text[$index + 1]
        if ($next -eq '"' -or $next -eq '\' -or $next -eq '/') { [void]$builder.Append($next); $index += 2; continue }
        if ($next -eq 'b') { [void]$builder.Append([char]8); $index += 2; continue }
        if ($next -eq 'f') { [void]$builder.Append([char]12); $index += 2; continue }
        if ($next -eq 'n') { [void]$builder.Append([char]10); $index += 2; continue }
        if ($next -eq 'r') { [void]$builder.Append([char]13); $index += 2; continue }
        if ($next -eq 't') { [void]$builder.Append([char]9); $index += 2; continue }
        if ($next -eq 'u') {
            if ($index + 5 -ge $Text.Length) { return $null }
            $code = 0
            if (-not [int]::TryParse($Text.Substring($index + 2, 4), [Globalization.NumberStyles]::HexNumber,
                [Globalization.CultureInfo]::InvariantCulture, [ref]$code)) { return $null }
            [void]$builder.Append([char]$code)
            $index += 6
            continue
        }
        return $null
    }
    return $builder.ToString()
}

# JSON text must not repeat a key inside one object: ConvertFrom-Json silently keeps the
# last one, including for an escaped spelling such as "\u0073core".
function Test-OrchWorkerAutoDuplicateJsonKeys {
    param([string] $Line)
    $stack = New-Object System.Collections.ArrayList
    $inString = $false
    $escaped = $false
    $start = 0
    for ($index = 0; $index -lt $Line.Length; $index++) {
        $character = $Line[$index]
        if (-not $inString) {
            if ($character -eq '{') { [void]$stack.Add(@{}); continue }
            if ($character -eq '[') { [void]$stack.Add($null); continue }
            if ($character -eq '}' -or $character -eq ']') {
                if ($stack.Count -gt 0) { $stack.RemoveAt($stack.Count - 1) }
                continue
            }
            if ($character -eq '"') { $inString = $true; $start = $index + 1; $escaped = $false }
            continue
        }
        if ($escaped) { $escaped = $false; continue }
        if ($character -eq '\') { $escaped = $true; continue }
        if ($character -ne '"') { continue }
        $inString = $false
        $after = $index + 1
        while ($after -lt $Line.Length -and [char]::IsWhiteSpace($Line[$after])) { $after++ }
        if ($after -ge $Line.Length -or $Line[$after] -ne ':') { continue }
        $key = ConvertFrom-OrchWorkerAutoJsonKey $Line.Substring($start, $index - $start)
        if ($null -eq $key) { return $true }
        if ($stack.Count -eq 0) { return $true }
        $current = $stack[$stack.Count - 1]
        if ($null -eq $current) { return $true }
        $key = $key.ToLowerInvariant()
        if ($current.ContainsKey($key)) { return $true }
        $current[$key] = $true
    }
    return $false
}

# A structurally broken ledger (unparseable line, duplicate key, oversized line or too
# many lines) is unavailable in full; semantic record faults are ignored by the caller.
function Read-OrchWorkerAutoJsonLines {
    param([string] $Root, [string] $Path)
    $text = Read-OrchWorkerAutoText -Root $Root -Path $Path -MaxBytes $script:OrchWorkerAutoTrialsMaxBytes
    if (-not $text.ok) { return [pscustomobject]@{ ok = $false; rows = @(); reason = 'missing, oversized or unsafe' } }
    $rows = @()
    $count = 0
    foreach ($raw in @($text.text -split "`n")) {
        $line = ([string]$raw).TrimEnd("`r")
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $count++
        if ($count -gt $script:OrchWorkerAutoTrialMaxLines) {
            return [pscustomobject]@{ ok = $false; rows = @(); reason = 'too many lines' }
        }
        if ($line.Length -gt $script:OrchWorkerAutoTrialMaxLineChars) {
            return [pscustomobject]@{ ok = $false; rows = @(); reason = 'oversized line' }
        }
        if (Test-OrchWorkerAutoDuplicateJsonKeys $line) {
            return [pscustomobject]@{ ok = $false; rows = @(); reason = 'duplicate key' }
        }
        try { $rows += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) }
        catch { return [pscustomobject]@{ ok = $false; rows = @(); reason = 'malformed line' } }
    }
    return [pscustomobject]@{ ok = $true; rows = @($rows); reason = '' }
}
