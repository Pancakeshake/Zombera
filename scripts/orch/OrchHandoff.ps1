if (-not (Test-Path function:Get-OrchWorktreesRootPath) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchHandoff.ps1 - write a chat's context to a file a DeepSeek run can pick up.
# Read-only against Claude/transcript/GrandPlan/bridge sources; writes only -OutDir.
# Windows PowerShell 5.1 only. No AI call.

if (-not (Test-Path function:Get-OrchChatRows)) { . (Join-Path $PSScriptRoot 'OrchChats.ps1') }
if (-not (Test-Path function:Read-OrchStore)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Get-OrchMailFolderItems)) { . (Join-Path $PSScriptRoot 'OrchMailbox.ps1') }
if (-not (Test-Path function:New-OrchChatHandoffSections)) { . (Join-Path $PSScriptRoot 'OrchHandoffText.ps1') }
if (-not (Test-Path function:Write-OrchHandoffSnapshot)) { . (Join-Path $PSScriptRoot 'OrchHandoffStore.ps1') }

$script:OrchChatHandoffMaxBytes = 16384
$script:OrchChatBridgeRunCache = $null
$script:OrchChatBridgeRunCacheRoot = ''

function Get-OrchChatPaths {
    param([string] $Text)
    $out = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    $pattern = 'A:\\(?:ZomberaTemp|Zombera)(?:\\[^\s"''<>|]+)+'
    foreach ($m in [regex]::Matches([string]$Text, $pattern)) {
        $p = ([string]$m.Value).TrimEnd([char[]]@('\', '.', ',', ';', ':', ')', ']', '}'))
        if ([string]::IsNullOrWhiteSpace($p)) { continue }
        $key = $p.ToLowerInvariant()
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $out.Add($p)
    }
    return @($out.ToArray())
}

function Get-OrchChatPhrases {
    param([string] $Title)
    $words = @(Get-OrchChatWords $Title)
    $phrases = New-Object 'System.Collections.Generic.List[string]'
    if (-not [string]::IsNullOrWhiteSpace($Title)) { $phrases.Add($Title.Trim()) }
    $max = [Math]::Min(6, $words.Count)
    for ($len = 2; $len -le $max; $len++) {
        for ($i = 0; $i -le ($words.Count - $len); $i++) {
            $phrases.Add((@($words[$i..($i + $len - 1)]) -join ' '))
        }
    }
    return @($phrases.ToArray() | Select-Object -Unique)
}

function Get-OrchChatCurrentLines {
    param([string] $BridgeRoot, [string] $Title)
    $phrases = @(Get-OrchChatPhrases $Title)
    $lines = @()
    foreach ($name in @('CURRENT.md', 'STATE.md')) {
        $path = Join-Path $BridgeRoot $name
        if (-not [IO.File]::Exists($path)) { continue }
        foreach ($line in @([IO.File]::ReadLines($path, [Text.Encoding]::UTF8))) {
            $text = [string]$line
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            foreach ($phrase in $phrases) {
                if (-not [string]::IsNullOrWhiteSpace($phrase) -and $text.IndexOf($phrase, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                    $lines += ($name + ': ' + $text.Trim())
                    break
                }
            }
        }
    }
    return @($lines)
}

function Get-OrchChatNotes {
    param([string] $NotesRoot)
    $notes = @()
    if ([string]::IsNullOrWhiteSpace($NotesRoot) -or -not [IO.Directory]::Exists($NotesRoot)) { return @() }
    foreach ($file in @(Get-ChildItem -LiteralPath $NotesRoot -Recurse -File -Filter '*.md' -ErrorAction SilentlyContinue)) {
        $text = ''
        try { $text = [IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8) } catch { continue }
        $notes += [pscustomobject]@{
            Path = $file.FullName; Stem = [IO.Path]::GetFileNameWithoutExtension($file.Name)
            Words = @(Get-OrchChatWords ([IO.Path]::GetFileNameWithoutExtension($file.Name))); Text = $text
        }
    }
    return @($notes | Sort-Object Path)
}

function Read-OrchChatMapFile {
    param([string] $MapFile)
    $map = @{}
    if ([string]::IsNullOrWhiteSpace($MapFile) -or -not [IO.File]::Exists($MapFile)) { return $map }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($MapFile, [Text.Encoding]::UTF8)) -ErrorAction Stop
        foreach ($p in @($obj.PSObject.Properties)) { $map[[string]$p.Name] = [string]$p.Value }
    } catch { }
    return $map
}

function Get-OrchChatNoteMap {
    param($Rows, $Notes, [string] $MapFile)
    $forced = Read-OrchChatMapFile $MapFile
    $byChat = @{}
    $byPath = @{}
    $chatByName = @{}
    foreach ($r in @($Rows)) { $chatByName[[string]$r.name] = $r }
    foreach ($note in @($Notes)) {
        $chosen = $null; $chosenScore = 0
        if ($forced.ContainsKey([string]$note.Stem)) {
            $target = [string]$forced[[string]$note.Stem]
            if ($chatByName.ContainsKey($target)) { $chosen = $chatByName[$target]; $chosenScore = 999 }
        } else {
            $best = 0; $bestRows = @()
            foreach ($r in @($Rows)) {
                $titleWords = @(Get-OrchChatWords ([string]$r.title))
                $score = 0
                foreach ($w in @($note.Words)) { if ($titleWords -contains $w) { $score++ } }
                if ($score -gt $best) { $best = $score; $bestRows = @($r) }
                elseif ($score -eq $best -and $score -gt 0) { $bestRows += $r }
            }
            if ($best -gt 0 -and @($bestRows).Count -eq 1) { $chosen = $bestRows[0]; $chosenScore = $best }
        }
        if ($null -eq $chosen) { continue }
        $byPath[[string]$note.Path] = $chosen.name
        $key = ([string]$chosen.name).ToLowerInvariant()
        if (-not $byChat.ContainsKey($key) -or $chosenScore -gt [int]$byChat[$key].Score) {
            $byChat[$key] = [pscustomobject]@{ Note = $note; Score = $chosenScore }
        }
    }
    return [pscustomobject]@{ ByChat = $byChat; ByPath = $byPath }
}

function Get-OrchChatBridgeRoots {
    param([string] $BridgeRoot)
    $roots = New-Object 'System.Collections.Generic.List[string]'
    $roots.Add($BridgeRoot)
    if ($BridgeRoot -eq $script:OrchChatDefaultBridgeRoot) {
        foreach ($base in @((Get-OrchWorktreesRootPath), 'A:\ZomberaTemp')) {
            if (-not [IO.Directory]::Exists($base)) { continue }
            foreach ($d in @(Get-ChildItem -LiteralPath $base -Directory -ErrorAction SilentlyContinue)) {
                $p = Join-Path $d.FullName 'artifacts\agent-bridge'
                if ([IO.Directory]::Exists($p)) { $roots.Add($p) }
            }
        }
    }
    return @($roots.ToArray() | Select-Object -Unique)
}

function Get-OrchChatBridgeRuns {
    param([string] $BridgeRoot)
    $BridgeRoot = Get-OrchChatFullPath $BridgeRoot
    if ($null -ne $script:OrchChatBridgeRunCache -and $script:OrchChatBridgeRunCacheRoot -eq $BridgeRoot) { return @($script:OrchChatBridgeRunCache) }
    $runs = @()
    $dirs = @()
    foreach ($base in @(Get-OrchChatBridgeRoots $BridgeRoot)) {
        foreach ($root in @($base, (Join-Path $base 'runs'))) {
            if (-not [IO.Directory]::Exists($root)) { continue }
            foreach ($d in @(Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue)) {
                if ($d.Name -match '^\d{8}-\d{6}-\d+$') { $dirs += $d.FullName }
            }
        }
    }
    foreach ($dir in @($dirs | Select-Object -Unique)) {
        $task = ''; $summary = ''; $final = ''
        $taskPath = Join-Path $dir 'task.txt'
        $summaryPath = Join-Path $dir 'summary.txt'
        $finalPath = Join-Path $dir 'final.txt'
        try { if ([IO.File]::Exists($taskPath)) { $task = [IO.File]::ReadAllText($taskPath, [Text.Encoding]::UTF8) } } catch { }
        try { if ([IO.File]::Exists($summaryPath)) { $summary = [IO.File]::ReadAllText($summaryPath, [Text.Encoding]::UTF8) } } catch { }
        try { if ([IO.File]::Exists($finalPath)) { $final = [IO.File]::ReadAllText($finalPath, [Text.Encoding]::UTF8) } } catch { }
        $all = $task + "`n" + $summary
        $lab = ''
        $paths = @(Get-OrchChatPaths $all)
        foreach ($p in @($paths | Where-Object { $_ -like 'A:\ZomberaTemp\*' } | Sort-Object Length)) { $lab = $p; break }
        $taskFile = ''
        foreach ($p in @($paths | Where-Object { $_ -like ((Get-OrchLiveRepoRoot) + '\*.md') })) { $taskFile = $p; break }
        $workdir = ''
        if ($summary -match '(?m)^workdir:\s*(.+)$') { $workdir = ([string]$Matches[1]).Trim() }
        $exit = ''
        if ($summary -match '(?m)^exit:\s*(-?\d+)') { $exit = [string]$Matches[1] }
        $result = 'no result recorded'
        if (-not [string]::IsNullOrWhiteSpace($exit)) { $result = 'exit ' + $exit }
        elseif (-not [string]::IsNullOrWhiteSpace($final)) { $result = (($final -split "`r?`n")[0]).Trim(); if ($result.Length -gt 180) { $result = $result.Substring(0, 180) } }
        $start = ''
        if ($dir -match '(\d{8})-(\d{6})-') {
            try { $start = [DateTime]::ParseExact($Matches[1] + $Matches[2], 'yyyyMMddHHmmss', [Globalization.CultureInfo]::InvariantCulture).ToString('yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture) } catch { }
        }
        $runs += [pscustomobject]@{
            Name = [IO.Path]::GetFileName($dir); Path = $dir; Start = $start; Lab = $lab; TaskFile = $taskFile
            WorkDir = $workdir; Result = $result; Text = $all
        }
    }
    $script:OrchChatBridgeRunCache = @($runs | Sort-Object Name -Descending)
    $script:OrchChatBridgeRunCacheRoot = $BridgeRoot
    return @($script:OrchChatBridgeRunCache)
}

function Get-OrchChatAttributedRuns {
    param($Runs, [string] $NotesText, $Messages, [int] $Max = 5)
    $hay = [string]$NotesText
    foreach ($m in @($Messages | Select-Object -Last 20)) { $hay += "`n" + [string]$m.text }
    $hits = @()
    foreach ($run in @($Runs)) {
        $match = $false
        foreach ($needle in @($run.Lab, $run.TaskFile)) {
            $n = ([string]$needle).TrimEnd('\')
            if ([string]::IsNullOrWhiteSpace($n)) { continue }
            if ($hay.IndexOf($n, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $match = $true; break }
        }
        if ($match) { $hits += $run }
    }
    return @($hits | Sort-Object Name -Descending | Select-Object -First $Max)
}

function Get-OrchChatOrchMatches {
    param([string] $StateRoot, $Row)
    $result = [pscustomobject]@{ Queue = @(); Decisions = @(); Mail = @() }
    $store = Read-OrchStore $StateRoot
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    $title = [string]$Row.title; $name = [string]$Row.name
    foreach ($b in @($state.bookings)) {
        $owner = [string]$b.owner
        if (($title -and $owner.IndexOf($title, [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
            ($name.Length -ge 4 -and $owner.IndexOf($name, [StringComparison]::OrdinalIgnoreCase) -ge 0)) { $result.Queue += $b }
    }
    foreach ($d in @($state.decisions | Where-Object { [string]$_.state -eq 'open' })) {
        $q = [string]$d.question
        if (($title -and $q.IndexOf($title, [StringComparison]::OrdinalIgnoreCase) -ge 0) -or
            ($name.Length -ge 4 -and $q.IndexOf($name, [StringComparison]::OrdinalIgnoreCase) -ge 0)) { $result.Decisions += $d }
    }
    if ($name -match '^[a-z0-9-]{1,40}$') {
        foreach ($item in @(Get-OrchMailFolderItems $StateRoot $name 'inbox')) { $result.Mail += $item.Message }
    }
    return $result
}

function Get-OrchChatTranscriptCacheRecord {
    param([string] $StateRoot, [string] $Path)
    $empty = [ordered]@{ firstUser = ''; messages = @() }
    if ([string]::IsNullOrWhiteSpace($Path)) { return $empty }
    $cachePath = Join-Path (Join-Path $StateRoot 'usage') 'chats-cache.json'
    if (-not [IO.File]::Exists($cachePath)) { return $empty }
    try {
        $cache = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($cachePath, [Text.Encoding]::UTF8)) -ErrorAction Stop
        $node = $cache.transcripts.PSObject.Properties[$Path]
        if ($null -eq $node) { return $empty }
        return [ordered]@{ firstUser = [string]$node.Value.firstUser; messages = @($node.Value.messages) }
    } catch { return $empty }
}

function Get-OrchChatQuestionLines {
    param($Messages, [int] $Take = 5)
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    foreach ($m in @($Messages | Select-Object -Last $Take)) {
        foreach ($q in [regex]::Matches([string]$m.text, '(?m)([^?\r\n]{3,300}\?)')) {
            $text = ([string]$q.Groups[1].Value).Trim().TrimStart('-', '*', ' ')
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            $key = $text.ToLowerInvariant()
            if ($seen.ContainsKey($key)) { continue }
            $seen[$key] = $true
            $lines.Add($text + '?')
        }
    }
    return @($lines.ToArray() | Select-Object -First 20)
}

function Write-OrchChatHandoffFiles {
    param([string] $StateRoot, [string] $OutDir, [string] $NotesRoot, [string] $MapFile, [string] $BridgeRoot,
        [string] $Chat, [switch] $All)
    $rows = @(Get-OrchChatRows -StateRoot $StateRoot -NoWriteCache)
    if ($rows.Count -eq 0) { Throw-Orch 2 'handoff: no chats found' }
    if (-not $All) {
        $row = Get-OrchChatRowByName $rows $Chat
        if ($null -eq $row) { Throw-Orch 2 "handoff: no chat named '$Chat'" }
        $selected = @($row)
    } else { $selected = @($rows) }
    if ([string]::IsNullOrWhiteSpace($OutDir)) { Throw-Orch 3 'handoff: -OutDir is required' }
    $OutDir = Resolve-OrchHandoffOutDir $OutDir
    if ([string]::IsNullOrWhiteSpace($NotesRoot)) { $NotesRoot = Get-OrchChatTestRoot $StateRoot 'ORCH_TEST_CHATS_NOTES_ROOT' $script:OrchChatDefaultNotesRoot }
    if ([string]::IsNullOrWhiteSpace($BridgeRoot)) { $BridgeRoot = Get-OrchChatTestRoot $StateRoot 'ORCH_TEST_CHATS_BRIDGE_ROOT' $script:OrchChatDefaultBridgeRoot }
    if (-not [string]::IsNullOrWhiteSpace($MapFile)) { $MapFile = Get-OrchChatFullPath $MapFile }
    $notes = @(Get-OrchChatNotes $NotesRoot)
    $noteMap = Get-OrchChatNoteMap $rows $notes $MapFile
    $runs = @(Get-OrchChatBridgeRuns $BridgeRoot)
    $rulesPath = Join-Path (Join-Path $PSScriptRoot 'handoff') 'RULES.md'
    $rules = $null
    if ([IO.File]::Exists($rulesPath)) { $rules = [IO.File]::ReadAllText($rulesPath, [Text.Encoding]::UTF8) }
    if ($null -eq $rules) { $rules = '(RULES.md missing)' }
    $rulesSnapshot = Write-OrchHandoffSnapshot -OutDir $OutDir -Kind 'rules' -Text $rules
    $written = @(); $indexLines = @(); $snapshots = @()
    foreach ($row in @($selected)) {
        $name = [string]$row.name
        if ($name -notmatch '^[a-z0-9][a-z0-9._-]{0,79}$') { Throw-Orch 2 "handoff: refusing unsafe chat filename '$name'" }
        $note = $null
        $key = $name.ToLowerInvariant()
        if ($noteMap.ByChat.ContainsKey($key)) { $note = $noteMap.ByChat[$key].Note }
        $notesText = ''
        if ($null -ne $note) { $notesText = [string]$note.Text }
        $cache = Get-OrchChatTranscriptCacheRecord $StateRoot ([string]$row.transcriptPath)
        $messages = @($cache.messages)
        $currentLines = @(Get-OrchChatCurrentLines $BridgeRoot ([string]$row.title))
        $attributed = @(Get-OrchChatAttributedRuns $runs $notesText $messages 5)
        $orch = Get-OrchChatOrchMatches $StateRoot $row
        $original = Get-OrchHandoffOriginalRequest $row $null
        $requestSnapshot = Write-OrchHandoffSnapshot -OutDir $OutDir -Kind 'request' -Text $original.Text
        $snapshots += $requestSnapshot; $snapshots += $rulesSnapshot
        $text = New-OrchChatHandoffText $row $notesText $(if ($null -ne $note) { $note.Path } else { '' }) $currentLines $attributed $orch $messages $rules `
            -OriginalRequestText $original.Text -RequestReference $requestSnapshot.Path -RequestSha256 $requestSnapshot.Sha256 `
            -RequestBytes $requestSnapshot.Bytes -RequestSource $original.Source -RequestCapture $original.Capture -RequestSelection $original.Selection -RulesReference $rulesSnapshot.Path
        $path = Join-Path $OutDir ($name + '.md')
        if (-not (Test-OrchHandoffUnderRoot $OutDir $path)) { Throw-Orch 4 'handoff: chat file path escaped OutDir' }
        Write-OrchTextAtomic -Path $path -Text $text
        $written += $path
        $noteName = 'none'
        if ($null -ne $note) { $noteName = $note.Stem }
        $runNames = 'none'
        if (@($attributed).Count -gt 0) { $runNames = (@($attributed | ForEach-Object { $_.Name }) -join ',') }
        $status = (([string]$row.status) -replace "`r?`n", ' ').Trim()
        $indexLines += ($name + ' | ' + [string]$row.state + ' | ' + $status + ' | notes: ' + $noteName + ' | runs: ' + $runNames)
    }
    $indexPath = ''
    if ($All) {
        $indexPath = Join-Path $OutDir 'INDEX.md'
        $header = '# Chat handoff index' + "`r`n`r`n"
        Write-OrchTextAtomic -Path $indexPath -Text ($header + ($indexLines -join "`r`n") + "`r`n")
    }
    return [pscustomobject]@{ Written = @($written); Index = $indexPath; Lines = @($indexLines); Snapshots = @($snapshots) }
}

function Get-OrchChatBriefLab {
    param([string] $HandoffText, $Row)
    # Labs and paths is authoritative; snapshot files are provenance, not a lab.
    $labsText = [string]$HandoffText
    $m = [regex]::Match([string]$HandoffText, '(?ms)^## Labs and paths\r?\n(.*?)(?=^## |\z)')
    if ($m.Success) { $labsText = [string]$m.Groups[1].Value }
    $paths = @(Get-OrchChatPaths $labsText)
    foreach ($p in @($paths | Where-Object { $_ -like 'A:\ZomberaTemp\*' -and $_ -notmatch '(?i)\\snapshots\\' })) { return $p }
    foreach ($p in @($paths | Where-Object { $_ -like ((Get-OrchLiveRepoRoot) + '\*') -and $_ -notmatch '(?i)\\snapshots\\' })) { return $p }
    if (-not [string]::IsNullOrWhiteSpace([string]$Row.cwd)) { return [string]$Row.cwd }
    return '(no lab path in handoff)'
}

function Write-OrchChatBrief {
    param([string] $StateRoot, [string] $Chat, [string] $OutFile, [string] $HandoffRoot)
    if ([string]::IsNullOrWhiteSpace($OutFile)) { Throw-Orch 3 'handoff brief: -OutFile is required' }
    if ([string]::IsNullOrWhiteSpace($HandoffRoot)) { $HandoffRoot = Join-Path $StateRoot 'handoff' }
    $HandoffRoot = Get-OrchChatFullPath $HandoffRoot
    $rows = @(Get-OrchChatRows -StateRoot $StateRoot -NoWriteCache)
    $row = Get-OrchChatRowByName $rows $Chat
    if ($null -eq $row) { Throw-Orch 2 "handoff brief: no chat named '$Chat'" }
    $handoff = Join-Path $HandoffRoot ([string]$row.name + '.md')
    if (-not [IO.File]::Exists($handoff)) { Throw-Orch 2 "handoff brief: write the handoff first: $handoff" }
    $handoffText = [IO.File]::ReadAllText($handoff, [Text.Encoding]::UTF8)
    $statusFile = Join-Path $HandoffRoot ([string]$row.name + '.status.md')
    $templatePath = Join-Path (Join-Path $PSScriptRoot 'handoff') 'CHAT-CARRIER.template.md'
    if (-not [IO.File]::Exists($templatePath)) { Throw-Orch 2 "handoff brief: template missing: $templatePath" }
    $text = [IO.File]::ReadAllText($templatePath, [Text.Encoding]::UTF8)
    $lab = Get-OrchChatBriefLab $handoffText $row
    $text = $text.Replace('{{NAME}}', [string]$row.name).Replace('{{TITLE}}', [string]$row.title)
    $text = $text.Replace('{{HANDOFF}}', $handoff).Replace('{{STATUS_FILE}}', $statusFile)
    $text = $text.Replace('{{LAB}}', $lab).Replace('{{STATE_ROOT}}', $StateRoot)
    if ($text.Contains('{{')) { Throw-Orch 2 'handoff brief: an unfilled placeholder remains' }
    $OutFile = Get-OrchChatFullPath $OutFile
    $dir = [IO.Path]::GetDirectoryName($OutFile)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Write-OrchTextAtomic -Path $OutFile -Text $text
    return [pscustomobject]@{ Path = $OutFile; Handoff = $handoff; StatusFile = $statusFile; Lab = $lab }
}

function Invoke-OrchHandoffCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    if ($Verb -eq 'brief') {
        $chat = Require-OrchOpt $parsed 'chat'
        $outFile = Require-OrchOpt $parsed 'outfile'
        $handoffRoot = Get-OrchOpt $parsed 'handoffroot'
        $r = Write-OrchChatBrief $Root $chat $outFile $handoffRoot
        return (New-OrchOutput ("handoff brief $($r.Path)") ([ordered]@{ path = $r.Path; handoff = $r.Handoff; statusFile = $r.StatusFile; lab = $r.Lab }))
    }
    $all = ((Get-OrchOpt $parsed 'all') -eq 'true')
    $chat = Get-OrchOpt $parsed 'chat'
    if (-not $all -and [string]::IsNullOrWhiteSpace($chat)) { Throw-Orch 3 'handoff: -Chat or -All is required' }
    $outDir = Require-OrchOpt $parsed 'outdir'
    $notes = Get-OrchOpt $parsed 'notesroot'
    $map = Get-OrchOpt $parsed 'mapfile'
    $bridge = Get-OrchOpt $parsed 'bridgeroot'
    $r = Write-OrchChatHandoffFiles $Root $outDir $notes $map $bridge $chat -All:$all
    $lines = @("handoff files: $($r.Written.Count) -> $outDir")
    if (-not [string]::IsNullOrWhiteSpace($r.Index)) { $lines += "index: $($r.Index)" }
    $snapshots = @($r.Snapshots | ForEach-Object { [string]$_.Path } | Select-Object -Unique)
    return (New-OrchOutput $lines ([ordered]@{ written = @($r.Written); index = $r.Index; lines = @($r.Lines); snapshots = @($snapshots) }))
}
