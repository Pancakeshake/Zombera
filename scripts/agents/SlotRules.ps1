<#
.SYNOPSIS
    The Unity-slot and Blender rules as code, for every bridge run. Dot-sourced by Invoke-DeepSeek.ps1.

.DESCRIPTION
    A run may not drive the Unity editor or start Blender unless the caller passed -AllowUnity or
    -AllowBlender. Two sources, either one trips the run (exit 4):

        its shell commands   the text of each pwsh/bash/broadcast tool call
        its process tree     the names in its Job Object, polled about once a second

    Text rules (command position only, so reading or grepping about Unity is fine):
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
    BRIDGE_BLENDER_NAMES / BRIDGE_UNITY_NAMES (comma lists of process names) exist for the tests,
    so a test never runs a process called blender that the one-Blender cap would count.
#>

$script:ShellTools = 'pwsh', 'bash', 'broadcast'
$script:CommandStart = '(?:^|[;&|(\n])\s*(?:&\s*|start-process\s+(?:-filepath\s+)?|cmd(?:\.exe)?\s+\\[ck]\s+|call\s+)?'
$script:ProgramPath = '["'']?(?:[^\s"'';&|]*\\)?'
$script:ProgramEnd = '["'']?(?=\s|$|[;&|)])'
$script:UnityRules = @(
    @('unity command', ($script:CommandStart + $script:ProgramPath + 'unity(?:\.exe)?' + $script:ProgramEnd)),
    @('unity editor wrapper', '\b(?:run-unityjob|restart-unity|repair-unitymcpbridge|watch-unitymcpbridge|wait-playtestrun|invoke-unitydiag)\b|\bunity_diag\w*\.py\b'),
    @('unity editor bridge port', '(?:localhost|127\.0\.0\.1|\[::1\]):24566\b|gamedev-mcp-server')
)
$script:BlenderRules = @(
    @('blender command', ($script:CommandStart + $script:ProgramPath + 'blender(?:\.exe)?' + $script:ProgramEnd)),
    @('blender path', 'blender foundation\\[^"'']*\\blender\.exe')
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

# Text has been through ConvertTo-SlotText: lower case, backslashes.
function Find-SlotRule([string] $Text, $Rules) {
    foreach ($r in $Rules) { if ([regex]::IsMatch($Text, $r[1])) { return $r[0] } }
    return $null
}

function ConvertTo-SlotText([string] $Text) { return $Text.ToLowerInvariant().Replace('/', '\') }

function Test-SlotCommand($slot, [string] $Command) {
    $text = ConvertTo-SlotText $Command
    if (-not $slot.allowUnity) {
        $hit = Find-SlotRule $text $script:UnityRules
        if ($hit) { Set-SlotTrip $slot "$hit (pass -AllowUnity inside a granted slot)" $Command; return }
    }
    if (-not $slot.allowBlender) {
        $hit = Find-SlotRule $text $script:BlenderRules
        if ($hit) { Set-SlotTrip $slot "$hit (pass -AllowBlender on the Queue's turn)" $Command }
    }
}

function Add-SlotToolEvent($slot, [string] $Line) {
    if (-not $Line.StartsWith('{"type":"tool_call"')) { return }
    try { $e = $Line | ConvertFrom-Json } catch { return }
    if ($script:ShellTools -contains $e.tool -and $e.input) { Test-SlotCommand $slot "$($e.input.command)" }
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
