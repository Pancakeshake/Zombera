<#
.SYNOPSIS
    The Unity-slot and Blender rules as code, for every bridge run. Dot-sourced by Invoke-DeepSeek.ps1.

.DESCRIPTION
    A run may not drive the Unity editor or start Blender unless the caller passed -AllowUnity or
    -AllowBlender. Two sources, either one trips the run (exit 4):

        its shell commands   the text of each pwsh/bash/broadcast tool call
        its process tree     the names in its Job Object, polled about once a second

    Text rules (the command rules read code only, so reading or grepping about Unity is fine):
        The contents of quoted strings, here-strings and heredocs are blanked before the command
        rules see them, except a string in program position, a string handed to an interpreter
        (`-c`, `-Command`, `/c`, `iex`, ...), and `$( )` / backtick subexpressions. The bridge-port
        and Blender-path rules read the raw text.
        unity                `unity ...`, `unity.exe`, a path ending in unity.exe, Start-Process of one,
                             a wrapper that calls the editor (Run-UnityJob, Restart-Unity, ...),
                             or the editor bridge port localhost:24566 / 127.0.0.1:24566
        blender              `blender ...`, a path ending in blender.exe, Start-Process of one

    What this cannot do:
    - Prevent. dsh reports a tool call after running it, so a short `unity command` has already
      reached the editor when it trips. A Blender is stopped as soon as the poll sees it.
    - See a call hidden in a script it wrote, unless the process shows up in the job. A short
      unity.exe CLI call can start and end between two polls.
    - See a process started outside the job (WMI, a scheduled task).
    - Catch a command assembled at run time (`$u = 'uni' + 'ty'; & $u`): only the process poll sees it.
    BRIDGE_BLENDER_NAMES / BRIDGE_UNITY_NAMES (comma lists of process names) exist for the tests,
    so a test never runs a process called blender that the one-Blender cap would count.
#>

$script:ShellTools = 'pwsh', 'bash', 'broadcast'
$script:SegStart = '(?:^|[;&|(\n`])\s*'
$script:InterpPath = '(?:["''][^"'']*[\\/]|["'']?(?:[^\s"'']*[\\/])?)'
$script:ShellNames = '(?:powershell|pwsh|bash|sh|zsh)'
$script:AllNames = '(?:powershell|pwsh|bash|sh|zsh|cmd)'
$script:CommandStart = '(' +
    $script:SegStart + '(?:&\s*|start-process\s+(?:-filepath\s+)?|cmd(?:\.exe)?\s+\\[ck]\s+|call\s+)?' +
    '|' + $script:SegStart + '(?:&\s*)?\.\s+' +
    '|' + $script:SegStart + '(?:&\s*)?' + $script:InterpPath + $script:ShellNames + '(?:\.exe)?["'']?\s+(?:[^\s;&|]+\s+)*-(?:c|command)\s+' +
    '|' + $script:SegStart + '(?:&\s*)?' + $script:InterpPath + 'cmd(?:\.exe)?["'']?\s+(?:[^\s;&|]+\s+)*\\[ck]\s+' +
    '|' + $script:SegStart + 'start-process\s+(?:-filepath\s+)?' + $script:InterpPath + $script:AllNames + '(?:\.exe)?["'']?\s+(?:[^\s;&|]+\s+)*-argumentlist\s+["'']?(?:[^\s;&|]+\s+)*(?:-(?:c|command)|\\[ck])\s+["'']?' +
    '|' + $script:SegStart + '(?:&\s*)?(?:iex|invoke-expression)\s+' +
    ')'
$script:ProgramPath = '(?:["''][^"''\r\n]*\\|["'']?(?:[^\s"'';&|\r\n]*\\)?)'
$script:ProgramEnd = '["'']?(?=\s|$|[;&|)])'
$script:UnityRules = @(
    @('unity command', ($script:CommandStart + $script:ProgramPath + 'unity(?:\.exe)?' + $script:ProgramEnd), 'code'),
    @('unity editor wrapper', ($script:CommandStart + '(?:(?:python|python3|py)(?:\.exe)?\s+|(?:powershell|pwsh)(?:\.exe)?\s+(?:[^\s;&|]+\s+)*-file\s+)?' + $script:ProgramPath + '(?:run-unityjob|restart-unity|repair-unitymcpbridge|watch-unitymcpbridge|wait-playtestrun|invoke-unitydiag)(?:\.ps1|\.exe)?|unity_diag\w*\.py' + $script:ProgramEnd), 'code'),
    @('unity editor bridge port', '(?:localhost|127\.0\.0\.1|\[::1\]):24566\b|gamedev-mcp-server', 'raw')
)
$script:BlenderRules = @(
    @('blender command', ($script:CommandStart + $script:ProgramPath + 'blender(?:\.exe)?' + $script:ProgramEnd), 'code'),
    @('blender path', 'blender foundation\\[^"'']*\\blender\.exe', 'raw')
)

function Get-SlotNames([string] $Override, [string] $Default) {
    if ($Override) { return @($Override.ToLowerInvariant() -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
    return @($Default)
}

function New-SlotGuard([bool] $AllowUnity, [bool] $AllowBlender) {
    return @{
        allowUnity   = $AllowUnity
        allowBlender = $AllowBlender
        unityNames   = Get-SlotNames $env:BRIDGE_UNITY_NAMES 'unity'
        blenderNames = Get-SlotNames $env:BRIDGE_BLENDER_NAMES 'blender'
        tripped      = $false
        rule         = ''
        detail       = ''
        time         = ''
        blenderPeak  = 0
        processPeak  = 0
        lastPoll     = [datetime]::MinValue
    }
}

function Set-SlotTrip($slot, [string] $Rule, [string] $Detail) {
    if ($slot.tripped) { return }
    $slot.tripped = $true
    $slot.rule = $Rule
    $slot.detail = $(if ($Detail.Length -gt 300) { $Detail.Substring(0, 300) + '...' } else { $Detail })
    $slot.time = (Get-Date).ToString('o')
    Write-Trace "[slot-rules] TRIPPED $($slot.time) $Rule :: $($slot.detail)"
}

# Last whitespace-separated word before $At, or ''.
function Get-SlotPrevWord([string] $Text, [int] $At) {
    $i = $At - 1
    while ($i -ge 0 -and [char]::IsWhiteSpace($Text[$i])) { $i-- }
    $end = $i
    while ($i -ge 0 -and -not [char]::IsWhiteSpace($Text[$i])) { $i-- }
    if ($end -lt 0) { return '' }
    return $Text.Substring($i + 1, $end - $i)
}

# The command segment before $At: after the last ; | & ( { or newline.
function Get-SlotSegment([string] $Text, [int] $At) {
    $start = 0
    for ($i = 0; $i -lt $At; $i++) {
        if (';|&({'.IndexOf($Text[$i]) -ge 0 -or $Text[$i] -eq "`n") { $start = $i + 1 }
    }
    return $Text.Substring($start, $At - $start)
}

# Lower-case basename of a program word, without .exe.
function Get-SlotProgramName([string] $Word) {
    $w = $Word.Trim([char[]](34, 39)).ToLowerInvariant().Replace('/', '\')
    $j = $w.LastIndexOf('\')
    if ($j -ge 0) { $w = $w.Substring($j + 1) }
    if ($w.EndsWith('.exe')) { $w = $w.Substring(0, $w.Length - 4) }
    return $w
}

# The segment's first word, after an optional &, as a bare program name.
function Get-SlotProgramWord([string] $Text, [int] $At) {
    $seg = (Get-SlotSegment $Text $At).TrimStart()
    if ($seg.StartsWith('&')) { $seg = $seg.Substring(1).TrimStart() }
    if (-not $seg) { return '' }
    if ($seg[0] -eq '"' -or $seg[0] -eq "'") {
        $q = $seg[0]
        $j = $seg.IndexOf($q, 1)
        if ($j -gt 0) { return Get-SlotProgramName $seg.Substring(0, $j + 1) }
    }
    $i = 0
    while ($i -lt $seg.Length -and -not [char]::IsWhiteSpace($seg[$i])) { $i++ }
    return Get-SlotProgramName $seg.Substring(0, $i)
}

# The interpreter word after Start-Process [-FilePath], or ''.
function Get-SlotArgListProgram([string] $Text, [int] $At) {
    $seg = (Get-SlotSegment $Text $At).TrimStart()
    if ($seg.StartsWith('&')) { $seg = $seg.Substring(1).TrimStart() }
    if ($seg -notmatch '(?i)^start-process\s+(?:-filepath\s+)?("[^"]*"|''[^'']*''|\S+)') { return '' }
    return Get-SlotProgramName $Matches[1]
}

# True when the quote at $At starts a program or script path.
function Test-SlotProgramSpot([string] $Text, [int] $At, [string] $Shell) {
    $i = $At - 1
    while ($i -ge 0) {
        if ($Text[$i] -eq "`n" -or $Text[$i] -eq "`r") { break }
        if (-not [char]::IsWhiteSpace($Text[$i])) { break }
        $i--
    }
    if ($Shell -eq 'bash') {
        if ($i -lt 0) { return $true }
        if ($Text[$i] -eq "`n" -or $Text[$i] -eq "`r") { return $true }
        if (';&|({'.IndexOf($Text[$i]) -ge 0) { return $true }
        return $false
    }
    $end = $i
    if ($end -lt 0) { return $false }
    while ($i -ge 0 -and -not [char]::IsWhiteSpace($Text[$i])) { $i-- }
    $start = $i + 1
    $word = $Text.Substring($start, $end - $start + 1).ToLowerInvariant()
    if (@('start-process', '-filepath', '-file') -contains $word) { return $true }
    if ($word -ne '&' -and $word -ne '.') { return $false }
    $j = $start - 1
    while ($j -ge 0) {
        if ($Text[$j] -eq "`n" -or $Text[$j] -eq "`r") { return $true }
        if (-not [char]::IsWhiteSpace($Text[$j])) { break }
        $j--
    }
    if ($j -lt 0) { return $true }
    return ';|({'.IndexOf($Text[$j]) -ge 0
}

# Index of the quote that closes the string at $At, or the text length.
function Find-SlotQuoteClose([string] $Text, [int] $At, [string] $Shell) {
    $n = $Text.Length
    $q = $Text[$At]
    $i = $At + 1
    while ($i -lt $n) {
        if ($Text[$i] -eq $q) {
            if ($q -eq '"' -and $Shell -eq 'bash') { return $i }
            if ($q -eq '"' -and $i + 1 -lt $n -and $Text[$i + 1] -eq '"') { $i += 2; continue }
            return $i
        }
        if ($q -eq '"' -and $Shell -eq 'bash' -and $Text[$i] -eq '\') { $i += 2; continue }
        if ($q -eq '"' -and $Shell -ne 'bash' -and $Text[$i] -eq '`') { $i += 2; continue }
        $i++
    }
    return $n
}

function Set-SlotBlank([char[]] $Out, [int] $From, [int] $To) {
    for ($i = $From; $i -lt $To; $i++) { $Out[$i] = ' ' }
}

# Index of the ) that matches the ( at $Open, or -1.
function Find-SlotParen([string] $Text, [int] $Open) {
    $depth = 0
    for ($i = $Open; $i -lt $Text.Length; $i++) {
        if ($Text[$i] -eq '(') { $depth++ }
        elseif ($Text[$i] -eq ')') { $depth--; if ($depth -eq 0) { return $i } }
    }
    return -1
}

# Blank a "..." body, keeping $() and (bash) `...` code inside it.
function Hide-SlotDoubleBody([string] $Text, [int] $From, [int] $To, [char[]] $Out, [string] $Shell) {
    $i = $From
    while ($i -lt $To) {
        $c = $Text[$i]
        if ($Shell -eq 'bash' -and $c -eq '\') {
            $Out[$i] = ' '
            if ($i + 1 -lt $To) { $Out[$i + 1] = ' '; $i += 2 } else { $i++ }
            continue
        }
        if ($Shell -ne 'bash' -and $c -eq '`') {
            $Out[$i] = ' '
            if ($i + 1 -lt $To) { $Out[$i + 1] = ' '; $i += 2 } else { $i++ }
            continue
        }
        if ($c -eq '$' -and $i + 1 -lt $To -and $Text[$i + 1] -eq '(') {
            $close = Find-SlotParen $Text ($i + 1)
            if ($close -gt $i -and $close -lt $To) {
                $inner = Get-SlotCodeText $Text.Substring($i + 2, $close - $i - 2) $Shell
                for ($k = 0; $k -lt $inner.Length; $k++) { $Out[$i + 2 + $k] = $inner[$k] }
                $i = $close + 1
                continue
            }
        }
        if ($Shell -eq 'bash' -and $c -eq '`') {
            $j = $i + 1
            while ($j -lt $To) {
                if ($Text[$j] -eq '\' -and $j + 1 -lt $To) { $j += 2; continue }
                if ($Text[$j] -eq '`') { break }
                $j++
            }
            if ($j -lt $To) {
                $inner = Get-SlotCodeText $Text.Substring($i + 1, $j - $i - 1) 'bash'
                for ($k = 0; $k -lt $inner.Length; $k++) { $Out[$i + 1 + $k] = $inner[$k] }
                $i = $j + 1
                continue
            }
        }
        $Out[$i] = ' '
        $i++
    }
}

# First line at or after $From that starts with the here-string marker, or the text length.
function Find-SlotHereEnd([string] $Text, [int] $From, [string] $Mark) {
    $i = $From
    $n = $Text.Length
    while ($i -lt $n) {
        if ($i + 1 -lt $n -and [string]$Text[$i] -eq $Mark -and $Text[$i + 1] -eq '@') { return $i }
        $nl = $Text.IndexOf("`n", $i)
        if ($nl -lt 0) { return $n }
        $i = $nl + 1
    }
    return $n
}

# First line that is exactly $Word (leading tabs when $Strip), or the text length.
function Find-SlotHeredocEnd([string] $Text, [int] $From, [string] $Word, [bool] $Strip) {
    $i = $From
    $n = $Text.Length
    while ($i -lt $n) {
        $nl = $Text.IndexOf("`n", $i)
        if ($nl -lt 0) { $nl = $n }
        $line = $Text.Substring($i, $nl - $i)
        if ($Strip) { $line = $line.TrimStart([char]9) }
        if ($line -eq $Word -or $line -eq $Word + "`r") { return $i }
        $i = $nl + 1
    }
    return $n
}

# Blank a bash heredoc body; returns the index after its delimiter line, or -1.
function Hide-SlotHeredoc([string] $Text, [int] $At, [char[]] $Out, [string] $Shell) {
    $n = $Text.Length
    $i = $At + 2
    $strip = $false
    if ($i -lt $n -and $Text[$i] -eq '-') { $strip = $true; $i++ }
    while ($i -lt $n -and ($Text[$i] -eq ' ' -or $Text[$i] -eq "`t")) { $i++ }
    if ($i -ge $n) { return -1 }
    $quoted = $false
    if ($Text[$i] -eq "'" -or $Text[$i] -eq '"') {
        $quoted = $true
        $q = $Text[$i]
        $i++
        $start = $i
        while ($i -lt $n -and $Text[$i] -ne $q) { $i++ }
        if ($i -ge $n) { return -1 }
        $word = $Text.Substring($start, $i - $start)
        $i++
    }
    else {
        $start = $i
        while ($i -lt $n -and -not [char]::IsWhiteSpace($Text[$i]) -and ';|&()<>'.IndexOf($Text[$i]) -lt 0) { $i++ }
        if ($i -eq $start) { return -1 }
        $word = $Text.Substring($start, $i - $start)
    }
    $nl = $Text.IndexOf("`n", $i)
    if ($nl -lt 0) { return -1 }
    $body = $nl + 1
    $end = Find-SlotHeredocEnd $Text $body $word $strip
    if ($quoted) { Set-SlotBlank $Out $body $end }
    else { Hide-SlotDoubleBody $Text $body $end $Out $Shell }
    if ($end -ge $n) { return $n }
    $after = $Text.IndexOf("`n", $end)
    if ($after -lt 0) { return $n }
    return $after + 1
}

# The command text with string, here-string and heredoc contents blanked; code is kept.
function Get-SlotCodeText([string] $Text, [string] $Shell = 'pwsh') {
    if (-not $Text) { return $Text }
    $out = $Text.ToCharArray()
    $n = $Text.Length
    $i = 0
    while ($i -lt $n) {
        $c = $Text[$i]
        if ($Shell -eq 'bash' -and $c -eq '<' -and $i + 1 -lt $n -and $Text[$i + 1] -eq '<') {
            $next = Hide-SlotHeredoc $Text $i $out $Shell
            if ($next -ge 0) { $i = $next; continue }
        }
        if ($Shell -ne 'bash' -and $c -eq '@' -and $i + 2 -lt $n -and ($Text[$i + 1] -eq "'" -or $Text[$i + 1] -eq '"')) {
            $nl = 0
            if ($Text[$i + 2] -eq "`r" -and $i + 3 -lt $n -and $Text[$i + 3] -eq "`n") { $nl = 2 }
            elseif ($Text[$i + 2] -eq "`n") { $nl = 1 }
            if ($nl -gt 0) {
                $mark = [string]$Text[$i + 1]
                $body = $i + 2 + $nl
                $end = Find-SlotHereEnd $Text $body $mark
                if ($mark -eq "'") { Set-SlotBlank $out $body $end }
                else { Hide-SlotDoubleBody $Text $body $end $out 'pwsh' }
                $i = [Math]::Min($end + 2, $n)
                continue
            }
        }
        if ($c -eq "'" -or $c -eq '"') {
            $close = Find-SlotQuoteClose $Text $i $Shell
            $next = $n
            if ($close -lt $n) { $next = $close + 1 }
            $word = (Get-SlotPrevWord $Text $i).ToLowerInvariant()
            $innerShell = $Shell
            $prefix = ''
            $keep = $false
            if ($word -eq 'iex' -or $word -eq 'invoke-expression') {
                $keep = $true
            }
            elseif ($word -eq '-c' -or $word -eq '-command') {
                $p = Get-SlotProgramWord $Text $i
                if (@('powershell', 'pwsh', 'bash', 'sh', 'zsh') -contains $p) {
                    $keep = $true
                    if (@('bash', 'sh', 'zsh') -contains $p) { $innerShell = 'bash' }
                }
            }
            elseif ($word -eq '/c' -or $word -eq '/k') {
                if ((Get-SlotProgramWord $Text $i) -eq 'cmd') { $keep = $true }
            }
            elseif ($word -eq '-argumentlist') {
                $p = Get-SlotArgListProgram $Text $i
                if (@('powershell', 'pwsh', 'bash', 'sh', 'zsh', 'cmd') -contains $p) {
                    $keep = $true
                    $prefix = $p + ' '
                    if (@('bash', 'sh', 'zsh') -contains $p) { $innerShell = 'bash' }
                }
            }
            if ($keep) {
                $innerText = $Text.Substring($i + 1, $close - $i - 1)
                if ($prefix) { $innerText = $prefix + $innerText }
                $inner = Get-SlotCodeText $innerText $innerShell
                if ($prefix) { $inner = $inner.Substring($prefix.Length) }
                for ($k = 0; $k -lt $inner.Length; $k++) { $out[$i + 1 + $k] = $inner[$k] }
            }
            elseif (Test-SlotProgramSpot $Text $i $Shell) {
                # program or script path: kept verbatim
            }
            else {
                if ($c -eq "'") { Set-SlotBlank $out ($i + 1) $close }
                else { Hide-SlotDoubleBody $Text ($i + 1) $close $out $Shell }
            }
            $i = $next
            continue
        }
        $i++
    }
    return -join $out
}

# Test each rule against the text it names: 'code' or 'raw'.
function Find-SlotRule([string] $Code, [string] $Raw, $Rules) {
    foreach ($r in $Rules) {
        $text = $Code
        if ($r[2] -eq 'raw') { $text = $Raw }
        if ([regex]::IsMatch($text, $r[1])) { return $r[0] }
    }
    return $null
}

function ConvertTo-SlotText([string] $Text) { return $Text.ToLowerInvariant().Replace('/', '\') }

function Test-SlotCommand($slot, [string] $Command, [string] $Shell = 'pwsh') {
    $code = ConvertTo-SlotText (Get-SlotCodeText $Command $Shell)
    $raw = ConvertTo-SlotText $Command
    if (-not $slot.allowUnity) {
        $hit = Find-SlotRule $code $raw $script:UnityRules
        if ($hit) { Set-SlotTrip $slot "$hit (pass -AllowUnity inside a granted slot)" $Command; return }
    }
    if (-not $slot.allowBlender) {
        $hit = Find-SlotRule $code $raw $script:BlenderRules
        if ($hit) { Set-SlotTrip $slot "$hit (pass -AllowBlender on the Queue's turn)" $Command }
    }
}

function Add-SlotToolEvent($slot, [string] $Line) {
    if (-not $Line.StartsWith('{"type":"tool_call"')) { return }
    try { $e = $Line | ConvertFrom-Json } catch { return }
    if ($script:ShellTools -contains $e.tool -and $e.input) {
        $shell = 'pwsh'
        if ($e.tool -eq 'bash') { $shell = 'bash' }
        Test-SlotCommand $slot "$($e.input.command)" $shell
    }
}

# Names are 'name:pid' from Get-JobProcesses. Polled at most once a second.
function Update-SlotProcesses($slot, $Job) {
    if (-not $Job -or ((Get-Date) - $slot.lastPoll).TotalMilliseconds -lt 900) { return }
    $slot.lastPoll = Get-Date
    $procs = @(Get-JobProcesses $Job)
    $blenders = @($procs | Where-Object { $slot.blenderNames -contains ($_ -split ':')[0] })
    $unitys = @($procs | Where-Object { $slot.unityNames -contains ($_ -split ':')[0] })
    if ($procs.Count -gt $slot.processPeak) { $slot.processPeak = $procs.Count }
    if ($blenders.Count -gt $slot.blenderPeak) { $slot.blenderPeak = $blenders.Count }
    if ($blenders.Count -and -not $slot.allowBlender) { Set-SlotTrip $slot 'blender process in the run (pass -AllowBlender on the Queue''s turn)' ($blenders -join ', ') }
    if ($unitys.Count -and -not $slot.allowUnity) { Set-SlotTrip $slot 'unity process in the run (pass -AllowUnity inside a granted slot)' ($unitys -join ', ') }
}

function Get-SlotReport($slot) {
    return [ordered]@{
        allowUnity   = [bool]$slot.allowUnity
        allowBlender = [bool]$slot.allowBlender
        tripped      = [bool]$slot.tripped
        rule         = $slot.rule
        detail       = $slot.detail
        time         = $slot.time
        blenderPeak  = $slot.blenderPeak
        processPeak  = $slot.processPeak
    }
}
