<#
.SYNOPSIS
    Offline tests for the ORCH / LAB page: layout, prices, statuses, resources,
    hourly buckets, dispatch safety, readable rows and honest job labels.
.DESCRIPTION
    Every fixture and every state root is under the lab test-state. All CLI calls are child
    PowerShell 5.1 processes with explicit -StateRoot. Exit 0 only when every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('usage-page-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageRead.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageCli.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageCliView.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageCliPage.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePage.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageRunningTab.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageStyle.ps1')

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Start-Host([string[]] $HostArgs, [hashtable] $Vars = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = $Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    return [pscustomobject]@{ Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync() }
}

function Wait-Host($Hosted, [int] $Seconds) {
    $exited = $Hosted.Process.WaitForExit($Seconds * 1000)
    $out = ''; $err = ''
    try { if ($Hosted.Out.Wait(5000)) { $out = $Hosted.Out.Result } } catch { }
    try { if ($Hosted.Err.Wait(5000)) { $err = $Hosted.Err.Result } } catch { }
    $code = -999; if ($Hosted.Process.HasExited) { $code = $Hosted.Process.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $out; err = $err; exited = $exited }
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs, [hashtable] $Vars = @{}, [int] $Seconds = 180) {
    $all = @($orch) + $OrchArgs + @('-StateRoot', $Root)
    return (Wait-Host (Start-Host $all $Vars) $Seconds)
}

function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $dir 'claude\A--Zombera-fixture') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $dir 'bridge') -Force
    return $dir
}

function Get-Vars([string] $CaseRoot, [hashtable] $Extra = @{}) {
    $vars = @{
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $CaseRoot 'claude\A--Zombera-fixture')
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $CaseRoot 'bridge')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $CaseRoot 'last-job.txt')
        ORCH_TEST_USAGE_HIDE_BLENDER = '1'
    }
    foreach ($k in $Extra.Keys) { $vars[$k] = $Extra[$k] }
    return $vars
}

function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}

function New-Utc([int] $SecondsOffset = 0) {
    return [DateTime]::UtcNow.AddSeconds($SecondsOffset).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function New-JsonLine($Object) { return (ConvertTo-Json -InputObject $Object -Compress -Depth 10) }
function Write-JsonLines([string] $Path, [object[]] $Objects) {
    Write-Text $Path (((@($Objects | ForEach-Object { New-JsonLine $_ })) -join "`n") + "`n")
}

function New-TitleLine([string] $Title) {
    return [ordered]@{ type = 'custom-title'; customTitle = $Title; sessionId = 'fixture' }
}
function New-UserLine([string] $Stamp, [string] $Text, [string] $Branch = 'feature/branch-x') {
    return [ordered]@{
        type = 'user'; timestamp = $Stamp; cwd = 'A:\Zombera'; gitBranch = $Branch
        message = [ordered]@{ role = 'user'; content = @([ordered]@{ type = 'text'; text = $Text }) }
    }
}
function New-Assistant([string] $Id, [string] $Model, [long] $InputTokens, [long] $CacheWriteTokens, [long] $CacheReadTokens, [long] $OutputTokens, [string] $Stamp, [bool] $ToolUse = $false) {
    $content = @()
    if ($ToolUse) { $content = @([ordered]@{ type = 'tool_use'; id = 'toolu_1'; name = 'read'; input = [ordered]@{ file_path = 'A:\Zombera\file.cs' } }) }
    return [ordered]@{
        type = 'assistant'; timestamp = $Stamp; cwd = 'A:\Zombera'; gitBranch = 'feature/branch-x'
        message = [ordered]@{
            id = $Id; model = $Model; role = 'assistant'; content = $content
            usage = [ordered]@{
                input_tokens = $InputTokens; cache_creation_input_tokens = $CacheWriteTokens
                cache_read_input_tokens = $CacheReadTokens; output_tokens = $OutputTokens
                output_tokens_details = [ordered]@{ thinking_tokens = 0 }
            }
            stop_reason = $(if ($ToolUse) { $null } else { 'end_turn' })
        }
    }
}
function New-Run([string] $CaseRoot, [DateTime] $When, [int] $FakePid, [string] $Task, [string] $Summary, [int] $Steps = 1) {
    $name = $When.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-' + $FakePid
    $folder = Assert-TestPath (Join-Path (Join-Path $CaseRoot 'bridge') $name)
    $null = New-Item -ItemType Directory -Path $folder -Force
    Write-Text (Join-Path $folder 'task.txt') $Task
    if (-not [string]::IsNullOrWhiteSpace($Summary)) { Write-Text (Join-Path $folder 'summary.txt') $Summary }
    $events = @()
    for ($i = 1; $i -le $Steps; $i++) {
        $events += [ordered]@{ type = 'status'; phase = 'step_end'; turn = 1; step = $i
            usage = [ordered]@{ inputTokens = 100; outputTokens = 10; cacheReadTokens = 5; cacheWriteTokens = 0; totalTokens = 115 } }
    }
    if ($events.Count -gt 0) { Write-JsonLines (Join-Path $folder 'events.ndjson') $events }
    return [pscustomobject]@{ Name = $name; Folder = $folder }
}
function New-Page([string] $CaseRoot, [hashtable] $Extra = @{}) {
    $r = Invoke-OrchCli $CaseRoot @('usage', '-Html') (Get-Vars $CaseRoot $Extra)
    if ($r.exit -ne 0) { return [pscustomobject]@{ exit = $r.exit; text = ''; data = $null; err = $r.err } }
    $path = Join-Path $CaseRoot 'usage\index.html'
    if (-not (Test-Path -LiteralPath $path)) { return [pscustomobject]@{ exit = $r.exit; text = ''; data = $null; err = $r.err } }
    $text = [IO.File]::ReadAllText($path)
    $m = [regex]::Match($text, '<script type="application/json" id="usage-data">(.*?)</script>')
    $data = $null
    try { $data = ConvertFrom-Json -InputObject $m.Groups[1].Value -ErrorAction Stop } catch { }
    return [pscustomobject]@{ exit = $r.exit; text = $text; data = $data; err = $r.err; path = $path }
}
function Test-MarkupSpendTitles {
    Write-Host 'page: tabs, tiles, processes, resources, hand-counted spend, readable title'
    $d = New-Case 'main'
    $main = Join-Path $d 'claude\A--Zombera-fixture\chat.jsonl'
    $stamp = New-Utc -120
    $lines = @(
        (New-TitleLine 'First title'),
        (New-TitleLine 'Last title'),
        (New-UserLine $stamp 'hello from the fixture'),
        (New-Assistant 'm1' 'claude-priced' 1000000 200000 2000000 100000 $stamp)
    )
    Write-JsonLines $main $lines
    Write-Text (Join-Path $d 'usage\prices.json') '{"claude":{"models":{"claude-priced":{"input":3,"output":15,"cacheWrite":3.75,"cacheRead":0.3}}}}'
    $rec = [ordered]@{ seq = 1; utc = (New-Utc -600); runId = 'run-1'; requirement = 'logic'; status = 'pass'; passed = 7; failed = 1; skipped = 0; durationMs = 1200; agent = 'tester'; slot = 'slot-a' }
    Write-JsonLines (Join-Path $d 'results\results.jsonl') @($rec)
    $p = New-Page $d @{ ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1' }
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return $d }
    $t = $p.text
    $expectedTabs = @('chat','overview','running','slots','world','sims','agents','jobs','usage','testing','tools')
    $tabMatches = [regex]::Matches($t, '<button\b[^>]*\bdata-tab="([^\"]+)"[^>]*>')
    $tabIds = @($tabMatches | ForEach-Object { $_.Groups[1].Value })
    $tabWiring = ($tabIds -join ',') -ceq ($expectedTabs -join ',') -and $tabMatches.Count -eq $expectedTabs.Count
    foreach ($tabId in $expectedTabs) {
        $escaped = [regex]::Escape($tabId)
        $buttonPattern = '<button\b(?=[^>]*\bid="tab-' + $escaped + '")(?=[^>]*\bdata-tab="' + $escaped + '")(?=[^>]*\baria-controls="panel-' + $escaped + '")(?=[^>]*\brole="tab")[^>]*>'
        $panelPattern = '<(?:section|div)\b(?=[^>]*\bid="panel-' + $escaped + '")(?=[^>]*\brole="tabpanel")(?=[^>]*\baria-labelledby="tab-' + $escaped + '")[^>]*>'
        if (-not [regex]::IsMatch($t, $buttonPattern) -or -not [regex]::IsMatch($t, $panelPattern)) { $tabWiring = $false }
    }
    Check 'page has the ten expected tabs with matching tab, panel and ARIA wiring' $tabWiring "tabs=$($tabIds -join ',')"
    Check 'Chat is the selected default tab' ($t -match 'data-tab="chat"[^>]*aria-selected="true"' -and -not ($t -match 'data-tab="overview"[^>]*aria-selected="true"'))
    # Full browser width (user seq 679): no page-level cap, auto-fit tiles/grids.
    $css = [regex]::Match($t, '(?s)<style>(.*?)</style>').Groups[1].Value
    $pageCap = [regex]::IsMatch($css, '(?s)(?:\.wrap|main|header\.top|\.chat-view)\{[^}]*max-width')
    $autoFit = $css -match '(?s)\.kpis\{[^}]*repeat\(auto-fit' -and $css -match '(?s)\.quad\{[^}]*repeat\(auto-fit'
    $narrow = $t.Contains('name="viewport" content="width=device-width, initial-scale=1"') -and
        $css -match '(?s)@media \(max-width:760px\)\{[^}]*\.chat-view[^}]*grid-template-columns:minmax\(0,1fr\)'
    Check 'full width: no page-level max-width and auto-fit tiles/grids' ((-not $pageCap) -and $autoFit -and $t.Contains('.wrap{width:100%')) "pageCap=$pageCap autoFit=$autoFit"
    Check 'full width: 375 px has no fixed wide layout' ($narrow)
    $brokenCss = $css.Replace('.wrap{width:100%', '.wrap{max-width:1240px;width:100%')
    $brokenCap = [regex]::IsMatch($brokenCss, '(?s)(?:\.wrap|main|header\.top|\.chat-view)\{[^}]*max-width')
    Check 'must-detect: restoring the 1240 px wrap is caught (detected)' $brokenCap
    Check 'page has the 4 KPI tiles' ($t.Contains('id="tile-spend"') -and $t.Contains('id="tile-tokens"') -and $t.Contains('id="tile-agents"') -and $t.Contains('id="tile-health"'))
    Check 'page has the process list and resources card' ($t.Contains('id="process-list"') -and $t.Contains('id="resources-card"'))
    $srcHref = [regex]::Matches($t, '(?i)(?:src|href)\s*=\s*["'']([^"'']+)["'']') | ForEach-Object { $_.Groups[1].Value }
    Check 'no http or protocol-relative URL in src/href' (-not (@($srcHref | Where-Object { $_ -match '^(?i)(?:https?:|//)' }).Count -gt 0))
    $header = [regex]::Match($t, '<header class="top">(.*?)</header>').Groups[1].Value
    Check 'Overview header keeps Pause, Resume and holds without duplicate refresh' (([regex]::Matches($header, '<button')).Count -eq 2 -and $header.Contains('id="pause-btn"') -and $header.Contains('id="resume-btn"') -and -not $header.Contains('id="refresh-btn"') -and $header.Contains('hold-state') -and $header.Contains('TEST DATA'))
    $tabsBar = [regex]::Match($t, '(?s)<div class="tabs-bar">(.*?)</div></div>').Value
    Check 'one global refresh and freshness counter share the tabs bar' (([regex]::Matches($t, 'id="refresh-btn"')).Count -eq 1 -and $tabsBar.Contains('role="tablist"') -and $tabsBar.Contains('id="page-snapshot-age"') -and $tabsBar.Contains('id="live-pill"') -and $tabsBar.Contains('id="refresh-btn"') -and $tabsBar.Contains('id="refresh-status"'))
    Check 'spend hand count is $5.85' ([string]$p.data.spend.costText -eq '$5.85' -and @($p.data.spend.missing).Count -eq 0) ($p.data.spend | ConvertTo-Json -Depth 4)
    Check 'no budget means no spend bar' ((-not [bool]$p.data.spend.budgetSet) -and (-not $t.Contains('id="spend-bar"')))
    $row = @($p.data.processes | Where-Object { [string]$_.id -eq 'chat' })
    Check 'last custom-title wins and the branch is only in the details data' ($row.Count -eq 1 -and [string]$row[0].title -eq 'Last title' -and -not ([string]$row[0].title).Contains('feature/branch-x') -and [string]$row[0].branch -eq 'feature/branch-x') ($p.data.processes | ConvertTo-Json -Depth 4)
    Check 'test health uses per-record counts as tests' ([string]$p.data.testHealth.label -eq 'tests' -and [int]$p.data.testHealth.passed -eq 7 -and [int]$p.data.testHealth.total -eq 8 -and [int]$p.data.testHealth.failures -eq 1) ($p.data.testHealth | ConvertTo-Json -Depth 3)
    Check 'TEST DATA is shown under test-state' ($t.Contains('TEST DATA'))
    Check 'quick dispatch calls only its same-origin API, never XHR or a form' ($t.Contains('id="dispatch-send"') -and $t.Contains('id="dispatch-copy"') -and $t.Contains('/api/action') -and -not $t.Contains('XMLHttpRequest') -and -not $t.Contains('<form') -and -not [regex]::IsMatch($t, 'fetch\(\s*["''](?:https?:)?//'))
    Check 'inline SVG uses the real SVG namespace' ($t.Contains('"//" + "www.w3.org/2000/svg"') -and -not $t.Contains('"/" + "//www.w3.org'))
    Check 'resources: hidden nvidia-smi reads n/a' ([string]$p.data.resources.gpuText -eq 'n/a: no nvidia-smi' -and $t.Contains('n/a: no nvidia-smi')) ($p.data.resources | ConvertTo-Json -Depth 3)
    $sampleMs = [double]$p.data.resources.sampleMs
    $generated = ConvertTo-OrchUsageDate ([string]$p.data.generatedUtc)
    $written = (Get-Item -LiteralPath $p.path).LastWriteTimeUtc
    $windowMs = 0.0
    if ($generated -ne [DateTime]::MinValue) { $windowMs = ($written - $generated.ToUniversalTime()).TotalMilliseconds }
    Check 'resource sample is fresh inside this page generation window' ($sampleMs -ge 0 -and $generated -ne [DateTime]::MinValue -and $sampleMs -le ($windowMs + 3000)) ("sampleMs=$sampleMs windowMs=$windowMs")
    Check 'override is ignored outside test-state' ($null -eq (Get-OrchUsageOverride 'A:\Zombera' 'ORCH_TEST_USAGE_HIDE_NVIDIA_SMI'))
    return $d
}
function Test-PricesMissingBudget {
    Write-Host 'spend: an unpriced model says prices missing, never $0.00; a budget draws a bar'
    $d = New-Case 'missing'
    $root = Join-Path $d 'claude\A--Zombera-fixture'
    Write-JsonLines (Join-Path $root 'priced.jsonl') @((New-Assistant 'p1' 'claude-priced' 1000000 0 0 0 (New-Utc -120)))
    Write-JsonLines (Join-Path $root 'unpriced.jsonl') @((New-Assistant 'u1' 'claude-unpriced' 1000 0 0 0 (New-Utc -120)))
    Write-Text (Join-Path $d 'usage\prices.json') '{"claude":{"models":{"claude-priced":{"input":3,"output":15,"cacheWrite":3.75,"cacheRead":0.3}}}}'
    Write-Text (Join-Path $d 'usage\settings.json') '{"dailyBudgetUsd":10}'
    $p = New-Page $d @{ ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1' }
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    Check 'unpriced model is named in prices missing' (@($p.data.spend.missing) -contains 'claude-unpriced' -and $p.text.Contains('prices missing')) ($p.data.spend | ConvertTo-Json -Depth 4)
    Check 'missing price never renders $0.00' (-not $p.text.Contains('$0.00'))
    Check 'a daily budget renders the spend bar' ([bool]$p.data.spend.budgetSet -and $p.text.Contains('id="spend-bar"'))
}
function Test-StatusOrder {
    Write-Host 'status pills: running first, then stopped and completed from the last 12 h'
    $d = New-Case 'status'
    $p1 = $null
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $psExe
        $psi.Arguments = '-NoProfile -Command "Start-Sleep -Seconds 120; # Invoke-DeepSeek"'
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
        $p1 = New-Object System.Diagnostics.Process; $p1.StartInfo = $psi; $null = $p1.Start()
        Start-Sleep -Milliseconds 700
        $now = Get-Date
        $live = New-Run $d $now ([int]$p1.Id) "# Running brief`nbody" '' 1
        Start-Sleep -Milliseconds 50
        $stopped = New-Run $d $now.AddHours(-1) 2200001 "# Stopped brief`nbody" '' 1
        $completed = New-Run $d $now.AddHours(-2) 2200002 "PATHS: your cwd`nScope lock`n- The ONLY folder is the lab`n# Brief x`nbody" "elapsed: 5s`nexit: 0`n" 2
        $old = New-Run $d $now.AddHours(-20) 2200003 "# Old brief`nbody" "elapsed: 5s`nexit: 0`n" 1
        $p = New-Page $d @{ ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1' }
        Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
        if ($null -eq $p.data) { return }
        $rows = @($p.data.processes | Where-Object { [string]$_.kind -eq 'deepseek' })
        $firstThree = @($rows | Select-Object -First 3)
        Check 'running, stopped, completed in that order' ($firstThree.Count -eq 3 -and [string]$firstThree[0].status -eq 'Running' -and [string]$firstThree[1].status -eq 'Stopped / no report' -and [string]$firstThree[2].status -eq 'Completed') ($rows | ConvertTo-Json -Depth 4)
        Check 'task heading beats scope-lock prose' ([string]$firstThree[2].title -eq 'Brief x') ($firstThree | ConvertTo-Json -Depth 4)
        Check 'an ended run older than 12 h is absent' (@($rows | Where-Object { [string]$_.title -eq 'Old brief' }).Count -eq 0 -and @($p.data.runs | Where-Object { [string]$_.folder -eq $old.Name }).Count -eq 1)
        Check 'page carries all three pill words' ($p.text.Contains('Running') -and $p.text.Contains('Stopped / no report') -and $p.text.Contains('Completed'))
    } finally {
        if ($null -ne $p1 -and -not $p1.HasExited) { Stop-Process -Id $p1.Id -Force -ErrorAction SilentlyContinue }
    }
}

function Invoke-RunningTabCopy([string] $Path, $Processes, $Unfinished) {
    . $Path
    return (Get-OrchUsageRunningTab $Processes $Unfinished)
}

function Test-RunningTabEndedUnit {
    Write-Host 'running tab unit: ended calls leave the count, collapse under the list and keep their rule'
    $kept = [pscustomobject]@{ running = $true; label = 'Kept call'; title = 'echo kept'; sub = 'cli · deepseek'; kind = 'cli'; icons = @('deepseek'); area = ''; lab = ''; ownedGlobs = $null; note = ''; elapsedSeconds = 45; startEpochMs = 1700000000000; mailAddress = ''; over = $false; overRed = $false; overRatio = 0 }
    $keptRun = [pscustomobject]@{ running = $true; label = 'Kept run'; title = 'Kept run'; sub = 'run · deepseek'; kind = 'deepseek'; icons = @('deepseek'); area = ''; lab = ''; ownedGlobs = $null; note = ''; elapsedSeconds = 60; startEpochMs = 1700000000000; mailAddress = ''; over = $false; overRed = $false; overRatio = 0 }
    $procs = @($kept, $keptRun)
    $ended = @(
        [pscustomobject]@{ source = 'deepseek'; sourceId = 'run-1'; sourceLabel = 'Ended run & one'; tool = 'powershell'; command = 'echo ended-alpha'; startUtc = '2026-01-01T00:00:00Z'; local = '01-01 00:00:00'; rule = 'summary.txt present'; icons = @('deepseek') },
        [pscustomobject]@{ source = 'claude'; sourceId = 'sess-2'; sourceLabel = 'Ended session two'; tool = 'git'; command = 'git status --short'; startUtc = '2026-01-01T00:00:01Z'; local = '01-01 00:00:01'; rule = 'no live process (pid 38584)'; icons = @('claude') }
    )
    $tab = Get-OrchUsageRunningTab -Processes $procs -Unfinished $ended
    $html = [string]$tab.Html
    $details = [regex]::Match($html, '(?s)<details class="unfinished" id="unfinished">(.*?)</details>')
    $openTag = [regex]::Match($html, '<details class="unfinished" id="unfinished"[^>]*>').Value
    Check 'unit: Count is the two running rows only' ([int]$tab.Count -eq 2) "count=$($tab.Count)"
    Check 'unit: the block is a collapsed details after the running list' ($details.Success -and $openTag -notmatch '\sopen' -and $html.IndexOf('id="unfinished"') -gt $html.IndexOf('id="running-list"'))
    Check 'unit: the summary names Unfinished (run ended) and its count' ($details.Groups[1].Value.Contains('Unfinished (run ended) (2)'))
    $ok = $true
    foreach ($u in $ended) {
        foreach ($text in @([string]$u.command, (ConvertTo-OrchUsageHtmlText ([string]$u.sourceLabel)), [string]$u.local, [string]$u.rule)) {
            if (-not $details.Groups[1].Value.Contains($text)) { $ok = $false }
        }
    }
    Check 'unit: both ended rows list source, command, local start and rule' $ok
    Check 'unit: the rule is in span.rule and data-rule and text is escaped' ($details.Groups[1].Value.Contains('class="rule"') -and $details.Groups[1].Value.Contains('data-rule="summary.txt present"') -and $details.Groups[1].Value.Contains('Ended run &amp; one') -and -not $details.Groups[1].Value.Contains('Ended run & one'))
    Check 'unit: the stylesheet styles the collapsed block' ($script:OrchUsagePageCss -match '\.unfinished\{' -and $script:OrchUsagePageCss -match '\.unfinished-row\{' -and $script:OrchUsagePageCss -match '\.unfinished \.rule\{')
    $none = Get-OrchUsageRunningTab $procs
    Check 'unit: no block when none is unfinished and the one-argument call still works' ([int]$none.Count -eq 2 -and -not ([string]$none.Html).Contains('unfinished'))
    $realText = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\orch\OrchUsageRunningTab.ps1'))
    $brokenText = $realText.Replace('Count = $rows.Count', 'Count = $rows.Count + @($Unfinished).Count')
    $brokenPath = Assert-TestPath (Join-Path $StateRoot 'broken-running-tab.ps1')
    Write-Text $brokenPath $brokenText
    $broken = Invoke-RunningTabCopy $brokenPath $procs $ended
    Check 'must-detect: a Count that includes ended rows fails the unit assertion (detected)' ($brokenText -ne $realText -and [int]$broken.Count -eq 4 -and [int]$broken.Count -ne [int]$tab.Count) "brokenCount=$($broken.Count)"
}

function Test-RunningTab {
    Write-Host 'running tab: right after Overview, count matches rows, ended rows are absent, empty state'
    $d = New-Case 'running-tab'
    $null = New-Run $d (Get-Date) $PID "# Live brief`nbody" '' 1
    $null = New-Run $d (Get-Date).AddHours(-2) 2500001 "# Ended brief`nbody" "elapsed: 5s`nexit: 0`n" 1
    $null = New-Run $d (Get-Date).AddHours(-1) 2500002 "# Stopped brief`nbody" '' 1
    $p = New-Page $d @{ ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1' }
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $runningRows = @($p.data.processes | Where-Object { [bool]$_.running })
    $first = $p.text.IndexOf('data-tab="overview"')
    $running = $p.text.IndexOf('data-tab="running"')
    $agents = $p.text.IndexOf('data-tab="agents"')
    Check 'Running tab is placed right after Overview' ($first -ge 0 -and $running -gt $first -and $running -lt $agents)
    $label = [regex]::Match($p.text, 'id="tab-running"[^>]*>([^<]*)</button>').Groups[1].Value
    Check 'the tab label carries the live row count' ($runningRows.Count -ge 1 -and $label -eq ('Running (' + $runningRows.Count + ')')) "label=$label rows=$($runningRows.Count)"
    $m = [regex]::Match($p.text, '(?s)id="running-list" class="process-list">(.*?)</section>')
    $list = $m.Groups[1].Value
    $rowCount = ([regex]::Matches($list, 'class="prow running-row"')).Count
    Check 'one running row is rendered for every running process row' ($rowCount -eq $runningRows.Count) "rows=$rowCount expected=$($runningRows.Count)"
    Check 'an ended run never appears in the Running tab' (-not $list.Contains('Ended brief') -and -not $list.Contains('Stopped brief'))
    Check 'running rows carry the live timer attribute' ($list.Contains('data-start='))
    $emptyD = New-Case 'running-empty'
    $empty = New-Page $emptyD @{ ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1' }
    Check 'empty case page renders' ($empty.exit -eq 0 -and $null -ne $empty.data) "exit=$($empty.exit) $($empty.err)"
    if ($null -eq $empty.data) { return }
    $emptyList = [regex]::Match($empty.text, '(?s)id="running-list" class="process-list">(.*?)</section>').Groups[1].Value
    Check 'zero running rows shows Running (0) and Nothing running' ($empty.text.Contains('Running (0)') -and $emptyList.Contains('Nothing running') -and ([regex]::Matches($emptyList, 'class="prow running-row"')).Count -eq 0) $emptyList
}

function Test-RunningTabUnfinished {
    Write-Host 'running tab integration: a pending call with summary.txt leaves Running and is listed collapsed'
    $d = New-Case 'running-unfinished'
    $endedCmd = 'echo ended-pending-call'
    $keptCmd = 'echo kept-pending-call'
    $endedRun = New-Run $d (Get-Date).AddMinutes(-5) 2600001 "# Ended pending run`nbody" "elapsed: 5s`nexit: 0`n" 0
    $keptRun = New-Run $d (Get-Date) $PID "# Kept pending run`nbody" '' 0
    Write-JsonLines (Join-Path $endedRun.Folder 'events.ndjson') @([ordered]@{ type = 'tool_call'; callId = 'ended-1'; utc = (New-Utc -90); input = [ordered]@{ command = $endedCmd } })
    Write-JsonLines (Join-Path $keptRun.Folder 'events.ndjson') @([ordered]@{ type = 'tool_call'; callId = 'kept-1'; utc = (New-Utc -45); input = [ordered]@{ command = $keptCmd } })
    $p = New-Page $d @{ ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1' }
    Check 'integration: usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $runningRows = @($p.data.processes | Where-Object { [bool]$_.running })
    $label = [regex]::Match($p.text, 'id="tab-running"[^>]*>([^<]*)</button>').Groups[1].Value
    $endedInRunning = @($runningRows | Where-Object { [string]$_.title -eq $endedCmd }).Count
    Check 'integration: Running (2) counts the live run and kept call, never the ended one' ($runningRows.Count -eq 2 -and $label -eq 'Running (2)' -and $endedInRunning -eq 0) "label=$label rows=$($runningRows.Count) ended=$endedInRunning"
    $unfinished = @($p.data.cliUnfinished)
    $u = $null
    if ($unfinished.Count -gt 0) { $u = $unfinished[0] }
    Check 'integration: cliUnfinished carries the ended call and its summary rule' ($unfinished.Count -eq 1 -and [string]$u.command -eq $endedCmd -and [string]$u.rule -match 'summary\.txt present') ($unfinished | ConvertTo-Json -Depth 4)
    $details = [regex]::Match($p.text, '(?s)<details class="unfinished" id="unfinished">(.*?)</details>')
    $openTag = [regex]::Match($p.text, '<details class="unfinished" id="unfinished"[^>]*>').Value
    $block = $details.Groups[1].Value
    $labelText = $(if ($null -ne $u) { [string]$u.sourceLabel } else { [string]$endedRun.Name })
    $localText = $(if ($null -ne $u) { [string]$u.local } else { '' })
    Check 'integration: the collapsed block lists command, source, start and summary rule' ($details.Success -and $openTag -notmatch '\sopen' -and $block.Contains('Unfinished (run ended) (1)') -and $block.Contains($endedCmd) -and $block.Contains($labelText) -and $block.Contains('summary.txt present') -and $localText.Length -gt 0 -and $block.Contains($localText))
}

function Test-HourlyBuckets {
    Write-Host 'activity: three known Claude hours and one DeepSeek run hour'
    $d = New-Case 'hours'
    $h1 = (Get-Date).AddHours(-5); $h1 = $h1.Date.AddHours($h1.Hour)
    $hours = @($h1, $h1.AddHours(1), $h1.AddHours(2))
    for ($i = 0; $i -lt 3; $i++) {
        $stamp = $hours[$i].ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
        $lines = @()
        for ($k = 0; $k -le $i; $k++) { $lines += (New-Assistant ('h' + $i + '-' + $k) 'claude-priced' 10 0 0 1 $stamp) }
        Write-JsonLines (Join-Path $d ('claude\A--Zombera-fixture\hour' + $i + '.jsonl')) $lines
    }
    $null = New-Run $d $h1 2300001 "# Hour run`nbody" "elapsed: 2s`nexit: 0`n" 2
    $p = New-Page $d @{ ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1' }
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $map = @{}
    foreach ($b in @($p.data.activity.hours)) { $map[[string]$b.hour] = $b }
    $ok = $true
    for ($i = 0; $i -lt 3; $i++) {
        $key = $hours[$i].ToString('yyyy-MM-ddTHH', [Globalization.CultureInfo]::InvariantCulture)
        if (-not $map.ContainsKey($key) -or [int]$map[$key].claude -ne ($i + 1)) { $ok = $false }
    }
    $dsKey = $h1.ToString('yyyy-MM-ddTHH', [Globalization.CultureInfo]::InvariantCulture)
    Check 'Claude steps land in their exact hours (1,2,3)' $ok ($map | ConvertTo-Json -Depth 4)
    Check 'DeepSeek steps land in the run start hour (2)' ($map.ContainsKey($dsKey) -and [int]$map[$dsKey].deepseek -eq 2) ($map | ConvertTo-Json -Depth 4)
}

function Test-SpendControl([string] $CaseRoot) {
    Write-Host 'must-detect control: dropping cache-read tokens must move the hand count'
    $p = New-Page $CaseRoot @{ ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'; ORCH_TEST_USAGE_DROP_CACHE_READ = '1' }
    Check 'control page renders' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $normal = '$5.85'; $control = [string]$p.data.spend.costText
    $detected = ($control -ne $normal -and $control -eq '$5.25')
    Check 'must-detect control: cache-read drop makes the $5.85 case fail (detected)' $detected "normal=$normal control=$control"
    if ($detected) { Write-Host '  must-detect: the control was detected, so cache-read tokens are in the spend' }
}

function Get-EditorRows([string] $CaseRoot, [string] $Name, [string] $LastJob, [hashtable] $Extra = @{}) {
    $d = New-Case $Name
    Write-Text (Join-Path $d 'last-job.txt') $LastJob
    $base = [DateTime]::UtcNow.AddMinutes(-5)
    $events = @(
        [ordered]@{ seq = 1; utc = $base.ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); actor = 'tester'; cmd = 'queue.book'; id = 'ed1'; owner = 'agent'; kind = 'editor'; booking = 'playtest: arm slot-b-probe' },
        [ordered]@{ seq = 2; utc = $base.AddSeconds(1).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); actor = 'tester'; cmd = 'queue.go'; id = 'ed1' }
    )
    Write-JsonLines (Join-Path $d 'events.jsonl') $events
    $p = New-Page $d $Extra
    Check 'usage -Html exits 0' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return $null }
    return [pscustomobject]@{
        Job = @($p.data.processes | Where-Object { [string]$_.title -eq 'editor job' })
        Slot = @($p.data.processes | Where-Object { [string]$_.title -eq 'editor slot' })
        Text = $p.text
    }
}

function Test-EditorLabels {
    Write-Host 'editor: finished ok/failed, running and stale-running are labelled honestly'
    $now = [DateTime]::UtcNow
    $ok = Get-EditorRows 'job-ok' 'job-ok' ("job=playtest: arm slot-b-probe`nrunning=false`nok=true`ntotalMs=1602`nstartedUtc=" + (New-Utc -130) + "`nfinishedUtc=" + (New-Utc -120) + "`n")
    if ($null -ne $ok) {
        $label = $(if ($ok.Job.Count -eq 1) { [string]$ok.Job[0].label } else { '' })
        Check 'finished ok label is exact' ($label -match '^last job · playtest: arm slot-b-probe · finished ok \d{2}:\d{2} \(\w+ ago\) · 1602 ms$') $label
        Check 'editor slot is a separate holding row' ($ok.Slot.Count -eq 1 -and [string]$ok.Slot[0].label -match '^slot · playtest: arm slot-b-probe · holding \d{2}:\d{2}$') ($ok.Slot | ConvertTo-Json -Depth 3)
    }
    $bad = Get-EditorRows 'job-fail' 'job-fail' ("job=playtest: arm slot-b-probe`nrunning=false`nok=false`ntotalMs=500`nstartedUtc=" + (New-Utc -130) + "`nfinishedUtc=" + (New-Utc -120) + "`n")
    if ($null -ne $bad) {
        $label = $(if ($bad.Job.Count -eq 1) { [string]$bad.Job[0].label } else { '' })
        Check 'failed label is exact' ($label -match '^last job · playtest: arm slot-b-probe · finished failed \d{2}:\d{2} \(\w+ ago\) · 500 ms$') $label
    }
    $running = Get-EditorRows 'job-run' 'job-run' ("job=playtest: arm slot-b-probe`nrunning=true`nstartedUtc=" + (New-Utc -30) + "`n")
    if ($null -ne $running) {
        $label = $(if ($running.Job.Count -eq 1) { [string]$running.Job[0].label } else { '' })
        Check 'running label is exact' ($label -match '^current job · playtest: arm slot-b-probe · running \d{2}:\d{2}$') $label
    }
    $stale = Get-EditorRows 'job-stale' 'job-stale' ("job=playtest: arm slot-b-probe`nrunning=true`nstartedUtc=" + (New-Utc -1860) + "`n")
    if ($null -ne $stale) {
        $label = $(if ($stale.Job.Count -eq 1) { [string]$stale.Job[0].label } else { '' })
        Check 'stale-running label is exact' ($label -match '^current job · playtest: arm slot-b-probe · running\? stale \(\d{2}:\d{2}, likely a domain reload killed it\)$') $label
    }
}

function Test-QuickDispatchAndSize {
    Write-Host 'page: no network behind dispatch; 200-run fixture stays under 2 MB'
    $d = New-Case 'size'
    $now = Get-Date
    for ($i = 1; $i -le 200; $i++) {
        $when = $now.AddMinutes(-$i * 7)
        $null = New-Run $d $when (2400000 + $i) ("# Run " + $i + "`nbody") "elapsed: 1s`nexit: 0`n" 1
    }
    $p = New-Page $d @{ ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1' }
    Check 'usage -Html exits 0 with 200 runs' ($p.exit -eq 0 -and $null -ne $p.data) "exit=$($p.exit) $($p.err)"
    if ($null -eq $p.data) { return }
    $bytes = (Get-Item -LiteralPath $p.path).Length
    Check '200-run page is under 2 MB' ($bytes -lt 2 * 1024 * 1024) "bytes=$bytes"
    Check 'all 200 runs are in the page data' (@($p.data.runs).Count -eq 200) ("count=" + @($p.data.runs).Count)
    Check 'dispatch buttons are wired and the file:// note is exact' ($p.text.Contains('Dispatch task') -and $p.text.Contains('Copy for GrandPlan') -and $p.text.Contains('start orch serve to enable actions') -and $p.text.Contains('queued for GrandPlan') -and $p.text -match 'id="dispatch-send"[^>]*disabled' -and -not $p.text.Contains('XMLHttpRequest') -and -not $p.text.Contains('<form'))
}

$mainCase = $null
try {
    $mainCase = Test-MarkupSpendTitles
    Test-PricesMissingBudget
    Test-StatusOrder
    Test-RunningTab
    Test-RunningTabEndedUnit
    Test-RunningTabUnfinished
    Test-HourlyBuckets
    if ($null -ne $mainCase) { Test-SpendControl $mainCase }
    Test-EditorLabels
    Test-QuickDispatchAndSize
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
