# OrchChatProgressPaths.ps1 - safe path, run-id, timestamp and public-text helpers.
# Read-only. Windows PowerShell 5.1 only.
# A caller-supplied HTTP query never reaches these helpers as a filesystem path: run and
# lab paths come only from trusted orch records, and every read is canonical + reparse checked.

$script:OrchProgressRunPattern = '^\d{8}-\d{6}-\d+$'
$script:OrchProgressTextMax = 500
$script:OrchProgressTitleMax = 80
$script:OrchProgressSourceMax = 40
$script:OrchProgressUtcFormat = 'yyyy-MM-ddTHH:mm:ss.fffZ'

function Get-OrchProgressProp {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    if ($null -ne $Object.PSObject.Properties[$Name]) { return $Object.$Name }
    return $Default
}

function Format-OrchProgressUtc {
    param([DateTime] $Value)
    return $Value.ToUniversalTime().ToString($script:OrchProgressUtcFormat, [Globalization.CultureInfo]::InvariantCulture)
}

function ConvertTo-OrchProgressUtc {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    try {
        return [DateTime]::Parse($Text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return $null }
}

# A bridge run directory leaf is yyyyMMdd-HHmmss-<pid>, stamped in local time by the
# bridge. Parsing it is deterministic; a PID may be reused, so callers must still prove
# the live process creation and exact task/run before calling it running.
function Get-OrchProgressRunIdentity {
    param([string] $RunId)
    if ([string]::IsNullOrWhiteSpace($RunId) -or $RunId -notmatch $script:OrchProgressRunPattern) { return $null }
    $m = [regex]::Match($RunId, '^(\d{8})-(\d{6})-(\d+)$')
    if (-not $m.Success) { return $null }
    $pidValue = 0
    if (-not [int]::TryParse($m.Groups[3].Value, [ref]$pidValue) -or $pidValue -le 0) { return $null }
    $local = [DateTime]::MinValue
    try {
        $local = [DateTime]::ParseExact($m.Groups[1].Value + $m.Groups[2].Value, 'yyyyMMddHHmmss',
            [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeLocal)
    } catch { return $null }
    return [pscustomobject]@{
        RunId = $RunId
        Pid = $pidValue
        StartedLocal = $local
        StartedUtc = $local.ToUniversalTime()
        StartedUtcText = (Format-OrchProgressUtc $local.ToUniversalTime())
    }
}

function Get-OrchProgressLocalStamp {
    param([DateTime] $Utc)
    return $Utc.ToLocalTime().ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-OrchProgressCappedText {
    param([string] $Text, [int] $Max = 0)
    $t = [string]$Text
    if ($Max -le 0) { $Max = $script:OrchProgressTextMax }
    if ($t.Length -le $Max) { return $t }
    $cut = $Max - 3
    if ($cut -lt 1) { return '' }
    # Do not split a surrogate pair at the cut.
    if ($cut -gt 0 -and [char]::IsHighSurrogate($t[$cut - 1])) { $cut-- }
    if ($cut -lt 1) { return '' }
    return $t.Substring(0, $cut).TrimEnd() + '...'
}

function Remove-OrchProgressSecret {
    param([string] $Text)
    $t = [string]$Text
    if ([string]::IsNullOrEmpty($t)) { return '' }
    # Private keys first, before their body can be split by the line rules.
    $t = [regex]::Replace($t,
        '(?is)-----BEGIN [A-Z0-9 ]{0,40}PRIVATE KEY-----.*?-----END [A-Z0-9 ]{0,40}PRIVATE KEY-----',
        '[redacted private key]')
    $t = [regex]::Replace($t, '(?i)\bBearer\s+[A-Za-z0-9._~+/\-=]{8,}', 'Bearer [redacted]')
    $t = [regex]::Replace($t, '(?i)\bsk-[A-Za-z0-9_-]{12,}', 'sk-[redacted]')
    $t = [regex]::Replace($t, '(?i)\bghp_[A-Za-z0-9]{16,}', 'ghp_[redacted]')
    $t = [regex]::Replace($t, '(?i)\bgithub_pat_[A-Za-z0-9_]{16,}', 'github_pat_[redacted]')
    $t = [regex]::Replace($t, '(?i)\bxox[baprs]-[A-Za-z0-9-]{8,}', 'xox-[redacted]')
    $t = [regex]::Replace($t, '\bAKIA[0-9A-Z]{16}\b', 'AKIA[redacted]')
    $t = [regex]::Replace($t,
        '(?i)\b(x-orch-token|authorization|api[_-]?key|access[_-]?token|secret|password|passwd|pwd)\b\s*[:=]\s*["'']?[^\s"'',;]{3,}',
        '$1=[redacted]')
    return $t
}

# Public text is one line, control characters removed, secrets redacted, then capped.
function ConvertTo-OrchProgressPublicText {
    param([string] $Text, [int] $Max = 0)
    if ($Max -le 0) { $Max = $script:OrchProgressTextMax }
    $t = [string]$Text
    if ([string]::IsNullOrWhiteSpace($t)) { return '' }
    $t = $t -replace "`r`n|`r|`n", ' '
    $t = $t -replace '[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]', ''
    $t = $t -replace '\s+', ' '
    $t = Remove-OrchProgressSecret $t
    $t = $t.Trim()
    if ($t.Length -eq 0) { return '' }
    return (Get-OrchProgressCappedText $t $Max)
}

function Test-OrchProgressReparse {
    param([string] $Path)
    try {
        $attrs = [IO.File]::GetAttributes($Path)
        return (($attrs -band [IO.FileAttributes]::ReparsePoint) -ne 0)
    } catch { return $true }
}

# Canonical containment plus a reparse check on the root and every existing descendant.
# A missing path, a reparse point, or a path outside the root is refused.
function Test-OrchProgressSafePath {
    param([string] $Root, [string] $Path)
    if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
        $pathFull = [IO.Path]::GetFullPath($Path)
    } catch { return $false }
    if (-not ($pathFull.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase) -or
        $pathFull.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase))) { return $false }
    if (Test-OrchProgressReparse $rootFull) { return $false }
    if ($pathFull.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    $rel = $pathFull.Substring($rootFull.Length).TrimStart('\')
    $current = $rootFull
    foreach ($segment in @($rel.Split('\'))) {
        if ([string]::IsNullOrWhiteSpace($segment)) { continue }
        $current = Join-Path $current $segment
        if (-not [IO.File]::Exists($current) -and -not [IO.Directory]::Exists($current)) { return $false }
        if (Test-OrchProgressReparse $current) { return $false }
    }
    return $true
}

function Test-OrchProgressStatePath {
    param([string] $Root, [string] $Path)
    return (Test-OrchProgressSafePath -Root $Root -Path $Path)
}

# Labs are trusted only from orch records and must be under A:\ZomberaTemp. A test-state
# root may use a fixture lab under that same test root; the URL cannot choose either.
function Test-OrchProgressLabPath {
    param([string] $Root, [string] $Lab)
    if ([string]::IsNullOrWhiteSpace($Lab)) { return $false }
    try { $labFull = [IO.Path]::GetFullPath($Lab).TrimEnd('\') } catch { return $false }
    $testMode = $false
    if (Test-Path function:Test-OrchUnderTestState) { $testMode = [bool](Test-OrchUnderTestState $Root) }
    if ($testMode) {
        # Fixture labs are siblings of the case state root under the same lab test-state.
        $m = [regex]::Match([string]$Root, '(?i)^(A:\\ZomberaTemp\\orch-lab[^\\]*\\test-state)(\\|$)')
        if ($m.Success) { return (Test-OrchProgressSafePath -Root $m.Groups[1].Value -Path $labFull) }
        return (Test-OrchProgressSafePath -Root $Root -Path $labFull)
    }
    return (Test-OrchProgressSafePath -Root 'A:\ZomberaTemp' -Path $labFull)
}

function Read-OrchProgressSmallJson {
    param([string] $Root, [string] $Path, [int] $MaxBytes = 65536)
    if (-not (Test-OrchProgressStatePath -Root $Root -Path $Path)) { return $null }
    $fs = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $length = [long]$fs.Length
        if ($length -le 0 -or $length -gt $MaxBytes) { return $null }
        $bytes = New-Object byte[] ([int]$length)
        $read = 0
        while ($read -lt $length) {
            $n = $fs.Read($bytes, $read, [int]($length - $read))
            if ($n -le 0) { break }
            $read += $n
        }
        $text = (New-Object Text.UTF8Encoding($false, $false)).GetString($bytes, 0, $read)
        $text = $text.TrimStart([char]0xFEFF)
        if ([string]::IsNullOrWhiteSpace($text)) { return $null }
        return (ConvertFrom-Json -InputObject $text -ErrorAction Stop)
    } catch { return $null } finally {
        if ($null -ne $fs) { $fs.Dispose() }
    }
}

function Read-OrchProgressSmallText {
    param([string] $Root, [string] $Path, [int] $MaxBytes = 65536)
    if (-not (Test-OrchProgressStatePath -Root $Root -Path $Path)) { return '' }
    $fs = $null; $reader = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $take = [Math]::Min([long]$MaxBytes, [long]$fs.Length)
        $bytes = New-Object byte[] ([int]$take)
        $read = 0
        while ($read -lt $take) {
            $n = $fs.Read($bytes, $read, [int]($take - $read))
            if ($n -le 0) { break }
            $read += $n
        }
        $reader = New-Object IO.StreamReader((New-Object IO.MemoryStream($bytes, 0, $read)), [Text.Encoding]::UTF8, $true)
        return $reader.ReadToEnd()
    } catch { return '' } finally {
        if ($null -ne $reader) { $reader.Dispose() } elseif ($null -ne $fs) { $fs.Dispose() }
    }
}

# Terminal state is provider/bridge evidence only, never a final message alone. The
# success rules mirror the existing collector: Codex needs explicit ok=true and
# exitCode=0; any failure flag or guard trip is failed; no record is not success.
function Get-OrchProgressTerminalState {
    param([string] $RunDir, [string] $Provider = '')
    $result = [pscustomobject]@{ Status = 'none'; Source = '' }
    if ([string]::IsNullOrWhiteSpace($RunDir) -or -not [IO.Directory]::Exists($RunDir)) { return $result }
    $runJson = Join-Path $RunDir 'run.json'
    if (Test-OrchProgressSafePath -Root $RunDir -Path $runJson) {
        $jsonLength = -1
        try { $jsonLength = ([IO.FileInfo]$runJson).Length } catch { $jsonLength = -1 }
        if ($jsonLength -gt 65536 -or $jsonLength -lt 0) {
            # Oversized/unreadable terminal evidence is unknown, never success.
            $result.Status = 'unknown'; $result.Source = 'run.json'; return $result
        }
        $record = Read-OrchProgressSmallJson -Root $RunDir -Path $runJson -MaxBytes 65536
        if ($null -eq $record) { $result.Status = 'unknown'; $result.Source = 'run.json'; return $result }
        try {
            $okProp = $record.PSObject.Properties['ok']
            $exitProp = $record.PSObject.Properties['exitCode']
            if ($null -ne $okProp -or $null -ne $exitProp) {
                $okValid = ($null -ne $okProp -and $okProp.Value -is [bool])
                $exit = 0
                $exitValid = ($null -eq $exitProp -or
                    ($exitProp.Value -is [int] -or $exitProp.Value -is [long]))
                $hasExit = ($null -ne $exitProp)
                if ($hasExit -and $exitValid) { $exit = [int]$exitProp.Value }
                $badFlag = $false
                foreach ($flag in @('timedOut', 'startHung', 'emptyRun')) {
                    $prop = $record.PSObject.Properties[$flag]
                    if ($null -ne $prop -and [bool]$prop.Value) { $badFlag = $true; break }
                }
                foreach ($guardName in @('slotGuard', 'liveGuard')) {
                    $guard = $record.PSObject.Properties[$guardName]
                    if ($null -ne $guard -and $null -ne $guard.Value -and
                        $null -ne $guard.Value.PSObject.Properties['tripped'] -and [bool]$guard.Value.tripped) {
                        $badFlag = $true; break
                    }
                }
                if (-not $okValid -or -not $exitValid) {
                    $result.Status = 'unknown'; $result.Source = 'run.json'; return $result
                }
                $success = ([bool]$okProp.Value -and -not $badFlag -and $hasExit -and $exit -eq 0)
                if ($success) {
                    $result.Status = 'completed'; $result.Source = 'run.json'
                } else {
                    $result.Status = 'failed'; $result.Source = 'run.json'
                }
                return $result
            }
        } catch { }
    }
    $summary = Join-Path $RunDir 'summary.txt'
    if (Test-OrchProgressSafePath -Root $RunDir -Path $summary) {
        $summaryLength = -1
        try { $summaryLength = ([IO.FileInfo]$summary).Length } catch { $summaryLength = -1 }
        if ($summaryLength -gt 65536 -or $summaryLength -lt 0) {
            $result.Status = 'unknown'; $result.Source = 'summary'; return $result
        }
        $text = Read-OrchProgressSmallText -Root $RunDir -Path $summary -MaxBytes 65536
        if (-not [string]::IsNullOrWhiteSpace($text)) {
            $lines = @($text -split "`r?`n")
            if ($Provider -in @('codex', 'antigravity')) { $result.Status = 'unknown'; $result.Source = 'summary'; return $result }
            $expectedRun = ''
            try { $expectedRun = [IO.Path]::GetFullPath($RunDir).TrimEnd('\') } catch { }
            $footerIndex = -1
            for ($i = 0; $i -lt $lines.Count; $i++) {
                if ($lines[$i] -match '^\s*(?:finalrun|run):\s*(.*?)\s*$') {
                    $candidate = ''
                    try { $candidate = [IO.Path]::GetFullPath($Matches[1].Trim()).TrimEnd('\') } catch { }
                    if ($expectedRun -and $candidate.Equals($expectedRun, [StringComparison]::OrdinalIgnoreCase)) { $footerIndex = $i }
                }
            }
            if ($footerIndex -lt 0) { $result.Status = 'unknown'; $result.Source = 'summary'; return $result }
            $workIndex = -1
            for ($i = 0; $i -lt $footerIndex; $i++) { if ($lines[$i] -match '^\s*workdir:\s*\S.{0,500}$') { $workIndex = $i } }
            if ($workIndex -lt 0) { $result.Status = 'unknown'; $result.Source = 'summary'; return $result }
            $block = @($lines[$workIndex..$footerIndex])
            $modeIndex = -1; $elapsedIndex = -1; $exitIndices = @()
            for ($i = 1; $i -lt ($block.Count - 1); $i++) {
                if ($block[$i] -match '^\s*mode:\s*\S.{0,120}$') { $modeIndex = $i }
                if ($block[$i] -match '^\s*elapsed:\s*\S.{0,120}$') { $elapsedIndex = $i }
                if ($block[$i] -match '^\s*exit:') { $exitIndices += $i }
            }
            if ($modeIndex -lt 0 -or $elapsedIndex -le $modeIndex -or $exitIndices.Count -ne 1 -or $exitIndices[0] -le $elapsedIndex -or
                $block[$exitIndices[0]] -notmatch '^\s*exit:\s*(-?\d+)\s*$') {
                $result.Status = 'unknown'; $result.Source = 'summary'; return $result
            }
            $exit = 0
            if (-not [int]::TryParse($Matches[1], [ref]$exit)) { $result.Status = 'unknown'; $result.Source = 'summary'; return $result }
            if ($exit -eq 0) { $result.Status = 'completed' } else { $result.Status = 'failed' }
            $result.Source = 'summary'
            return $result
        }
    }
    return $result
}
