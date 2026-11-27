# Test-ManagersChats.ps1 - T12b: the Chats packet section and the chat-carry action.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
function New-HandoffRoot([string] $CaseRoot, [string] $Leaf = 'handoff') {
    $dir = Join-Path $CaseRoot $Leaf
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function Write-ChatFixture([string] $Root, [string] $Name, [string] $State = 'idle', [string] $Status = 'idle', [string] $Waiting = '-') {
    Write-Text (Join-Path $Root ($Name + '.md')) ("# $Name handoff`r`n`r`n## Goal`r`nFixture chat.`r`n")
    Write-Text (Join-Path $Root ($Name + '.status.md')) ("status: $Status`r`nnext: keep going`r`nwaiting-on: $Waiting`r`nrun-dirs: -`r`n")
}
function Write-ChatIndex([string] $Root, [string[]] $Lines) {
    Write-Text (Join-Path $Root 'INDEX.md') ((@('# Chat index', '') + @($Lines)) -join "`r`n")
}
function Add-ManyChats([string] $Root, [int] $Count) {
    $lines = @()
    for ($i = 0; $i -lt $Count; $i++) {
        $name = ('chat-{0:d2}' -f $i)
        $state = 'idle'; $status = 'idle'; $waiting = '-'
        if ($i -eq 0) { $state = 'running'; $status = 'running' }
        if ($i % 5 -eq 0) { $waiting = 'user' }
        Write-ChatFixture $Root $name $state $status $waiting
        $lines += "- $name | $state | $status | $name.md | run-$i"
    }
    Write-ChatIndex $Root $lines
}
function Get-ChatRefusal([string] $State, [string] $Pattern) {
    $hits = @(Get-Events $State | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.reason -match $Pattern })
    if ($hits.Count -eq 0) { return $null }
    return $hits[$hits.Count - 1]
}
function Get-PacketText([string] $Out) {
    $m = [regex]::Match([string]$Out, 'packet=([^\r\n]+?)\s+bytes=')
    if ($m.Success -and [IO.File]::Exists($m.Groups[1].Value.Trim())) { return (Read-Text $m.Groups[1].Value.Trim()) }
    return ''
}
# A bridge-launch hold also refuses the manager session itself, so the carry validation is
# invoked directly here: same function, same store, same handoff root, no router launch.
function Invoke-ManagerActionDirect([string] $State, $Action) {
    $scriptPath = Join-Path $script:case.Root ('direct-action-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.ps1')
    $here = Join-Path $labRoot 'scripts\orch'
    $json = ConvertTo-Json -InputObject $Action -Compress
    $lines = @(
        '$ErrorActionPreference = ''Stop''',
        ("`$here = '" + ($here -replace "'", "''") + "'"),
        ". (Join-Path `$here 'OrchStore.ps1')",
        ". (Join-Path `$here 'OrchCommands.ps1')",
        ". (Join-Path `$here 'OrchFleetCommon.ps1')",
        ". (Join-Path `$here 'OrchOwners.ps1')",
        ". (Join-Path `$here 'OrchLab.ps1')",
        ". (Join-Path `$here 'OrchFleetStore.ps1')",
        ". (Join-Path `$here 'OrchDigest.ps1')",
        ". (Join-Path `$here 'OrchFleetStart.ps1')",
        ". (Join-Path `$here 'OrchFleetFinish.ps1')",
        ". (Join-Path `$here 'OrchFleet.ps1')",
        ". (Join-Path `$here 'OrchMode.ps1')",
        ". (Join-Path `$here 'OrchGateCommands.ps1')",
        ". (Join-Path `$here 'OrchManagerBudget.ps1')",
        ". (Join-Path `$here 'OrchManagerPacketChats.ps1')",
        ". (Join-Path `$here 'OrchManagerPacket.ps1')",
        ". (Join-Path `$here 'OrchManagerActions.ps1')",
        ("`$action = ConvertFrom-Json -InputObject '" + ($json -replace "'", "''") + "'"),
        ("`$r = Invoke-OrchManagerAction -Root '" + ($State -replace "'", "''") + "' -Action `$action"),
        '[ordered]@{ kind = $r.Kind; status = $r.Status; reason = $r.Reason; detail = $r.Detail } | ConvertTo-Json -Compress'
    )
    Write-Text $scriptPath ($lines -join "`r`n")
    $out = @(& $script:psExe -NoProfile -ExecutionPolicy Bypass -File $scriptPath 2>&1 | ForEach-Object { [string]$_ })
    $jsonLines = @($out | Where-Object { $_.Trim().StartsWith('{') })
    if ($jsonLines.Count -gt 0) {
        try { return (ConvertFrom-Json -InputObject $jsonLines[$jsonLines.Count - 1] -ErrorAction Stop) } catch { }
    }
    return $null
}

function Test-ManagerPacketChats {
    $case = New-Case 'packet-chats'
    $handoff = New-HandoffRoot $case.Root
    Add-ManyChats $handoff 80
    Write-Text (Join-Path $case.State 'handoff-root.txt') ($handoff + "`r`n")
    $packet = Get-ManagerPacket $case.State
    $text = [string]$packet.Text
    $bytes = [Text.Encoding]::UTF8.GetByteCount($text)
    $start = $text.IndexOf('## Chats')
    $end = -1
    if ($start -ge 0) { $end = $text.IndexOf("`r`n## ", $start + 3) }
    $section = ''
    if ($start -ge 0 -and $end -gt $start) { $section = $text.Substring($start, $end - $start) }
    $sectionBytes = [Text.Encoding]::UTF8.GetByteCount($section)
    Check 'the packet has a Chats section with fixture rows' ($packet.Result.exit -eq 0 -and $start -ge 0 -and
        $section -match 'chat-00' -and $section -match 'status=running' -and $section -match 'waiting-on=user') "exit=$($packet.Result.exit) start=$start bytes=$bytes $($packet.Result.err)"
    Check '80 chats fit the ~1 KB Chats budget and the 12 KB packet' ($bytes -gt 0 -and $bytes -lt 12288 -and
        $sectionBytes -gt 0 -and $sectionBytes -le 1200 -and $section -match '\(\d+ more chats dropped\)') "bytes=$bytes section=$sectionBytes"
    MustDetect 'the active chat is kept and the overflow is counted' ($section -match 'chat-00' -and
        $section -match '\(\d+ more chats dropped\)')

    $override = New-HandoffRoot $case.Root 'handoff-override'
    Write-ChatFixture $override 'override-chat'
    Write-ChatIndex $override @('- override-chat | idle | idle | override-chat.md | -')
    $withFlag = Invoke-Orch $case.State @('manager', 'packet', '-HandoffRoot', $override)
    $flagText = Get-PacketText $withFlag.out
    Check 'the -HandoffRoot entry point overrides handoff-root.txt' ($withFlag.exit -eq 0 -and
        $flagText.Contains('override-chat') -and -not $flagText.Contains('chat-00')) "exit=$($withFlag.exit) $($withFlag.err)"
    $missing = Invoke-Orch $case.State @('manager', 'packet', '-HandoffRoot', (Join-Path $case.Root 'no-such-handoff'))
    $missingText = Get-PacketText $missing.out
    Check 'a missing handoff root gives the (no handoff root) line' ($missing.exit -eq 0 -and
        $missingText.Contains('(no handoff root)')) "exit=$($missing.exit) $($missing.err)"
}

function Test-ManagerChatCarry {
    $case = New-Case 'chat-carry'
    $null = Enable-DeepSeek $case.State
    $handoff = New-HandoffRoot $case.Root
    Write-ChatFixture $handoff 'area-one'
    Write-ChatIndex $handoff @('- area-one | idle | idle | area-one.md | -')
    Write-Text (Join-Path $case.State 'handoff-root.txt') $handoff

    Set-Final (Get-FinalActions @(@{ action = 'chat-carry'; area = 'Bad_Name'; next = 'nope' }))
    $null = Invoke-Router $case.State
    $badName = Get-ChatRefusal $case.State 'chat name'
    Check 'chat-carry refuses a name outside the area rule' ($null -ne $badName) "refusals=$((Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'manager.refused' }).Count)"
    Set-Final (Get-FinalActions @(@{ action = 'chat-carry'; area = 'ghost'; next = 'nope' }))
    $null = Invoke-Router $case.State
    $missing = Get-ChatRefusal $case.State 'no handoff file'
    Check 'chat-carry refuses a missing handoff file' ($null -ne $missing) "refusals=$((Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'manager.refused' }).Count)"

    $null = Invoke-Orch $case.State @('hold', 'set', 'bridge-launch', '-Reason', 'carry test', '-Actor', 'user')
    $savedFleetRoot = $env:ORCH_FLEET_ROOT
    $env:ORCH_FLEET_ROOT = $case.Fleet
    try { $held = Invoke-ManagerActionDirect $case.State @{ action = 'chat-carry'; area = 'area-one'; next = 'nope' } }
    finally { $env:ORCH_FLEET_ROOT = $savedFleetRoot }
    $heldJobs = @(Get-Jobs $case.State | Where-Object { [string]$_.area -eq 'area-one' })
    Check 'chat-carry refuses a bridge-launch hold' ($null -ne $held -and [string]$held.status -eq 'refused' -and
        [string]$held.reason -match 'hold bridge-launch' -and $heldJobs.Count -eq 0) "result=$($held | ConvertTo-Json -Compress)"
    $null = Invoke-Orch $case.State @('hold', 'clear', 'bridge-launch', '-Actor', 'user')

    $queuedTask = Join-Path $case.Lab 'briefs\already-queued.md'
    Write-Text $queuedTask "# queued`r`n"
    $null = Invoke-Orch $case.State @('fleet', 'enqueue', '-Area', 'area-one', '-TaskFile', $queuedTask)
    Set-Final (Get-FinalActions @(@{ action = 'chat-carry'; area = 'area-one'; next = 'nope' }))
    $null = Invoke-Router $case.State
    $busy = Get-ChatRefusal $case.State 'already has fleet job'
    Check 'chat-carry refuses an area with a queued fleet job' ($null -ne $busy) "refusals=$((Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'manager.refused' }).Count)"
    MustDetect 'all four carry refusals are recorded' ($null -ne $badName -and $badName.reason -match 'chat name' -and
        $null -ne $missing -and $missing.reason -match 'no handoff file' -and
        $null -ne $held -and $held.reason -match 'hold bridge-launch' -and
        $null -ne $busy -and $busy.reason -match 'already has fleet job')

    $null = Invoke-Orch $case.State @('lab', 'new', '-Area', 'area-two', '-Source', $case.Source, '-FleetRoot', $case.Fleet, '-Paths', 'src,other')
    $null = Invoke-Orch $case.State @('owners', 'set', '-Area', 'area-two', '-Globs', 'src/*')
    Write-ChatFixture $handoff 'area-two'
    Write-ChatIndex $handoff @('- area-one | idle | idle | area-one.md | -', '- area-two | idle | idle | area-two.md | -')
    Set-Final (Get-FinalActions @(@{ action = 'chat-carry'; area = 'area-two'; next = 'do the next thing' }))
    $tick = Invoke-Router $case.State
    $jobs = @(Get-Jobs $case.State | Where-Object { [string]$_.area -eq 'area-two' })
    $brief = ''
    if ($jobs.Count -eq 1) { $brief = Read-Text ([string]$jobs[0].taskFile) }
    $handoffPath = Join-Path $handoff 'area-two.md'
    Check 'deepseek chat-carry enqueues exactly one fleet job' ($tick.exit -eq 0 -and $jobs.Count -eq 1 -and
        [string]$jobs[0].state -in @('queued', 'running')) "exit=$($tick.exit) jobs=$($jobs.Count) state=$([string]$jobs[0].state) $($tick.err)"
    Check 'the carry brief names the handoff, carries next, and has no placeholder' ($brief.Contains($handoffPath) -and
        $brief.Contains('do the next thing') -and -not $brief.Contains('{{')) "length=$($brief.Length)"
    MustDetect 'the enqueued brief is substituted carrier text' ($brief.Contains($handoffPath) -and -not $brief.Contains('{{'))

    $null = Invoke-Orch $case.State @('lab', 'new', '-Area', 'area-three', '-Source', $case.Source, '-FleetRoot', $case.Fleet, '-Paths', 'src,other')
    Write-ChatFixture $handoff 'area-three'
    Write-ChatIndex $handoff @('- area-one | idle | idle | area-one.md | -', '- area-two | idle | idle | area-two.md | -',
        '- area-three | idle | idle | area-three.md | -')
    Write-Text (Join-Path $handoff 'CHAT-CARRIER.md') ("CUSTOM {{NAME}}`r`nHANDOFF={{HANDOFF}}`r`nSTATUS={{STATUS_FILE}}`r`nNEXT={{NEXT}}`r`n")
    Set-Final (Get-FinalActions @(@{ action = 'chat-carry'; area = 'area-three'; next = 'carry on' }))
    $tick3 = Invoke-Router $case.State
    $job3 = @(Get-Jobs $case.State | Where-Object { [string]$_.area -eq 'area-three' })
    $brief3 = ''
    if ($job3.Count -eq 1) { $brief3 = Read-Text ([string]$job3[0].taskFile) }
    Check 'CHAT-CARRIER.md replaces the carrier text and enqueues exactly one fleet job' ($tick3.exit -eq 0 -and $job3.Count -eq 1 -and
        [string]$job3[0].state -in @('queued', 'running') -and
        $brief3.Contains('CUSTOM area-three') -and $brief3.Contains('NEXT=carry on') -and
        $brief3.Contains('STATUS=' + (Join-Path $handoff 'area-three.status.md')) -and -not $brief3.Contains('{{')) "exit=$($tick3.exit) jobs=$($job3.Count) state=$([string]$job3[0].state) $($tick3.err)"
}

function Test-ManagerChatCarryShadow {
    $case = New-Case 'chat-carry-shadow'
    $null = Enable-DeepSeek $case.State
    $null = Invoke-Orch $case.State @('mode', 'shadow')
    $handoff = New-HandoffRoot $case.Root
    Write-ChatFixture $handoff 'area-one'
    Write-ChatIndex $handoff @('- area-one | idle | idle | area-one.md | -')
    Write-Text (Join-Path $case.State 'handoff-root.txt') $handoff
    Set-Final (Get-FinalActions @(@{ action = 'chat-carry'; area = 'area-one'; next = 'shadow next' }))
    $tick = Invoke-Router $case.State
    $shadowFiles = @(Get-ChildItem -LiteralPath (Join-Path $case.State 'shadow') -File -Filter '*.json' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime)
    $shadow = $null
    if ($shadowFiles.Count -gt 0) { $shadow = Read-Json $shadowFiles[$shadowFiles.Count - 1].FullName }
    $brief = Join-Path $case.Lab 'briefs\area-one-carry.md'
    $actions = @()
    if ($null -ne $shadow) { $actions = @($shadow.actions) }
    Check 'shadow chat-carry writes one shadow record and nothing else' ($tick.exit -eq 0 -and $shadowFiles.Count -eq 1 -and
        $actions.Count -eq 1 -and [string]$actions[0].kind -eq 'chat-carry' -and [string]$actions[0].status -eq 'shadow' -and
        -not (Test-Path -LiteralPath $brief) -and @(Get-Jobs $case.State).Count -eq 0) "exit=$($tick.exit) files=$($shadowFiles.Count) actions=$($actions.Count)"
    MustDetect 'shadow mode never enqueues the carry' (@(Get-Jobs $case.State).Count -eq 0 -and -not (Test-Path -LiteralPath $brief))
}

function Test-ManagerChatCarryClaude {
    $case = New-Case 'chat-carry-claude'
    $handoff = New-HandoffRoot $case.Root
    Write-ChatFixture $handoff 'area-one'
    Write-ChatIndex $handoff @('- area-one | idle | idle | area-one.md | -')
    Write-Text (Join-Path $case.State 'handoff-root.txt') $handoff
    Set-Final (Get-FinalActions @(@{ action = 'chat-carry'; area = 'area-one'; next = 'claude next' }))
    $before = @(Get-Events $case.State).Count
    $tick = Invoke-Router $case.State
    $after = @(Get-Events $case.State)
    $brief = Join-Path $case.Lab 'briefs\area-one-carry.md'
    Check 'claude mode: a chat-carry tick does nothing at all' ($tick.exit -eq 0 -and $tick.out -match 'mode=claude tick=noop' -and
        @($after).Count -eq $before -and @(Get-Jobs $case.State).Count -eq 0 -and -not (Test-Path -LiteralPath $brief)) "exit=$($tick.exit) events=$before/$(@($after).Count) $($tick.err)"
    MustDetect 'claude mode leaves no carry job and no carry brief' (@($after).Count -eq $before -and @(Get-Jobs $case.State).Count -eq 0)
}
