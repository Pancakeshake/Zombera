# Start-RemoteAgentReporter.ps1 - Lightweight background reporter for secondary Zombera PCs.
# Detects local Claude Desktop, Claude Code, Antigravity, and Codex/DeepSeek chats and pushes
# their live Lead -> Sub-Chat -> Subagent pyramid hierarchy to the Host Grand Orchestrator Hub.
# Pure Windows PowerShell 5.1+ (zero external tools required).
[CmdletBinding()]
param(
    [string]$HubUrl = '',
    [string]$Owner = '',
    [string]$Passcode = '',
    [int]$IntervalSeconds = 5,
    [switch]$AllProjects,
    [switch]$SaveConfig,
    [switch]$Once
)

$ErrorActionPreference = 'Stop'
$cfgDir = Join-Path $env:LOCALAPPDATA 'ZomberaOrchReporter'
$cfgPath = Join-Path $cfgDir 'config.json'

function Load-SavedConfig {
    if (-not (Test-Path $cfgPath)) { return $null }
    try { return (Get-Content $cfgPath -Raw -Encoding UTF8 | ConvertFrom-Json) } catch { return $null }
}

function Save-ReporterConfig($url, $ownerName, $code) {
    New-Item -ItemType Directory -Path $cfgDir -Force | Out-Null
    $sec = ConvertTo-SecureString $code -AsPlainText -Force | ConvertFrom-SecureString
    $obj = [ordered]@{ hubUrl = $url; owner = $ownerName; passcodeProtected = $sec }
    Set-Content -Path $cfgPath -Value ($obj | ConvertTo-Json -Depth 4) -Encoding UTF8
}

$saved = Load-SavedConfig
if (-not $HubUrl) { $HubUrl = if ($saved -and $saved.hubUrl) { [string]$saved.hubUrl } else { 'http://192.168.50.12:8790' } }
$HubUrl = $HubUrl.TrimEnd('/')
if (-not $Owner) { $Owner = if ($saved -and $saved.owner) { [string]$saved.owner } else { $env:USERNAME } }
if (-not $Passcode -and $saved -and $saved.passcodeProtected) {
    try {
        $ss = ConvertTo-SecureString ([string]$saved.passcodeProtected)
        $Passcode = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($ss))
    } catch { $Passcode = '' }
}
if (-not $Passcode) {
    $Passcode = Read-Host "Enter Zombera Grand Orchestrator Studio Passcode ($HubUrl)"
}
if ($SaveConfig -and $Passcode) { Save-ReporterConfig $HubUrl $Owner $Passcode }

function Read-TailText([string]$Path, [int]$MaxBytes = 24576) {
    if (-not (Test-Path $Path)) { return '' }
    try {
        $fs = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
        try {
            $take = [Math]::Min($MaxBytes, $fs.Length)
            if ($take -le 0) { return '' }
            $fs.Seek(-$take, [System.IO.SeekOrigin]::End) | Out-Null
            $buf = New-Object byte[] $take
            $read = $fs.Read($buf, 0, $take)
            return [System.Text.Encoding]::UTF8.GetString($buf, 0, $read)
        } finally { $fs.Dispose() }
    } catch { return '' }
}

function Get-RecentJsonlState([string]$Path) {
    $res = [ordered]@{ text = ''; tool = ''; wrapped = $false }
    $tail = Read-TailText $Path 24576
    if (-not $tail) { return $res }
    $lines = $tail -split "`n"
    $start = [Math]::Max(0, $lines.Length - 30)
    for ($i = $start; $i -lt $lines.Length; $i++) {
        $ln = $lines[$i].Trim()
        if ($ln.Length -lt 10 -or $ln.IndexOf('"assistant"') -lt 0) { continue }
        try {
            $obj = $ln | ConvertFrom-Json
            if ($obj.type -ne 'assistant' -or -not $obj.message -or -not $obj.message.content) { continue }
            foreach ($c in $obj.message.content) {
                if ($c.type -eq 'text' -and $c.text) {
                    $t = ([string]$c.text -replace '\s+', ' ').Trim()
                    if ($t) { $res.text = if ($t.Length -gt 180) { $t.Substring(0, 177) + '...' } else { $t } }
                } elseif ($c.type -eq 'tool_use' -and $c.name) {
                    $nm = [string]$c.name
                    if ($nm -eq 'mcp__ccd_turn__wrap_up') { $res.wrapped = $true; $res.tool = 'wrap_up' }
                    elseif ($nm -notin @('mcp__ccd_turn__update_plan', 'TodoWrite')) {
                        $res.wrapped = $false
                        $det = ''
                        if ($c.input) {
                            foreach ($k in @('description', 'command', 'pattern', 'file_path', 'prompt')) {
                                if ($c.input.PSObject.Properties[$k] -and $c.input.$k) {
                                    $det = ([string]$c.input.$k -replace '\s+', ' ').Trim()
                                    if ($det.Length -gt 72) { $det = $det.Substring(0, 69) + '...' }
                                    break
                                }
                            }
                        }
                        $res.tool = if ($det) { "${nm}: ${det}" } else { $nm }
                    }
                }
            }
        } catch { }
    }
    return $res
}

function Find-ClaudeDesktopDir {
    $root = Join-Path $env:LOCALAPPDATA 'Claude-Data'
    if (-not (Test-Path $root)) { return $null }
    $best = $null; $bestTime = [DateTime]::MinValue
    foreach ($prof in (Get-ChildItem $root -Directory -Filter 'claude_*' -ErrorAction SilentlyContinue)) {
        $ccs = Join-Path $prof.FullName 'claude-code-sessions'
        if (-not (Test-Path $ccs)) { continue }
        foreach ($org in (Get-ChildItem $ccs -Directory -ErrorAction SilentlyContinue)) {
            foreach ($acct in (Get-ChildItem $org.FullName -Directory -ErrorAction SilentlyContinue)) {
                if ($acct.LastWriteTimeUtc -gt $bestTime -and (Get-ChildItem $acct.FullName -File -Filter 'local_*.json' -ErrorAction SilentlyContinue | Select-Object -First 1)) {
                    $bestTime = $acct.LastWriteTimeUtc; $best = $acct.FullName
                }
            }
        }
    }
    return $best
}

function Find-ClaudeProjectJsonl([string]$CliId) {
    if (-not $CliId) { return $null }
    $projRoot = Join-Path $env:USERPROFILE '.claude\projects'
    if (-not (Test-Path $projRoot)) { return $null }
    foreach ($d in (Get-ChildItem $projRoot -Directory -ErrorAction SilentlyContinue)) {
        $p = Join-Path $d.FullName ($CliId + '.jsonl')
        if (Test-Path $p) { return $p }
    }
    return $null
}

function Get-SubagentsForCli([string]$CliId, [DateTime]$NowUtc, [int]$MaxSubs = 3) {
    $list = @()
    $jsonl = Find-ClaudeProjectJsonl $CliId
    if (-not $jsonl) { return $list }
    $subDir = Join-Path (Split-Path $jsonl -Parent) (Join-Path $CliId 'subagents')
    if (-not (Test-Path $subDir)) { return $list }
    $metas = Get-ChildItem $subDir -File -Filter 'agent-*.meta.json' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First $MaxSubs
    foreach ($mf in $metas) {
        try {
            $m = Get-Content $mf.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
            $jp = $mf.FullName -replace '\.meta\.json$', '.jsonl'
            $refT = if (Test-Path $jp) { (Get-Item $jp).LastWriteTimeUtc } else { $mf.LastWriteTimeUtc }
            $age = [Math]::Max(0, [int][Math]::Round(($NowUtc - $refT).TotalSeconds))
            $fin = [bool]$m.finished
            $run = (-not $fin) -and ($age -le 1800)
            $st = if (Test-Path $jp) { Get-RecentJsonlState $jp } else { @{ text = ''; tool = '' } }
            $doing = if ($st.tool) { $st.tool } elseif ($st.text) { $st.text } else { '' }
            $list += [ordered]@{
                id = ($mf.Name -replace '\.meta\.json$', '')
                description = if ($m.description) { [string]$m.description } else { 'Subagent' }
                agentType = if ($m.agentType) { [string]$m.agentType } else { 'agent' }
                model = if ($m.model) { [string]$m.model } else { '' }
                finished = $fin; running = $run; ageSeconds = $age; doing = $doing
            }
        } catch { }
    }
    return $list
}

function Build-ClaudeNode($rec, $kidsMap, [DateTime]$NowUtc, [int]$Depth) {
    $subs = @(Get-SubagentsForCli $rec.cliId $NowUtc $(if ($Depth -eq 0) { 4 } else { 3 }))
    $jsonl = Find-ClaudeProjectJsonl $rec.cliId
    $liveRun = $false; $liveTool = ''; $liveText = ''
    if ($jsonl) {
        $jAge = [int][Math]::Round(($NowUtc - (Get-Item $jsonl).LastWriteTimeUtc).TotalSeconds)
        if ($jAge -le 1800) {
            $st = Get-RecentJsonlState $jsonl
            $liveTool = $st.tool; $liveText = $st.text
            $liveRun = (-not $st.wrapped) -and ($jAge -le 300)
        }
    }
    $run = $liveRun -or (@($subs | Where-Object { $_.running }).Count -gt 0)
    $cat = if ($rec.cat) { $rec.cat } elseif ($run) { 'in_progress' } else { 'idle' }
    $status = if ($run) { 'Running' } elseif ($cat -eq 'blocked') { 'Blocked' } elseif ($cat -eq 'review_ready') { 'Review ready' } elseif ($cat -eq 'completed') { 'Completed' } else { 'Idle' }
    $doing = if ($rec.detail) { $rec.detail } elseif ($liveTool) { $liveTool } elseif ($liveText) { $liveText } else { $status }
    $kids = @()
    if ($Depth -lt 2 -and $kidsMap.ContainsKey($rec.id)) {
        foreach ($kc in ($kidsMap[$rec.id] | Sort-Object actMs -Descending | Select-Object -First 20)) {
            $kids += Build-ClaudeNode $kc $kidsMap $NowUtc ($Depth + 1)
        }
    }
    return [ordered]@{
        sessionId = $rec.id; cliSessionId = $rec.cliId; title = $rec.title; parentId = $rec.parentId
        provider = 'claude'; statusCategory = $cat; status = $status; running = $run
        ageSeconds = $rec.ageSec; lastUtc = $rec.lastUtc; doing = $doing; needsAction = $rec.needs
        activeTool = $liveTool; checklist = @(); subagents = $subs; children = $kids
    }
}

function Collect-Snapshot {
    $now = [DateTime]::UtcNow
    $trees = @(); $sessions = @(); $detected = New-Object System.Collections.Generic.HashSet[string]

    # 1. Claude Desktop / Code sessions
    $deskDir = Find-ClaudeDesktopDir
    if ($deskDir) {
        $raw = @(); $byId = @{}
        foreach ($f in (Get-ChildItem $deskDir -File -Filter 'local_*.json' -ErrorAction SilentlyContinue)) {
            try {
                $j = Get-Content $f.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
                if ($j.isArchived -eq $true) { continue }
                $cwd = [string]$j.cwd
                if (-not $AllProjects -and $cwd -and ($cwd -notmatch 'Zombera')) { continue }
                $sid = [string]$j.sessionId
                if (-not $sid) { continue }
                $actMs = if ($j.lastActivityAt) { [long]$j.lastActivityAt } else { 0L }
                $dt = if ($actMs -gt 0) { [DateTimeOffset]::FromUnixTimeMilliseconds($actMs).UtcDateTime } else { $f.LastWriteTimeUtc }
                $ageSec = [Math]::Max(0, [int][Math]::Round(($now - $dt).TotalSeconds))
                $pts = $j.postTurnSummary
                $rec = [pscustomobject]@{
                    id = $sid; cliId = [string]$j.cliSessionId
                    title = if ($j.title) { [string]$j.title } else { "Claude $($sid.Substring(0, [Math]::Min(10, $sid.Length)))" }
                    parentId = if ($j.spawnedFrom -and $j.spawnedFrom.sessionId) { [string]$j.spawnedFrom.sessionId } else { '' }
                    detached = [bool]$j.lineageDetached; actMs = $actMs; ageSec = $ageSec
                    lastUtc = $dt.ToString('yyyy-MM-ddTHH:mm:ssZ')
                    cat = if ($pts) { [string]$pts.status_category } else { '' }
                    detail = if ($pts) { [string]$pts.status_detail } else { '' }
                    needs = if ($pts) { [string]$pts.needs_action } else { '' }
                }
                $raw += $rec; $byId[$sid] = $rec
            } catch { }
        }
        if ($raw.Count -gt 0) { $null = $detected.Add('Claude') }
        $kidsMap = @{}; $roots = @()
        foreach ($r in $raw) {
            if ($r.parentId -and (-not $r.detached) -and $byId.ContainsKey($r.parentId)) {
                if (-not $kidsMap.ContainsKey($r.parentId)) { $kidsMap[$r.parentId] = @() }
                $kidsMap[$r.parentId] += $r
            } else { $roots += $r }
        }
        $ordered = $roots | Sort-Object @{E={if($kidsMap.ContainsKey($_.id)){1}else{0}};Descending=$true}, @{E={$_.actMs};Descending=$true} |
            Where-Object { $kidsMap.ContainsKey($_.id) -or $_.ageSec -le 86400 } | Select-Object -First 8
        foreach ($rt in $ordered) { $trees += Build-ClaudeNode $rt $kidsMap $now 0 }
    }

    # 2. Antigravity recent conversations
    $agyRoot = Join-Path $env:USERPROFILE '.gemini\antigravity\brain'
    if (Test-Path $agyRoot) {
        $agyKids = @()
        $dirs = Get-ChildItem $agyRoot -Directory -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 6
        foreach ($d in $dirs) {
            $tPath = Join-Path $d.FullName '.system_generated\logs\transcript.jsonl'
            $refT = if (Test-Path $tPath) { (Get-Item $tPath).LastWriteTimeUtc } else { $d.LastWriteTimeUtc }
            $age = [Math]::Max(0, [int][Math]::Round(($now - $refT).TotalSeconds))
            if ($age -gt 21600) { continue }
            $null = $detected.Add('Antigravity')
            $run = $age -le 180
            $agyKids += [ordered]@{
                sessionId = 'agy_' + $d.Name; cliSessionId = $d.Name
                title = "Antigravity ($($d.Name.Substring(0, [Math]::Min(8, $d.Name.Length))))"
                parentId = 'agy_root'; provider = 'antigravity'
                statusCategory = if ($run) { 'in_progress' } else { 'idle' }
                status = if ($run) { 'Running' } else { 'Idle' }; running = $run
                ageSeconds = $age; lastUtc = $refT.ToString('yyyy-MM-ddTHH:mm:ssZ')
                doing = if ($run) { 'Active Antigravity session' } else { 'Recent Antigravity chat' }
                needsAction = ''; activeTool = ''; checklist = @(); subagents = @(); children = @()
            }
        }
        if ($agyKids.Count -gt 0) {
            $anyRun = (@($agyKids | Where-Object { $_.running }).Count -gt 0)
            $trees += [ordered]@{
                sessionId = 'agy_root'; cliSessionId = ''; title = "$Owner Antigravity Workspace"; parentId = ''
                provider = 'antigravity'; statusCategory = if ($anyRun) { 'in_progress' } else { 'idle' }
                status = if ($anyRun) { 'Running' } else { 'Idle' }; running = $anyRun
                ageSeconds = $agyKids[0].ageSeconds; lastUtc = $agyKids[0].lastUtc
                doing = "$($agyKids.Count) active/recent Antigravity conversation(s)"
                needsAction = ''; activeTool = ''; checklist = @(); subagents = @(); children = $agyKids
            }
        }
    }

    # 3. Active Codex / DeepSeek CLI processes
    $procs = Get-CimInstance Win32_Process -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '^(codex|claude)\.exe$' -or ($_.CommandLine -match 'deepseek|codex') }
    foreach ($pr in ($procs | Select-Object -First 4)) {
        $prov = if ($pr.Name -match 'codex' -or $pr.CommandLine -match 'codex') { 'codex' } elseif ($pr.CommandLine -match 'deepseek') { 'deepseek' } else { 'claude' }
        $null = $detected.Add(($prov.Substring(0,1).ToUpper() + $prov.Substring(1)))
        $sessions += [ordered]@{
            id = "proc_$($pr.ProcessId)"; title = "$prov CLI (PID $($pr.ProcessId))"; provider = $prov
            status = 'Running'; running = $true; ageSeconds = 0; lastUtc = $now.ToString('yyyy-MM-ddTHH:mm:ssZ')
            activeTool = $pr.Name; summary = "Running on $env:COMPUTERNAME"; activeSubagents = 0; checklist = @()
        }
    }

    return [ordered]@{
        owner = $Owner; machineName = $env:COMPUTERNAME; hostTag = 'remote'
        detectedAgents = @($detected); trees = $trees; sessions = $sessions
    }
}

$script:WebSession = New-Object Microsoft.PowerShell.Commands.WebRequestSession
$script:CsrfToken = ''

function Connect-Hub {
    $body = (@{ displayName = $Owner; passcode = $Passcode } | ConvertTo-Json -Compress)
    $resp = Invoke-RestMethod -Uri "$HubUrl/auth/login" -Method Post -ContentType 'application/json' -Body $body -WebSession $script:WebSession -TimeoutSec 10
    if (-not $resp.ok) { throw 'Hub login failed' }
    $script:CsrfToken = [string]$resp.csrfToken
    if (-not $script:CsrfToken) { throw 'Hub did not return csrfToken (update Host Hub first)' }
}

Write-Host "Zombera Remote Agent Reporter starting: $Owner@$env:COMPUTERNAME -> $HubUrl (every ${IntervalSeconds}s)"
Connect-Hub
Write-Host "Authenticated with Hub as $Owner."

while ($true) {
    try {
        $payload = Collect-Snapshot
        $json = $payload | ConvertTo-Json -Depth 12 -Compress
        $headers = @{ 'X-Orch-Token' = $script:CsrfToken }
        $r = Invoke-RestMethod -Uri "$HubUrl/api/remote-agents/report" -Method Post -ContentType 'application/json; charset=utf-8' -Headers $headers -Body ([System.Text.Encoding]::UTF8.GetBytes($json)) -WebSession $script:WebSession -TimeoutSec 12
        Write-Host ("[{0}] Synced node={1} trees={2} sessions={3} agents=({4})" -f (Get-Date -Format 'HH:mm:ss'), $r.nodeId, $r.acceptedTrees, $r.acceptedSessions, ($payload.detectedAgents -join ', '))
    } catch {
        $msg = $_.Exception.Message
        Write-Warning "Report error: $msg"
        if ($msg -match '401|403') { try { Connect-Hub } catch { } }
    }
    if ($Once) { break }
    Start-Sleep -Seconds ([Math]::Max(3, $IntervalSeconds))
}
