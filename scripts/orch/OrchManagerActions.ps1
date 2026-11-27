# OrchManagerActions.ps1 - validate and run the router's fixed action whitelist.
# Windows PowerShell 5.1 only. Paths, areas, briefs and gates are checked here, never by the model.

if (-not (Test-Path function:Get-OrchBookingData)) {
    . (Join-Path $PSScriptRoot 'OrchQueueGo.ps1')
}
if (-not (Test-Path function:Get-OrchManagerHandoffRoot)) {
    . (Join-Path $PSScriptRoot 'OrchManagerPacketChats.ps1')
}

$script:OrchManagerActionKinds = @(
    'fleet-enqueue', 'fleet-cancel', 'msg-send', 'brief-write', 'chat-carry', 'queue-book',
    'queue-go', 'queue-release', 'decide-add', 'log'
)
$script:OrchForbiddenShellPattern = '(?i)(\bRun-UnityJob(?:\.ps1)?\b|\borch\s+unity\b|\bunity(?:\.exe)?\s+(?:command|recompile|test)\b|\$\{?[A-Za-z_:]*unity[A-Za-z_]*\}?\s+(?:command|recompile|test)\b|\bgit\s+push\b|\bRemove-Item\b|\bStop-Process\b|\bSaveScene\b|\brm\s+-rf\b)'

function Get-OrchForbiddenShellMatch {
    param([string] $Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $m = [regex]::Match($Text, $script:OrchForbiddenShellPattern)
    if ($m.Success) { return [string]$m.Value }
    return ''
}

function Get-OrchManagerFleetRoot {
    param([string] $Root)
    if (Test-Path function:Get-OrchFleetRoot) { return (Get-OrchFleetRoot $null) }
    return 'A:\ZomberaTemp\fleet'
}

function Get-OrchManagerAreaLab {
    param([string] $Root, [string] $Area)
    if (-not (Test-OrchFleetArea $Area)) { return '' }
    if (Test-Path function:Read-OrchLabRegistry) {
        $registry = Read-OrchLabRegistry $Root
        if ($registry.Contains($Area)) {
            $lab = [string]$registry[$Area].lab
            if ([IO.Directory]::Exists($lab)) { return $lab }
        }
    }
    $fleet = Get-OrchManagerFleetRoot $Root
    $fallback = Join-Path $fleet $Area
    if ([IO.Directory]::Exists($fallback)) { return $fallback }
    return ''
}

function Resolve-OrchManagerInputPath {
    param([string] $Root, [string] $Area, [string] $Path, [switch] $MustExist)
    if ([string]::IsNullOrWhiteSpace($Path)) { Throw-Orch 3 'manager: a path is required' }
    $lab = Get-OrchManagerAreaLab $Root $Area
    if ([string]::IsNullOrWhiteSpace($lab)) { Throw-Orch 2 "refused: no lab for area $Area" }
    $full = $Path
    if (-not [IO.Path]::IsPathRooted($full)) { $full = Join-Path $lab $full }
    $full = [IO.Path]::GetFullPath($full)
    $fleet = Get-OrchManagerFleetRoot $Root
    $insideLab = Test-OrchPathWithin $lab $full
    $insideFleet = Test-OrchPathWithin $fleet $full
    if (-not $insideLab -and -not $insideFleet) { Throw-Orch 2 "refused: path is outside the fleet root: $full" }
    if (Test-OrchReparseAncestors $full) { Throw-Orch 2 "refused: path passes through a reparse point: $full" }
    if ($MustExist -and -not [IO.File]::Exists($full)) { Throw-Orch 2 "refused: file does not exist: $full" }
    return $full
}

function Invoke-OrchManagerPreflightCheck {
    param([string] $Root, [string] $Area, [string] $Lab)
    if ((Test-OrchUnderTestState $Root) -and $env:ORCH_TEST_MANAGER_PREFLIGHT -eq 'pass') {
        return [pscustomobject]@{ ok = $true; detail = 'test preflight pass' }
    }
    if ((Test-OrchUnderTestState $Root) -and $env:ORCH_TEST_MANAGER_PREFLIGHT -eq 'fail') {
        return [pscustomobject]@{ ok = $false; detail = 'test preflight fail' }
    }
    $info = Read-OrchLabInfo $Lab
    $repo = ''
    if ($null -ne $info) { $repo = [string]$info.source }
    if ([string]::IsNullOrWhiteSpace($repo) -or -not [IO.Directory]::Exists($repo)) {
        return [pscustomobject]@{ ok = $false; detail = 'lab has no readable source repo' }
    }
    $work = Join-Path (Join-Path $Root 'manager') 'preflight'
    foreach ($name in @('saves', 'jobs')) {
        $p = Join-Path $work $name
        if (-not [IO.Directory]::Exists($p)) { $null = [IO.Directory]::CreateDirectory($p) }
    }
    $parsed = ConvertTo-OrchArgs @('-Offline', '-Repo', $repo, '-SavesDir', (Join-Path $work 'saves'),
        '-JobsDir', (Join-Path $work 'jobs'), '-CpuSample', '0', '-MinFreeGB', '0', '-CpuMax', '100')
    $savedExit = $script:OrchResultExit
    try {
        $r = Invoke-OrchPreflight $parsed $Root 'orchestrator'
        $ok = [bool]$r.Data.ok
        $failed = @($r.Data.checks | Where-Object { [string]$_.status -eq 'FAIL' } | ForEach-Object { [string]$_.name })
        $detail = 'preflight passed'
        if (-not $ok) { $detail = 'preflight failed: ' + ($failed -join ',') }
        return [pscustomobject]@{ ok = $ok; detail = $detail }
    } catch {
        return [pscustomobject]@{ ok = $false; detail = ('preflight error: ' + $_.Exception.Message) }
    } finally { $script:OrchResultExit = $savedExit }
}

function New-OrchManagerActionResult {
    param([string] $Kind, [string] $Status, [string] $Reason = '', [string] $Detail = '')
    return [pscustomobject]@{ Kind = $Kind; Status = $Status; Reason = $Reason; Detail = $Detail }
}

function Invoke-OrchManagerAction {
    param([string] $Root, $Action, [switch] $Shadow, [string] $HandoffRoot = '')
    $kind = ''
    if ($null -ne $Action -and (Test-OrchProp $Action 'action')) { $kind = [string]$Action.action }
    if ($kind -notin $script:OrchManagerActionKinds) {
        return (New-OrchManagerActionResult $kind 'refused' "unknown action '$kind'")
    }
    $mode = Get-OrchMode $Root
    if ($mode -eq 'claude') { return (New-OrchManagerActionResult $kind 'refused' 'claude mode: managers do nothing') }
    $detail = ''
    try {
        switch ($kind) {
            'log' {
                $text = [string]$Action.text
                if ([string]::IsNullOrWhiteSpace($text)) { Throw-Orch 2 'refused: log text is empty' }
                if ($text.Length -gt 4000) { Throw-Orch 2 'refused: log text exceeds 4000 characters' }
                if (-not $Shadow) {
                    $parsed = ConvertTo-OrchArgs @($text)
                    $null = Invoke-Log $parsed $Root 'orchestrator'
                    $detail = 'logged'
                } else { $detail = 'would log' }
            }
            'brief-write' {
                $area = [string]$Action.area
                $lab = Get-OrchManagerAreaLab $Root $area
                if ([string]::IsNullOrWhiteSpace($lab)) { Throw-Orch 2 "refused: area does not exist: $area" }
                $name = [string]$Action.name
                if ([string]::IsNullOrWhiteSpace($name) -or $name -match '[\\/:*?"<>|]' -or $name -match '(^|\.)\.\.($|\.)' -or $name -match '^\.') {
                    Throw-Orch 2 "refused: invalid brief name '$name'"
                }
                if ($name -notmatch '(?i)\.md$') { $name += '.md' }
                $text = [string]$Action.text
                if ([string]::IsNullOrWhiteSpace($text)) { Throw-Orch 2 'refused: brief text is empty' }
                if ([Text.Encoding]::UTF8.GetByteCount($text) -gt 12000) { Throw-Orch 2 'refused: brief text exceeds 12000 bytes' }
                $hit = Get-OrchForbiddenShellMatch $text
                if ($hit) { Throw-Orch 2 "refused: brief contains a forbidden shell word: $hit" }
                $dir = Join-Path $lab 'briefs'
                $path = [IO.Path]::GetFullPath((Join-Path $dir $name))
                if (-not (Test-OrchPathWithin $dir $path)) { Throw-Orch 2 'refused: brief escapes its briefs folder' }
                if (-not (Test-OrchPathWithin (Get-OrchManagerFleetRoot $Root) $path)) { Throw-Orch 2 'refused: brief is outside the fleet root' }
                if (-not $Shadow) {
                    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
                    Write-OrchTextAtomic -Path $path -Text $text
                    $detail = $path
                } else { $detail = "would write $path" }
            }
            'chat-carry' {
                $area = [string]$Action.area
                if (-not (Test-OrchFleetArea $area)) {
                    Throw-Orch 2 "refused: chat name must be [a-z0-9-]{1,40}: '$area'"
                }
                $handoffRoot = Get-OrchManagerHandoffRoot -Root $Root -HandoffRoot $HandoffRoot
                $handoff = Join-Path $handoffRoot ($area + '.md')
                if (-not [IO.Directory]::Exists($handoffRoot) -or -not [IO.File]::Exists($handoff)) {
                    Throw-Orch 2 "refused: no handoff file for $area under $handoffRoot"
                }
                $gate = Get-OrchGate -StateRoot $Root
                if ($gate.holds.ContainsKey('bridge-launch')) {
                    Throw-Orch 2 "refused: hold bridge-launch $([string]$gate.holds['bridge-launch'])"
                }
                $fleet = Read-OrchFleetState $Root
                $busy = @(Get-OrchFleetJobs $fleet | Where-Object {
                    [string]$_.area -ceq $area -and [string]$_.state -in @('queued', 'starting', 'running')
                })
                if ($busy.Count -gt 0) {
                    Throw-Orch 2 "refused: area already has fleet job $($busy[0].id) $($busy[0].state): $area"
                }
                $lab = Get-OrchManagerAreaLab $Root $area
                if ([string]::IsNullOrWhiteSpace($lab)) { Throw-Orch 2 "refused: area does not exist: $area" }
                $statusPath = Join-Path $handoffRoot ($area + '.status.md')
                $next = ([string]$Action.next).Trim()
                $template = ''
                $carrierPath = Join-Path $handoffRoot 'CHAT-CARRIER.md'
                if ([IO.File]::Exists($carrierPath)) {
                    $template = [IO.File]::ReadAllText($carrierPath, [Text.Encoding]::UTF8)
                }
                if ([string]::IsNullOrWhiteSpace($template)) {
                    $template = @(
                        '# Carry chat {{NAME}}', '',
                        'You are carrying the Claude chat {{NAME}} in fleet area {{NAME}}.', '',
                        '- Handoff: {{HANDOFF}}',
                        '- Status file to update when done: {{STATUS_FILE}}',
                        '- Next step: {{NEXT}}', '',
                        "Read the handoff first. Work only in this area's lab and its ownership globs.",
                        'Finish by reporting what changed and what is still waiting.'
                    ) -join "`r`n"
                }
                $text = $template.Replace('{{NAME}}', $area).Replace('{{HANDOFF}}', $handoff).Replace('{{STATUS_FILE}}', $statusPath).Replace('{{NEXT}}', $next)
                if ([Text.Encoding]::UTF8.GetByteCount($text) -gt 12000) { Throw-Orch 2 'refused: chat brief exceeds 12000 bytes' }
                $hit = Get-OrchForbiddenShellMatch $text
                if ($hit) { Throw-Orch 2 "refused: chat brief contains a forbidden shell word: $hit" }
                $dir = Join-Path $lab 'briefs'
                $path = [IO.Path]::GetFullPath((Join-Path $dir ($area + '-carry.md')))
                if (-not (Test-OrchPathWithin $dir $path)) { Throw-Orch 2 'refused: chat brief escapes its briefs folder' }
                if (-not (Test-OrchPathWithin (Get-OrchManagerFleetRoot $Root) $path)) { Throw-Orch 2 'refused: chat brief is outside the fleet root' }
                if (-not $Shadow) {
                    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
                    Write-OrchTextAtomic -Path $path -Text $text
                    $enqueued = Invoke-OrchFleetEnqueue (ConvertTo-OrchArgs @('-Area', $area, '-TaskFile', $path)) $Root
                    $detail = "$path; $([string]$enqueued.Text)"
                } else { $detail = "would carry $area to $path" }
            }
            'fleet-enqueue' {
                $area = [string]$Action.area
                if ([string]::IsNullOrWhiteSpace((Get-OrchManagerAreaLab $Root $area))) { Throw-Orch 2 "refused: area does not exist: $area" }
                $task = Resolve-OrchManagerInputPath $Root $area ([string]$Action.taskFile) -MustExist
                $needs = @()
                if (Test-OrchProp $Action 'needs') { $needs = @($Action.needs | ForEach-Object { [string]$_ }) }
                foreach ($n in $needs) { if ($n -notin @('editor', 'blender', 'tests-heavy')) { Throw-Orch 2 "refused: invalid need '$n'" } }
                if (-not $Shadow) {
                    $parsed = ConvertTo-OrchArgs (@('-Area', $area, '-TaskFile', $task) + $(if ($needs.Count -gt 0) { @('-Needs', ($needs -join ',')) } else { @() }))
                    $r = Invoke-OrchFleetEnqueue $parsed $Root
                    $detail = [string]$r.Text
                } else { $detail = "would enqueue $area $task" }
            }
            'fleet-cancel' {
                $area = [string]$Action.area
                if ([string]::IsNullOrWhiteSpace((Get-OrchManagerAreaLab $Root $area))) { Throw-Orch 2 "refused: area does not exist: $area" }
                if (-not $Shadow) {
                    $r = Invoke-OrchFleetCancel (ConvertTo-OrchArgs @('-Area', $area)) $Root
                    $detail = [string]$r.Text
                } else { $detail = "would cancel $area" }
            }
            'msg-send' {
                $to = [string]$Action.to
                Assert-OrchMailAddress $to -AllowOrchestrator | Out-Null
                $text = [string]$Action.text
                if ([string]::IsNullOrWhiteSpace($text)) { Throw-Orch 2 'refused: message text is empty' }
                if ([Text.Encoding]::UTF8.GetByteCount($text) -gt 16384) { Throw-Orch 2 'refused: message exceeds 16384 bytes' }
                if (-not $Shadow) {
                    $id = Send-OrchMailMessage $Root 'orchestrator' $to $text $false
                    $detail = "message $id to $to"
                } else { $detail = "would message $to" }
            }
            'queue-book' {
                $area = [string]$Action.area
                if ([string]::IsNullOrWhiteSpace((Get-OrchManagerAreaLab $Root $area))) { Throw-Orch 2 "refused: area does not exist: $area" }
                $file = Resolve-OrchManagerInputPath $Root $area ([string]$Action.bookingFile) -MustExist
                $data = Get-OrchBookingData $file
                if (-not $Shadow) {
                    $id = 'mgr-' + $area + '-' + [guid]::NewGuid().ToString('N').Substring(0, 10)
                    $parsed = ConvertTo-OrchArgs @($id, '-Owner', $area, '-Kind', $data.kind, '-Booking', $file, '-Note', 'manager booking')
                    $r = Invoke-QueueBook $parsed $Root 'orchestrator'
                    $detail = [string]$r.Text
                } else { $detail = "would book $area $file" }
            }
            'queue-go' {
                $id = [string]$Action.bookingId
                if ([string]::IsNullOrWhiteSpace($id)) { Throw-Orch 2 'refused: queue-go needs a bookingId' }
                $state = ConvertTo-OrchState -Events (Read-OrchStore $Root).Events -Health 'ok'
                $check = Get-OrchQueueGoValidation $Root $state $id
                if (-not $check.ok) { Throw-Orch 2 "refused: $($check.reason)" }
                if (-not $Shadow) {
                    $owner = [string]$check.booking.owner
                    $pf = Invoke-OrchManagerPreflightCheck $Root $owner (Get-OrchManagerAreaLab $Root $owner)
                    if (-not $pf.ok) { Throw-Orch 2 "refused: $($pf.detail)" }
                    $r = Invoke-QueueGo (ConvertTo-OrchArgs @($id)) $Root 'orchestrator'
                    $detail = [string]$r.Text
                } else { $detail = "would go $id (preflight deferred in shadow)" }
            }
            'queue-release' {
                $id = [string]$Action.bookingId
                if ([string]::IsNullOrWhiteSpace($id)) { Throw-Orch 2 'refused: queue-release needs a bookingId' }
                $state = ConvertTo-OrchState -Events (Read-OrchStore $Root).Events -Health 'ok'
                $booking = $null
                foreach ($b in @($state.bookings)) { if ([string]$b.id -ceq $id) { $booking = $b } }
                if ($null -eq $booking) { Throw-Orch 2 "refused: unknown booking '$id'" }
                if ([string]$booking.state -ne 'holding') { Throw-Orch 2 "refused: booking '$id' is not holding" }
                if (-not $Shadow) {
                    $owner = [string]$booking.owner
                    if ([string]::IsNullOrWhiteSpace($owner)) { $owner = 'orchestrator' }
                    $r = Invoke-QueueRelease (ConvertTo-OrchArgs @($id, '-Result', 'pass', '-Note', 'manager release')) $Root $owner
                    $detail = [string]$r.Text
                } else { $detail = "would release $id" }
            }
            'decide-add' {
                $question = [string]$Action.question
                if ([string]::IsNullOrWhiteSpace($question)) { Throw-Orch 2 'refused: decision question is empty' }
                if ($question.Length -gt 4000) { Throw-Orch 2 'refused: decision question exceeds 4000 characters' }
                $options = @()
                if (Test-OrchProp $Action 'options') { $options = @($Action.options | ForEach-Object { [string]$_ }) }
                if (-not $Shadow) {
                    $state = ConvertTo-OrchState -Events (Read-OrchStore $Root).Events -Health 'ok'
                    $id = 'mgr-' + (Get-OrchUtc).Replace(':', '').Replace('-', '').Replace('.', '').Replace('T', '').Replace('Z', '')
                    $existing = @($state.decisions | Where-Object { [string]$_.id -ceq $id })
                    if ($existing.Count -gt 0) { $id += '-' + [guid]::NewGuid().ToString('N').Substring(0, 4) }
                    $argList = @($id, '-Question', $question)
                    if ($options.Count -gt 0) { $argList += @('-Options', ($options -join ';')) }
                    $parsed = ConvertTo-OrchArgs $argList
                    $r = Invoke-DecideAdd $parsed $Root 'orchestrator'
                    $detail = [string]$r.Text
                } else { $detail = 'would add decision' }
            }
        }
        if ($Shadow) { return (New-OrchManagerActionResult $kind 'shadow' '' $detail) }
        return (New-OrchManagerActionResult $kind 'executed' '' $detail)
    } catch {
        return (New-OrchManagerActionResult $kind 'refused' ([string]$_.Exception.Message))
    }
}
