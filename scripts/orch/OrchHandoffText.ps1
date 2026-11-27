# OrchHandoffText.ps1 - bounded handoff sections and compact builder.
# Windows PowerShell 5.1 only. Pure text assembly; snapshots and I/O live in
# OrchHandoffStore.ps1. Required contract content is never replaced wholesale.

if (-not (Test-Path function:Get-OrchHandoffOriginalRequest)) {
    . (Join-Path $PSScriptRoot 'OrchHandoffStore.ps1')
}
if (-not (Get-Variable -Name OrchChatHandoffMaxBytes -Scope Script -ErrorAction SilentlyContinue)) {
    $script:OrchChatHandoffMaxBytes = 16384
}

function Get-OrchHandoffPropValue {
    param($Object, [string[]] $Names)
    if ($null -eq $Object) { return '' }
    foreach ($name in @($Names)) {
        if ($Object -is [System.Collections.IDictionary]) {
            if ($Object.Contains($name) -and $null -ne $Object[$name]) { return [string]$Object[$name] }
        } elseif ($null -ne $Object.PSObject.Properties[$name]) {
            return [string]$Object.PSObject.Properties[$name].Value
        }
    }
    return ''
}

function Get-OrchHandoffBounded {
    param([string] $Text, [int] $MaxChars)
    $value = [string]$Text
    if ($MaxChars -le 0 -or $value.Length -le $MaxChars) { return $value }
    return $value.Substring(0, $MaxChars) + '...'
}

function Format-OrchHandoffList {
    param($Value)
    $items = @()
    foreach ($item in @($Value)) {
        $text = ([string]$item).Trim()
        if (-not [string]::IsNullOrWhiteSpace($text)) { $items += $text }
    }
    if ($items.Count -eq 0) { return '' }
    return ($items -join ', ')
}

function Get-OrchHandoffReportField {
    param([string] $Report, [string[]] $Labels)
    foreach ($label in @($Labels)) {
        $m = [regex]::Match([string]$Report, '(?im)^\s*(?:-\s*)?' + [regex]::Escape($label) + '\s*:\s*(.+?)\s*$')
        if ($m.Success -and -not [string]::IsNullOrWhiteSpace([string]$m.Groups[1].Value)) {
            return ([string]$m.Groups[1].Value).Trim()
        }
    }
    return ''
}

function Get-OrchHandoffRecordedValue {
    param($Row, [string[]] $Names)
    return (Get-OrchHandoffPropValue $Row $Names)
}

function Get-OrchHandoffRecordedRaw {
    param($Row, [string[]] $Names)
    if ($null -eq $Row) { return $null }
    foreach ($name in @($Names)) {
        if ($Row -is [System.Collections.IDictionary]) {
            if ($Row.Contains($name) -and $null -ne $Row[$name]) { return $Row[$name] }
        } elseif ($null -ne $Row.PSObject.Properties[$name]) {
            return $Row.PSObject.Properties[$name].Value
        }
    }
    return $null
}

function Get-OrchHandoffBaseCommit {
    param($Row)
    # Only fields whose producer contract means a commit. A source/head alias is not a base.
    foreach ($name in @('baseCommit', 'baseSha', 'base_commit', 'labBase')) {
        $raw = (Get-OrchHandoffRecordedValue $Row @($name)).Trim()
        if ([string]::IsNullOrWhiteSpace($raw)) { continue }
        if ($raw -match '^(?i)[0-9a-f]{7,40}$') { return $raw }
    }
    return ''
}

function Format-OrchHandoffIdentity {
    param($Row)
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $lines.Add('- title: ' + [string]$Row.title)
    $lines.Add('- name: ' + [string]$Row.name)
    $lines.Add('- chat: ' + [string]$Row.name)
    $session = [string]$Row.sessionId
    if ([string]::IsNullOrWhiteSpace($session)) { $session = '(not recorded)' }
    $lines.Add('- sessionId: ' + $session)
    $cli = [string]$Row.cliSessionId
    if (-not [string]::IsNullOrWhiteSpace($cli)) { $lines.Add('- cliSessionId: ' + $cli) }
    $carrier = (Get-OrchHandoffRecordedValue $Row @('carrier', 'driver')).Trim()
    if ([string]::IsNullOrWhiteSpace($carrier)) { $carrier = '(not recorded)' }
    $provider = (Get-OrchHandoffRecordedValue $Row @('provider')).Trim()
    if ([string]::IsNullOrWhiteSpace($provider)) { $provider = $carrier }
    $lines.Add('- carrier: ' + $carrier)
    $lines.Add('- provider: ' + $provider)
    $branch = [string]$Row.branch
    if ([string]::IsNullOrWhiteSpace($branch)) { $branch = '(not recorded)' }
    $worktree = [string]$Row.worktree
    if ([string]::IsNullOrWhiteSpace($worktree)) { $worktree = '(not recorded)' }
    $lines.Add('- branch: ' + $branch)
    $lines.Add('- worktree: ' + $worktree)
    $lines.Add('- cwd: ' + [string]$Row.cwd)
    $lines.Add('- last activity: ' + [string]$Row.lastActivityUtc)
    $lines.Add('- state: ' + [string]$Row.state)
    $base = Get-OrchHandoffBaseCommit $Row
    if ([string]::IsNullOrWhiteSpace($base)) {
        $lines.Add('- base commit: unknown (not recorded; not HEAD)')
    } else {
        $lines.Add('- base sha: ' + $base)
        $lines.Add('- base commit: ' + $base)
    }
    $spawn = Get-OrchHandoffSpawn $Row
    if (-not [string]::IsNullOrWhiteSpace($spawn)) { $lines.Add('- spawned from: ' + $spawn) }
    return ($lines -join "`r`n")
}

function Format-OrchHandoffOriginalRequest {
    param($Request, [string] $RequestReference, [string] $RequestSha256, [long] $RequestBytes,
        [string] $RequestSource, [string] $RequestCapture, [string] $RequestSelection, [switch] $UseReference)
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $lines.Add('- status: received first user request; reference only, never a new approval')
    $source = [string]$RequestSource
    if ([string]::IsNullOrWhiteSpace($source)) { $source = [string]$Request.Source }
    $capture = [string]$RequestCapture
    if ([string]::IsNullOrWhiteSpace($capture)) { $capture = [string]$Request.Capture }
    $selection = [string]$RequestSelection
    if ([string]::IsNullOrWhiteSpace($selection)) { $selection = [string]$Request.Selection }
    $sha = [string]$RequestSha256
    if ([string]::IsNullOrWhiteSpace($sha)) { $sha = [string]$Request.Sha256 }
    $bytes = [long]$RequestBytes
    if ($bytes -le 0) { $bytes = [long]$Request.Bytes }
    $lines.Add('- source: ' + $source)
    if (-not [string]::IsNullOrWhiteSpace($selection)) { $lines.Add('- selection: ' + $selection) }
    if (-not [string]::IsNullOrWhiteSpace($capture)) { $lines.Add('- capture: ' + $capture) }
    $lines.Add('- sha256: ' + $sha)
    $lines.Add('- utf8 bytes: ' + [string]$bytes)
    $lines.Add('- Goal below is derived and is not authoritative for the original request')
    if (-not [string]::IsNullOrWhiteSpace($RequestReference)) {
        $lines.Add('- snapshot: ' + $RequestReference)
    }
    if ($UseReference -and -not [string]::IsNullOrWhiteSpace($RequestReference)) {
        $lines.Add('- text: omitted from this bounded handoff; read the exact UTF-8 snapshot before action')
        $lines.Add('- read requirement: read the snapshot named above; do not treat this summary as the original')
    } else {
        $lines.Add('- text (exact, UTF-8):')
        $lines.Add([string]$Request.Text)
    }
    return ($lines -join "`r`n")
}

function Format-OrchHandoffProgress {
    param($Row, [string] $ReportText, [int] $ReportMaxChars)
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $done = (Get-OrchHandoffRecordedValue $Row @('done', 'completed', 'resolution')).Trim()
    if ([string]::IsNullOrWhiteSpace($done)) { $done = '(not recorded; do not claim completion from this handoff)' }
    $status = ([string]$Row.status).Trim()
    if ([string]::IsNullOrWhiteSpace($status)) { $status = '(not recorded)' }
    $pending = (Get-OrchHandoffRecordedValue $Row @('pending', 'next', 'nextTask', 'needsAction')).Trim()
    if ([string]::IsNullOrWhiteSpace($pending)) { $pending = '(not recorded; carrier must state a concrete next task or explicitly unknown)' }
    $changed = Format-OrchHandoffList (Get-OrchHandoffRecordedRaw $Row @('changedFiles', 'filesChanged', 'reportedChangedFiles'))
    if ([string]::IsNullOrWhiteSpace($changed)) { $changed = Get-OrchHandoffReportField $ReportText @('changed files', 'changedFiles', 'files changed', 'files written', 'wrote') }
    if ([string]::IsNullOrWhiteSpace($changed)) { $changed = '(not recorded)' }
    $tests = Format-OrchHandoffList (Get-OrchHandoffRecordedRaw $Row @('tests', 'testsRun', 'reportedTests'))
    if ([string]::IsNullOrWhiteSpace($tests)) { $tests = Get-OrchHandoffReportField $ReportText @('tests', 'tests run', 'test result', 'test results') }
    if ([string]::IsNullOrWhiteSpace($tests)) { $tests = '(not recorded; no pass claimed)' }
    $verify = Format-OrchHandoffList (Get-OrchHandoffRecordedRaw $Row @('verification', 'verificationEvidence', 'evidence', 'checks'))
    if ([string]::IsNullOrWhiteSpace($verify)) { $verify = Get-OrchHandoffReportField $ReportText @('verification', 'verified', 'evidence', 'checks') }
    if ([string]::IsNullOrWhiteSpace($verify)) { $verify = '(not recorded; unverified)' }
    $lines.Add('- done (reported, unverified): ' + (Get-OrchHandoffBounded $done 1024))
    $lines.Add('- status (reported, unverified): ' + (Get-OrchHandoffBounded $status 1024))
    $lines.Add('- pending / next task: ' + (Get-OrchHandoffBounded $pending 1024))
    $lines.Add('- reported changed files (unverified): ' + (Get-OrchHandoffBounded $changed 1024))
    $lines.Add('- reported tests (unverified): ' + (Get-OrchHandoffBounded $tests 1024))
    $lines.Add('- verification evidence (reported, unverified): ' + (Get-OrchHandoffBounded $verify 1024))
    $lines.Add('### Last turn report (reported, unverified)')
    if ([string]::IsNullOrWhiteSpace($ReportText)) {
        $lines.Add('(none)')
    } elseif ($ReportMaxChars -lt 0) {
        $lines.Add('(report body omitted to keep handoff bounded; structured reported fields above are retained)')
    } elseif ($ReportMaxChars -gt 0 -and $ReportText.Length -gt $ReportMaxChars) {
        $body = Get-OrchHandoffBounded ([string]$ReportText) $ReportMaxChars
        $lines.Add($body)
        $lines.Add('(report body bounded; structured reported fields above are retained)')
    } else {
        $lines.Add([string]$ReportText)
    }
    return ($lines -join "`r`n")
}

function New-OrchChatHandoffSections {
    param($Row, [string] $NotesText, [string] $NotesPath, $CurrentLines, $Runs, $Orch, $Messages, [int] $RecentCount,
        [string] $ReportText, [string] $Rules,
        [string] $OriginalRequest,
        [string] $RequestReference = '', [string] $RequestSha256 = '', [long] $RequestBytes = 0,
        [string] $RequestSource = '', [string] $RequestCapture = '', [string] $RequestSelection = '', [string] $RulesReference = '',
        [switch] $UseRequestReference, [switch] $UseRulesReference,
        [int] $NotesMaxBytes = 6144, [int] $ReportMaxChars = 0, [int] $RecentMaxChars = 0,
        [int] $CurrentMaxLines = 0, [int] $PathMax = 40, [int] $RunMax = 5,
        [int] $QueueMax = 40, [int] $MailMax = 20)
    $request = $null
    if ([string]::IsNullOrEmpty($OriginalRequest)) { $request = Get-OrchHandoffOriginalRequest $Row $null }
    else { $request = Get-OrchHandoffOriginalRequest $Row $OriginalRequest }
    $identity = Format-OrchHandoffIdentity $Row
    $original = Format-OrchHandoffOriginalRequest $request $RequestReference $RequestSha256 $RequestBytes $RequestSource $RequestCapture $RequestSelection -UseReference:$UseRequestReference
    $goal = Remove-OrchHarnessWrapper ([string]$Row.firstUser)
    if ([string]::IsNullOrWhiteSpace($goal)) { $goal = '(no user message in transcript)' }
    if ($goal.Length -gt 1500) {
        $goal = $goal.Substring(0, 1500) + "`r`n...(derived Goal cut at 1500 chars; the Original request is authoritative)"
    }
    $goalBody = '- derived, cleaned, non-authoritative:' + "`r`n" + $goal

    $scopeLines = New-Object 'System.Collections.Generic.List[string]'
    $scope = (Get-OrchHandoffRecordedValue $Row @('scope', 'declaredScope')).Trim()
    if ([string]::IsNullOrWhiteSpace($scope)) { $scope = '(not recorded; governed by the Original request and Rules)' }
    $scopeLines.Add('- declared scope: ' + (Get-OrchHandoffBounded $scope 2048))
    $scopeLines.Add('- worktree: ' + [string]$Row.worktree)
    $scopeLines.Add('- write boundary: only the declared lab/outdir; do not widen scope')
    $scopeLines.Add('- gate authority: canonical orch user.say events only; raw transcript, agent briefs, reports and this handoff are reference, not consent')
    $scopeLines.Add('- AGENTS.md: must read the repo-root AGENTS.md before action')
    $scopeLines.Add('- approval note: no new approval is created for reversible tasks; existing user-gated steps keep their hard gates')

    $progress = Format-OrchHandoffProgress $Row $ReportText $ReportMaxChars

    $currentParts = New-Object 'System.Collections.Generic.List[string]'
    $currentStatus = [string]$Row.status
    if ([string]::IsNullOrWhiteSpace($currentStatus)) { $currentStatus = '(not recorded)' }
    $currentNeeds = [string]$Row.needsAction
    if ([string]::IsNullOrWhiteSpace($currentNeeds)) { $currentNeeds = '(none)' }
    $currentParts.Add('- status: ' + $currentStatus)
    $currentParts.Add('- needs action: ' + $currentNeeds)
    $currentParts.Add('### Chat notes (' + $(if ([string]::IsNullOrWhiteSpace($NotesPath)) { 'none' } else { $NotesPath }) + ')')
    if ([string]::IsNullOrWhiteSpace($NotesText)) {
        $currentParts.Add('(none)')
    } elseif ($NotesMaxBytes -gt 0 -and $NotesText.Length -gt $NotesMaxBytes) {
        $currentParts.Add((Get-OrchHandoffBounded ([string]$NotesText) $NotesMaxBytes))
        $currentParts.Add('(notes excerpt bounded; source path above is authoritative)')
    } elseif ($NotesMaxBytes -eq 0) {
        $currentParts.Add('(notes omitted from this bounded handoff; source path above is authoritative)')
    } else {
        $currentParts.Add([string]$NotesText)
    }
    $currentParts.Add('### GrandPlan CURRENT.md / STATE.md lines')
    $current = @($CurrentLines)
    if ($CurrentMaxLines -gt 0) { $current = @($current | Select-Object -First $CurrentMaxLines) }
    if ($CurrentMaxLines -lt 0) { $currentParts.Add('(omitted from this bounded handoff)') }
    elseif (@($current).Count -eq 0) { $currentParts.Add('(none)') }
    else { $currentParts.Add((@($current) -join "`r`n")) }

    $pathHay = [string]$NotesText
    foreach ($m in @($Messages | Select-Object -Last 20)) { $pathHay += "`n" + [string]$m.text }
    $pathText = ''
    if ($PathMax -gt 0) {
        foreach ($p in @(Get-OrchChatPaths $pathHay | Select-Object -First $PathMax)) { $pathText += '- ' + $p + "`r`n" }
    }
    if ([string]::IsNullOrWhiteSpace($pathText)) { $pathText = '(omitted or none)' }

    $runText = ''
    foreach ($run in @($Runs | Select-Object -First $(if ($RunMax -gt 0) { $RunMax } else { 0 }))) {
        $runText += '- ' + $run.Path + ' | start: ' + $run.Start + ' | task: ' + $run.TaskFile + ' | result: ' + $run.Result + "`r`n"
    }
    if ([string]::IsNullOrWhiteSpace($runText)) { $runText = '(none)' }

    $queue = @($Orch.Queue)
    if ($QueueMax -gt 0 -and $queue.Count -gt $QueueMax) { $queue = @($queue | Select-Object -First $QueueMax) }
    $queueText = ''
    if ($QueueMax -lt 0) { $queueText = '(queue omitted to keep handoff bounded)' }
    else { foreach ($b in @($queue)) { $queueText += '- ' + [string]$b.id + ' state=' + [string]$b.state + ' owner=' + [string]$b.owner + ' kind=' + [string]$b.kind + ' booking=' + [string]$b.booking + "`r`n" } }
    if ([string]::IsNullOrWhiteSpace($queueText)) { $queueText = '(none)' }
    $decisionText = ''
    if ($QueueMax -lt 0) { $decisionText = '(decisions omitted to keep handoff bounded)' }
    else { foreach ($d in @($Orch.Decisions | Select-Object -First $QueueMax)) {
        $decisionText += '- ' + [string]$d.id + ': ' + [string]$d.question + "`r`n"
    } }
    if ([string]::IsNullOrWhiteSpace($decisionText)) { $decisionText = '(none)' }
    $mailText = ''
    foreach ($m in @($Orch.Mail | Select-Object -First $MailMax)) {
        $mailText += '- ' + [string]$m.from + ' ' + [string]$m.utc + ': ' + [string]$m.text + "`r`n"
    }
    if ([string]::IsNullOrWhiteSpace($mailText)) { $mailText = '(none)' }

    $questions = @(Get-OrchChatQuestionLines $Messages 5)
    $questionText = '- needs action: ' + $(if ([string]::IsNullOrWhiteSpace([string]$Row.needsAction)) { '(none)' } else { [string]$Row.needsAction }) + "`r`n"
    if ($questions.Count -eq 0) { $questionText += '(none)' } else { $questionText += (@($questions | ForEach-Object { '- ' + $_ }) -join "`r`n") }

    $recent = ''
    $recentMessages = @($Messages | Select-Object -Last $RecentCount)
    foreach ($m in $recentMessages) {
        $text = Remove-OrchHarnessWrapper ([string]$m.text)
        if ($RecentMaxChars -gt 0) { $text = Get-OrchHandoffBounded $text $RecentMaxChars }
        elseif ($text.Length -gt 1200) { $text = $text.Substring(0, 1200) + '...' }
        $recent += '### ' + [string]$m.timestamp + ' ' + [string]$m.id + "`r`n" + $text + "`r`n`r`n"
    }
    if ([string]::IsNullOrWhiteSpace($recent)) { $recent = '(none)' }

    $rulesBody = ''
    if ($UseRulesReference -and -not [string]::IsNullOrWhiteSpace($RulesReference)) {
        $rulesBytes = Get-OrchHandoffUtf8Bytes ([string]$Rules)
        $rulesBody = '- text: omitted from this bounded handoff; read the exact UTF-8 rules snapshot before action' + "`r`n" +
            '- snapshot: ' + $RulesReference + "`r`n" +
            '- sha256: ' + (Get-OrchHandoffSha256 $rulesBytes) + "`r`n" +
            '- utf8 bytes: ' + [string]$rulesBytes.Length
    } else {
        $rulesBody = [string]$Rules
    }

    return [ordered]@{
        Identity = $identity
        'Original request' = $original
        Goal = $goalBody
        'Scope and gates' = ($scopeLines -join "`r`n")
        'Progress and evidence' = $progress
        'Current state' = ($currentParts -join "`r`n")
        'Labs and paths' = $pathText.TrimEnd()
        'Last bridge runs' = $runText.TrimEnd()
        'Booked or waiting in orch' = ('### Queue' + "`r`n" + $queueText + "`r`n" + '### Open decisions' + "`r`n" + $decisionText + "`r`n" + '### Mailbox' + "`r`n" + $mailText).TrimEnd()
        'Open questions' = $questionText.TrimEnd()
        'Recent transcript' = $recent.TrimEnd()
        Rules = $rulesBody
    }
}

function Join-OrchChatHandoffSections {
    param($Sections)
    $parts = @()
    foreach ($key in @($Sections.Keys)) { $parts += ('## ' + [string]$key + "`r`n" + [string]$Sections[$key]) }
    return (($parts -join "`r`n`r`n") + "`r`n")
}

function New-OrchChatHandoffText {
    param($Row, [string] $NotesText, [string] $NotesPath, $CurrentLines, $Runs, $Orch, $Messages, [string] $Rules,
        [string] $OriginalRequestText, [string] $RequestReference, [string] $RequestSha256 = '', [long] $RequestBytes = 0,
        [string] $RequestSource = '', [string] $RequestCapture = '', [string] $RequestSelection = '', [string] $RulesReference = '')
    $request = Get-OrchHandoffOriginalRequest $Row $OriginalRequestText
    $recent = 8
    $report = [string]$Row.lastTurnReport
    $reportMax = 0
    $notesMax = 6144
    $recentMax = 0
    $currentMax = 0
    $pathMax = 40
    $runMax = 5
    $queueMax = 40
    $mailMax = 20
    $useRequestRef = (-not [string]::IsNullOrWhiteSpace($RequestReference) -and $request.Bytes -gt ($script:OrchChatHandoffMaxBytes - 2048))
    $useRulesRef = $false
    $sections = $null
    $text = ''
    $stage = 0
    for ($try = 0; $try -lt 64; $try++) {
        $sections = New-OrchChatHandoffSections $Row $NotesText $NotesPath $CurrentLines $Runs $Orch $Messages $recent `
            $report $Rules $OriginalRequestText $RequestReference $RequestSha256 $RequestBytes $RequestSource $RequestCapture $RequestSelection $RulesReference `
            -UseRequestReference:$useRequestRef -UseRulesReference:$useRulesRef -NotesMaxBytes:$notesMax -ReportMaxChars:$reportMax `
            -RecentMaxChars:$recentMax -CurrentMaxLines:$currentMax -PathMax:$pathMax -RunMax:$runMax -QueueMax:$queueMax -MailMax:$mailMax
        $text = Join-OrchChatHandoffSections $sections
        if ([Text.Encoding]::UTF8.GetByteCount($text) -le $script:OrchChatHandoffMaxBytes) { return $text }
        # Redundant excerpts go first; the contract sections are kept until last.
        if ($stage -ge 10) { break }
        switch ($stage) {
            0 { if ($recent -gt 0) { $recent-- } else { $stage = 1 } }
            1 {
                if ($reportMax -eq 0) { $reportMax = 4096 }
                elseif ($reportMax -gt 256) { $reportMax = [int]($reportMax / 2) }
                else { $reportMax = -1; $stage = 2 }
            }
            2 {
                if ($notesMax -gt 512) { $notesMax = [int]($notesMax / 2) }
                else { $notesMax = 0; $stage = 3 }
            }
            3 {
                if ($currentMax -eq 0) { $currentMax = 20 }
                else { $currentMax = -1; $stage = 4 }
            }
            4 {
                if ($pathMax -gt 5) { $pathMax = 5 }
                else { $pathMax = 0; $stage = 5 }
            }
            5 { $runMax = 0; $stage = 6 }
            6 { $queueMax = -1; $mailMax = 0; $stage = 7 }
            7 {
                if ($recentMax -eq 0) { $recentMax = 400 }
                else { $recentMax = 0; $stage = 8 }
            }
            8 {
                if (-not $useRequestRef -and -not [string]::IsNullOrWhiteSpace($RequestReference)) { $useRequestRef = $true }
                else { $stage = 9 }
            }
            9 {
                if (-not $useRulesRef -and -not [string]::IsNullOrWhiteSpace($RulesReference)) { $useRulesRef = $true }
                else { $stage = 10 }
            }
        }
    }
    $message = 'handoff: required content exceeds the ' + [string]$script:OrchChatHandoffMaxBytes +
        '-byte limit and no persistent snapshot reference is available; refusing to replace required sections with placeholders'
    if (Test-Path function:Throw-Orch) { Throw-Orch 4 $message }
    throw (New-Object System.Exception($message))
}
