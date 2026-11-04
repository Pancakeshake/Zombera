# OrchUsageCli.ps1 - incremental CLI call timings, time suggestions, redaction and icons.
# Windows PowerShell 5.1 only. Reads only appended bytes; records live in usage\cli.json.

$script:OrchUsageScriptRoot = $PSScriptRoot
$script:OrchUsageSuggestionDefaults = [ordered]@{
    unity = 10; git = 30; powershell = 60; python = 60; node = 60; bash = 60
    blender = 600; sigmap = 30; other = 120
}
# Fixed order: provider first, then tool. Adding an icon is one entry here plus one asset.
$script:OrchUsageIconTable = @(
    [pscustomobject]@{ Name = 'claude'; Provider = 'claude'; Tool = ''; HasBlender = $false },
    [pscustomobject]@{ Name = 'deepseek'; Provider = 'deepseek'; Tool = ''; HasBlender = $false },
    [pscustomobject]@{ Name = 'blender'; Provider = ''; Tool = 'blender'; HasBlender = $true }
)

function Get-OrchUsageTimeSuggestionsPath {
    return (Join-Path $script:OrchUsageScriptRoot 'usage-time-suggestions.json')
}

function Get-OrchUsageTimeSuggestions {
    param([string] $Root = '')
    $tools = @{}
    foreach ($k in @($script:OrchUsageSuggestionDefaults.Keys)) {
        $tools[[string]$k] = [double]$script:OrchUsageSuggestionDefaults[$k]
    }
    $overrides = @()
    $notice = ''
    $path = Get-OrchUsageTimeSuggestionsPath
    if (-not [string]::IsNullOrWhiteSpace($Root)) {
        $override = Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_SUGGESTIONS'
        if (-not [string]::IsNullOrWhiteSpace($override)) { $path = [IO.Path]::GetFullPath($override) }
    }
    if (-not [IO.File]::Exists($path)) {
        $notice = "INFO usage-time-suggestions: missing $path, using built-in defaults"
        return [pscustomobject]@{ Tools = $tools; Overrides = @(); Notice = $notice; Path = $path }
    }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $obj) { throw 'empty suggestions file' }
        foreach ($p in @($obj.PSObject.Properties)) {
            if ([string]$p.Name -ieq 'overrides') {
                foreach ($o in @($p.Value)) {
                    if ($null -eq $o) { continue }
                    $match = [string]$o.match
                    $sec = 0.0
                    if ([string]::IsNullOrWhiteSpace($match)) { continue }
                    if (-not [double]::TryParse([string]$o.seconds, [Globalization.NumberStyles]::Float,
                        [Globalization.CultureInfo]::InvariantCulture, [ref]$sec)) { continue }
                    if ($sec -le 0) { continue }
                    $overrides += [pscustomobject]@{ match = $match; seconds = [double]$sec }
                }
                continue
            }
            $sec = 0.0
            if (-not [double]::TryParse([string]$p.Value, [Globalization.NumberStyles]::Float,
                [Globalization.CultureInfo]::InvariantCulture, [ref]$sec)) { continue }
            if ($sec -le 0) { continue }
            $tools[([string]$p.Name).ToLowerInvariant()] = [double]$sec
        }
    } catch {
        $tools = @{}
        foreach ($k in @($script:OrchUsageSuggestionDefaults.Keys)) {
            $tools[[string]$k] = [double]$script:OrchUsageSuggestionDefaults[$k]
        }
        $overrides = @()
        $notice = "INFO usage-time-suggestions: bad $path, using built-in defaults"
    }
    return [pscustomobject]@{ Tools = $tools; Overrides = @($overrides); Notice = $notice; Path = $path }
}

function Get-OrchUsageSuggestion {
    param($Suggestions, [string] $Tool, [string] $Command)
    foreach ($o in @($Suggestions.Overrides)) {
        if ($null -eq $o) { continue }
        $match = [string]$o.match
        if (-not [string]::IsNullOrWhiteSpace($match) -and
            ([string]$Command).IndexOf($match, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            return [double]$o.seconds
        }
    }
    $name = ([string]$Tool).ToLowerInvariant()
    if ($Suggestions.Tools.ContainsKey($name)) { return [double]$Suggestions.Tools[$name] }
    return [double]$Suggestions.Tools['other']
}

function Get-OrchUsageCommandTool {
    param([string] $Command)
    $text = ([string]$Command).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { return 'other' }
    $text = $text -replace '^\s*&\s*', ''
    $first = ''
    if ($text.StartsWith('"')) {
        $end = $text.IndexOf('"', 1)
        if ($end -gt 0) { $first = $text.Substring(1, $end - 1) }
    } elseif ($text.StartsWith("'")) {
        $end = $text.IndexOf("'", 1)
        if ($end -gt 0) { $first = $text.Substring(1, $end - 1) }
    } else {
        $first = ($text -split '\s+', 2)[0]
    }
    $base = ''
    try { $base = [IO.Path]::GetFileName($first.Trim('"', "'")) } catch { $base = $first.Trim('"', "'") }
    $base = ([string]$base).ToLowerInvariant()
    if ($base -match '^blender(\.exe)?$') { return 'blender' }
    if ($base -match '^unity(\.exe)?$') { return 'unity' }
    if ($base -match '^git(\.exe)?$') { return 'git' }
    if ($base -match '^(powershell|pwsh)(\.exe)?$') { return 'powershell' }
    if ($base -match '^(python|python3|py)(\.exe)?$') { return 'python' }
    if ($base -match '^node(\.exe)?$') { return 'node' }
    if ($base -match '^(bash|sh|zsh)(\.exe)?$') { return 'bash' }
    return 'other'
}

function Get-OrchUsageRedact {
    param([string] $Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $t = $Text
    $t = [regex]::Replace($t, '(?i)\bsk-[A-Za-z0-9_\-]{8,}', '<redacted>')
    $t = [regex]::Replace($t, '(?i)\bghp_[A-Za-z0-9]{20,}', '<redacted>')
    $t = [regex]::Replace($t, '(?i)(X-Orch-Token\s*[:=]\s*)\S+', '${1}<redacted>')
    $t = [regex]::Replace($t, '\b[0-9A-Fa-f]{32,}\b', '<redacted>')
    $t = [regex]::Replace($t, '\b(?=[A-Za-z0-9+/]*[0-9])[A-Za-z0-9+/]{32,}={0,2}\b', '<redacted>')
    return $t
}

function Get-OrchUsagePrivateTitle {
    param([string] $Text)
    $t = [string]$Text
    $nl = $t.IndexOfAny([char[]]@("`r", "`n"))
    if ($nl -ge 0) { $t = $t.Substring(0, $nl) }
    $lt = $t.IndexOf('<')
    if ($lt -ge 0) { $t = $t.Substring(0, $lt) }
    $t = ($t -replace '\s+', ' ').Trim()
    return (Get-OrchUsageRedact $t)
}

function Get-OrchUsageCliCommand {
    param([string] $Command)
    $t = ([string]$Command) -replace '\s+', ' '
    $t = (Get-OrchUsageRedact $t).Trim()
    if ($t.Length -gt 120) { $t = $t.Substring(0, 120) }
    return $t
}

function Get-OrchUsageIconAssetPath {
    param([string] $Name)
    return (Join-Path (Join-Path $script:OrchUsageScriptRoot 'assets') ($Name + '-logo-64.png'))
}

function Get-OrchUsageAvailableIcons {
    $list = @()
    foreach ($e in @($script:OrchUsageIconTable)) {
        if ([IO.File]::Exists((Get-OrchUsageIconAssetPath ([string]$e.Name)))) { $list += [string]$e.Name }
    }
    return @($list)
}

function Get-OrchRowIcons {
    param([string] $Provider = '', [string] $Tool = '', [bool] $HasBlender = $false, $Available = $null)
    $have = @($Available)
    if ($null -eq $Available -or $have.Count -eq 0) { $have = @(Get-OrchUsageAvailableIcons) }
    $icons = @()
    foreach ($e in @($script:OrchUsageIconTable)) {
        $hit = $false
        if (-not [string]::IsNullOrWhiteSpace([string]$e.Provider) -and [string]$e.Provider -eq $Provider) { $hit = $true }
        elseif (-not [string]::IsNullOrWhiteSpace([string]$e.Tool) -and [string]$e.Tool -eq $Tool) { $hit = $true }
        elseif ($e.HasBlender -and $HasBlender) { $hit = $true }
        if ($hit -and ($have -contains [string]$e.Name)) { $icons += [string]$e.Name }
    }
    return @($icons)
}

function Get-OrchUsageIconCss {
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append(".ico{display:inline-block;width:16px;height:16px;background-size:16px 16px;background-repeat:no-repeat;vertical-align:-3px;margin-right:4px}`n")
    foreach ($e in @($script:OrchUsageIconTable)) {
        $path = Get-OrchUsageIconAssetPath ([string]$e.Name)
        if (-not [IO.File]::Exists($path)) { continue }
        $b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
        [void]$sb.Append('.ico-' + [string]$e.Name + '{background-image:url(data:image/png;base64,' + $b64 + ")}`n")
    }
    return $sb.ToString()
}

function Format-OrchUsageDuration {
    param($Ms)
    if ($null -eq $Ms) { return '-' }
    $s = [double]$Ms / 1000.0
    if ($s -lt 0) { $s = 0 }
    $h = [long][math]::Floor($s / 3600.0)
    $m = [long][math]::Floor(($s % 3600) / 60.0)
    $sec = $s - ($h * 3600.0) - ($m * 60.0)
    if ($h -gt 0) { return $h.ToString() + ':' + $m.ToString('00') + ':' + $sec.ToString('00.0') }
    return $m.ToString() + ':' + $sec.ToString('00.0')
}

function ConvertTo-OrchUsageCliDate {
    param([string] $Stamp)
    if ([string]::IsNullOrWhiteSpace($Stamp)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse($Stamp, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

function ConvertTo-OrchUsageCliRecord {
    param($R)
    $dur = $null
    if ($null -ne $R.durationMs -and -not [string]::IsNullOrWhiteSpace([string]$R.durationMs)) { $dur = [int]$R.durationMs }
    $code = $null
    if ($null -ne $R.exit -and -not [string]::IsNullOrWhiteSpace([string]$R.exit)) { $code = [int]$R.exit }
    $timed = $false
    if ($null -ne $R.PSObject.Properties['timed']) { $timed = [bool]$R.timed } elseif ($null -ne $dur) { $timed = $true }
    return [ordered]@{
        source = [string]$R.source; sourceId = [string]$R.sourceId; file = [string]$R.file
        tool = [string]$R.tool; command = [string]$R.command; startUtc = [string]$R.startUtc
        durationMs = $dur; exit = $code; timed = $timed; seenUtc = [string]$R.seenUtc
    }
}

function ConvertTo-OrchUsageCliPending {
    param($P)
    if ($null -eq $P) { return $null }
    return [ordered]@{
        source = [string]$P.source; sourceId = [string]$P.sourceId; file = [string]$P.file
        tool = [string]$P.tool; command = [string]$P.command; startUtc = [string]$P.startUtc
        untimed = [bool]$P.untimed
    }
}

function Read-OrchUsageCliRecords {
    param([string] $Root)
    $list = New-Object 'System.Collections.Generic.List[object]'
    $path = Join-Path (Join-Path $Root 'usage') 'cli.json'
    if (-not [IO.File]::Exists($path)) { return ,$list }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        foreach ($r in @($obj.records)) { if ($null -ne $r) { $list.Add((ConvertTo-OrchUsageCliRecord $r)) } }
    } catch { }
    return ,$list
}

function Write-OrchUsageCliRecords {
    param([string] $Root, $Records)
    $dir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $payload = [ordered]@{ version = 1; records = $Records }
    Write-OrchUsageJson -Path (Join-Path $dir 'cli.json') -Value $payload
}

function Remove-OrchUsageCliFile {
    param($Records, [string] $File)
    for ($i = $Records.Count - 1; $i -ge 0; $i--) {
        if ([string]$Records[$i].file -eq $File) { $Records.RemoveAt($i) }
    }
}

function Add-OrchUsageCliFinished {
    param($Records, [string] $Source, [string] $SourceId, [string] $File, [string] $Tool,
        [string] $Command, [string] $StartUtc, $DurationMs, $Exit, [bool] $Timed)
    $dur = $null
    if ($Timed -and $null -ne $DurationMs) { $dur = [int]$DurationMs; if ($dur -lt 0) { $dur = 0 } }
    $code = $null
    if ($null -ne $Exit) { $code = [int]$Exit }
    $Records.Add([ordered]@{
        source = $Source; sourceId = $SourceId; file = $File; tool = $Tool; command = $Command
        startUtc = $StartUtc; durationMs = $dur; exit = $code; timed = [bool]$Timed; seenUtc = (Get-OrchUtc)
    })
}

function Update-OrchUsageClaudeCli {
    param($Rec, $Obj, $Records, [string] $File, [string] $SourceId, [bool] $Swap)
    if ($null -eq $Obj -or $null -eq $Obj.message) { return }
    $type = [string]$Obj.type
    $stamp = ''
    if (Test-OrchProp $Obj 'timestamp') { $stamp = [string]$Obj.timestamp }
    if ($type -eq 'assistant') {
        foreach ($part in @($Obj.message.content)) {
            if ($null -eq $part -or [string]$part.type -ne 'tool_use') { continue }
            $cmd = ''
            if ((Test-OrchProp $part 'input') -and (Test-OrchProp $part.input 'command')) { $cmd = [string]$part.input.command }
            if ([string]::IsNullOrWhiteSpace($cmd)) { continue }
            $id = [string]$part.id
            if ([string]::IsNullOrWhiteSpace($id)) { continue }
            $tool = Get-OrchUsageCommandTool $cmd
            $command = Get-OrchUsageCliCommand $cmd
            $timed = -not [string]::IsNullOrWhiteSpace($stamp)
            $Rec.pending[$id] = [ordered]@{
                source = 'claude'; sourceId = $SourceId; file = $File; tool = $tool
                command = $command; startUtc = $stamp; untimed = (-not $timed)
            }
            if (-not $timed) {
                Add-OrchUsageCliFinished $Records 'claude' $SourceId $File $tool $command '' $null $null $false
            }
        }
        return
    }
    if ($type -ne 'user') { return }
    foreach ($part in @($Obj.message.content)) {
        if ($null -eq $part -or [string]$part.type -ne 'tool_result') { continue }
        $id = [string]$part.tool_use_id
        if ([string]::IsNullOrWhiteSpace($id) -or -not $Rec.pending.ContainsKey($id)) { continue }
        $p = $Rec.pending[$id]
        $Rec.pending.Remove($id)
        if ([bool]$p.untimed) { continue }
        $start = ConvertTo-OrchUsageCliDate ([string]$p.startUtc)
        $end = ConvertTo-OrchUsageCliDate $stamp
        if ($Swap) { $tmp = $start; $start = $end; $end = $tmp }
        $timed = ($start -ne [DateTime]::MinValue -and $end -ne [DateTime]::MinValue)
        $dur = $null
        if ($timed) {
            $dur = [int](($end - $start).TotalMilliseconds)
            if ($dur -lt 0) { $dur = 0 }
        }
        Add-OrchUsageCliFinished $Records 'claude' ([string]$p.sourceId) $File ([string]$p.tool) ([string]$p.command) ([string]$p.startUtc) $dur $null $timed
    }
}

function Update-OrchUsageRunCli {
    param($Rec, $Obj, $Records, [string] $File, [string] $RunName, [bool] $Swap)
    if ($null -eq $Obj) { return }
    $type = [string]$Obj.type
    $id = [string]$Obj.callId
    if ([string]::IsNullOrWhiteSpace($id)) { return }
    $stamp = ''
    if (Test-OrchProp $Obj 'utc') { $stamp = [string]$Obj.utc }
    if ($type -eq 'tool_call') {
        $cmd = ''
        if ((Test-OrchProp $Obj 'input') -and (Test-OrchProp $Obj.input 'command')) { $cmd = [string]$Obj.input.command }
        if ([string]::IsNullOrWhiteSpace($cmd)) { return }
        $tool = Get-OrchUsageCommandTool $cmd
        $command = Get-OrchUsageCliCommand $cmd
        $timed = -not [string]::IsNullOrWhiteSpace($stamp)
        $Rec.pending[$id] = [ordered]@{
            source = 'deepseek'; sourceId = $RunName; file = $File; tool = $tool
            command = $command; startUtc = $stamp; untimed = (-not $timed)
        }
        if (-not $timed) {
            Add-OrchUsageCliFinished $Records 'deepseek' $RunName $File $tool $command '' $null $null $false
        }
        return
    }
    if ($type -ne 'tool_result') { return }
    if (-not $Rec.pending.ContainsKey($id)) { return }
    $p = $Rec.pending[$id]
    $Rec.pending.Remove($id)
    if ([bool]$p.untimed) { return }
    $start = ConvertTo-OrchUsageCliDate ([string]$p.startUtc)
    $end = ConvertTo-OrchUsageCliDate $stamp
    if ($Swap) { $tmp = $start; $start = $end; $end = $tmp }
    $timed = ($start -ne [DateTime]::MinValue -and $end -ne [DateTime]::MinValue)
    $dur = $null
    if ($timed) {
        $dur = [int](($end - $start).TotalMilliseconds)
        if ($dur -lt 0) { $dur = 0 }
    }
    $exit = $null
    if (Test-OrchProp $Obj 'exit') { $exit = $Obj.exit }
    elseif (Test-OrchProp $Obj 'exitCode') { $exit = $Obj.exitCode }
    Add-OrchUsageCliFinished $Records 'deepseek' $RunName $File ([string]$p.tool) ([string]$p.command) ([string]$p.startUtc) $dur $exit $timed
}

function Update-OrchUsageOrchCli {
    param($Rec, $Obj, $Records, [string] $File)
    if ($null -eq $Obj -or [string]$Obj.cmd -ne 'unity.call') { return }
    $argsText = ''
    if (Test-OrchProp $Obj 'args') { $argsText = (@($Obj.args) | ForEach-Object { [string]$_ }) -join ' ' }
    $command = Get-OrchUsageCliCommand $argsText
    $stamp = ''
    if (Test-OrchProp $Obj 'utc') { $stamp = [string]$Obj.utc }
    $start = $stamp
    if ((Test-OrchProp $Obj 'startUtc') -and -not [string]::IsNullOrWhiteSpace([string]$Obj.startUtc)) { $start = [string]$Obj.startUtc }
    $dur = $null
    $timed = $false
    if ((Test-OrchProp $Obj 'durationMs') -and -not [string]::IsNullOrWhiteSpace([string]$Obj.durationMs)) {
        $dur = [int]$Obj.durationMs; $timed = $true
    }
    $exit = $null
    if (Test-OrchProp $Obj 'exit') { $exit = $Obj.exit }
    Add-OrchUsageCliFinished $Records 'orch' 'orch' $File 'unity' $command $start $dur $exit $timed
}

function Get-OrchUsageCliRunning {
    param($Cursor, [DateTime] $NowUtc)
    $list = New-Object 'System.Collections.Generic.List[object]'
    foreach ($path in @($Cursor.files.Keys)) {
        $rec = $Cursor.files[$path]
        if ($null -eq $rec.pending -or $rec.pending.Count -eq 0) { continue }
        foreach ($key in @($rec.pending.Keys)) {
            $p = $rec.pending[$key]
            if ($null -eq $p) { continue }
            $start = ConvertTo-OrchUsageCliDate ([string]$p.startUtc)
            if ($start -eq [DateTime]::MinValue) { continue }
            if (($NowUtc - $start).TotalHours -gt 48) { continue }
            $list.Add([ordered]@{
                source = [string]$p.source; sourceId = [string]$p.sourceId; file = $path
                tool = [string]$p.tool; command = [string]$p.command; startUtc = [string]$p.startUtc
            })
        }
    }
    return $list.ToArray()
}

function Remove-OrchUsageCliOld {
    param($Records, [DateTime] $NowUtc, [int] $Max = 5000)
    $keep = New-Object 'System.Collections.Generic.List[object]'
    foreach ($r in $Records) {
        $when = ConvertTo-OrchUsageCliDate ([string]$r.startUtc)
        if ($when -eq [DateTime]::MinValue) { $when = ConvertTo-OrchUsageCliDate ([string]$r.seenUtc) }
        if ($when -eq [DateTime]::MinValue) { $when = $NowUtc }
        if (([TimeSpan]($NowUtc - $when)).TotalHours -le 48) { $keep.Add($r) }
    }
    if ($keep.Count -gt $Max) {
        $sorted = @($keep | Sort-Object { $d = ConvertTo-OrchUsageCliDate ([string]$_.startUtc); if ($d -eq [DateTime]::MinValue) { $d = ConvertTo-OrchUsageCliDate ([string]$_.seenUtc) }; $d })
        $keep = New-Object 'System.Collections.Generic.List[object]'
        foreach ($r in @($sorted | Select-Object -Last $Max)) { $keep.Add($r) }
    }
    return ,$keep
}

