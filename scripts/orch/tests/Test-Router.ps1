# Test-Router.ps1 - inference routing, local-to-DeepSeek fallback and the Compute tile.
# Windows PowerShell 5.1 only. All Ollama and DeepSeek launches are fakes; no network.
[CmdletBinding()]
param([string] $Only, [string] $LabRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
if ([string]::IsNullOrWhiteSpace($LabRoot)) {
    $LabRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
} else {
    $LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\')
}
$orchDir = Join-Path $LabRoot 'scripts\orch'
$orch = Join-Path $orchDir 'orch.ps1'
$fakeDsh = Join-Path $LabRoot 'scripts\agents\tests\fake-dsh.js'
$psExe = Join-Path $PSHOME 'powershell.exe'
$testBase = [IO.Path]::GetFullPath((Join-Path $LabRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('router-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
. (Join-Path $PSScriptRoot 'FixtureRoots.ps1')

$script:passes = 0
$script:failures = 0
$script:mustDetects = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n") }
function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $fleet = Join-Path $dir 'fleet'
    $state = Join-Path $dir 'state'
    $null = New-Item -ItemType Directory -Path $fleet, $state -Force
    return [pscustomobject]@{ Root = $dir; Fleet = $fleet; State = $state }
}

$seamPath = Join-Path $root 'fake-seam.ps1'
Write-Text $seamPath @'
function Invoke-OrchOllamaRequest {
    param([string] $Method = 'GET', [string] $Path = '/api/version', $Body = $null, [int] $TimeoutSec = 120, [string] $Root = '', [string] $Backend = '')
    $mode = [string]$env:ROUTER_FAKE_OLLAMA
    if ([string]::IsNullOrWhiteSpace($mode)) { $mode = 'down' }
    if ($mode -eq 'down') { return [pscustomobject]@{ ok = $false; status = 0; json = $null; text = ''; error = 'fake: ollama down' } }
    if ($Path -eq '/api/version') { return [pscustomobject]@{ ok = $true; status = 200; json = [pscustomobject]@{ version = 'fake' }; text = '{}'; error = '' } }
    if ($Path -eq '/api/tags') { return [pscustomobject]@{ ok = $true; status = 200; json = [pscustomobject]@{ models = @() }; text = '{}'; error = '' } }
    if ($Path -eq '/api/ps') { return [pscustomobject]@{ ok = $true; status = 200; json = [pscustomobject]@{ models = @() }; text = '{}'; error = '' } }
    if ($Path -eq '/api/chat') {
        $ms = 0
        try { $ms = [int]$env:ROUTER_FAKE_CHAT_MS } catch { }
        if ($ms -gt 0) { Start-Sleep -Milliseconds $ms }
        $json = [pscustomobject]@{
            message = [pscustomobject]@{ role = 'assistant'; content = 'fake reply' }
            done = $true; total_duration = 900000000; load_duration = 100000000
            prompt_eval_count = 100; prompt_eval_duration = 200000000
            eval_count = 50; eval_duration = 300000000
        }
        return [pscustomobject]@{ ok = $true; status = 200; json = $json; text = '{}'; error = '' }
    }
    return [pscustomobject]@{ ok = $false; status = 404; json = $null; text = ''; error = 'fake: unknown path' }
}
'@
$script:baseVars = Merge-OrchFixtureRoots $root @{
    ORCH_TEST_OLLAMA_SEAM = $seamPath; ROUTER_FAKE_OLLAMA = 'down'
    ORCH_FLEET_DSH_ENTRY = $fakeDsh; ORCH_MAIL_DSH_ENTRY = $fakeDsh
    FAKE_DSH_MODE = 'healthy'
}
$env:ORCH_TEST_OLLAMA_SEAM = $seamPath
$env:ROUTER_FAKE_OLLAMA = 'down'

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $script:baseVars.Keys) { $psi.EnvironmentVariables[$k] = [string]$script:baseVars[$k] }
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-OwnTree $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}
function Stop-OwnTree([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}
function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($orch) + $CliArgs + @('-StateRoot', $State)) $Vars
}
function Get-JsonFrom([string] $Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    try { return (ConvertFrom-Json -InputObject $Text -ErrorAction Stop) } catch { return $null }
}
function Invoke-Git([string] $Repo, [string[]] $GitArgs) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $text = @(& git -C $Repo @GitArgs 2>&1 | ForEach-Object { [string]$_ }) }
    finally { $ErrorActionPreference = $old }
    if ($LASTEXITCODE -ne 0) { throw "git $($GitArgs -join ' ') failed: $($text -join ' ')" }
    return ($text -join "`n")
}
function New-FakeSource([string] $Name) {
    $src = Join-Path $root $Name
    $null = New-Item -ItemType Directory -Path (Join-Path $src 'src') -Force
    $null = Invoke-Git $src @('init', '-q')
    $null = Invoke-Git $src @('config', 'user.email', 'router-test@example.invalid')
    $null = Invoke-Git $src @('config', 'user.name', 'Router Test')
    Write-Text (Join-Path $src 'src\a.txt') 'a0'
    $null = Invoke-Git $src @('add', '-A')
    $null = Invoke-Git $src @('commit', '-q', '-m', 'base')
    return $src
}
function Get-Jobs([string] $State) {
    $path = Join-Path $State 'fleet\state.json'
    if (-not [IO.File]::Exists($path)) { return @() }
    try { return @((ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop).jobs) } catch { return @() }
}
function Get-EventLines([string] $State) {
    $path = Join-Path $State 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    $list = @()
    foreach ($line in @([IO.File]::ReadLines($path))) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $list += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }
    }
    return @($list)
}
function Get-Page([string] $State, [hashtable] $Vars = @{}) {
    $r = Invoke-Host (@($orch) + @('usage', '-Html') + @('-StateRoot', $State)) $Vars 300
    $path = Join-Path $State 'usage\index.html'
    $text = ''
    if ([IO.File]::Exists($path)) { $text = [IO.File]::ReadAllText($path) }
    $data = $null
    $m = [regex]::Match($text, '<script type="application/json" id="usage-data">(.*?)</script>')
    if ($m.Success) { try { $data = ConvertFrom-Json -InputObject $m.Groups[1].Value -ErrorAction Stop } catch { } }
    return [pscustomobject]@{ exit = $r.exit; out = $r.out; err = $r.err; text = $text; data = $data }
}
function New-FallbackCase([string] $Name, [string] $DshMode = 'healthy') {
    $c = New-Case $Name
    $src = New-FakeSource ('source-' + $Name)
    $lab = Invoke-Orch $c.State @('lab', 'new', '-Area', 'z1', '-Source', $src, '-Paths', 'src', '-FleetRoot', $c.Fleet)
    if ($lab.exit -ne 0) { throw "lab new failed: $($lab.err)" }
    $null = Invoke-Orch $c.State @('owners', 'set', '-Area', 'z1', '-Globs', 'src/**')
    Write-Json (Join-Path $c.State 'fleet\config.json') ([ordered]@{
        maxWorkers = 10; maxHeavy = 3; minFreeGB = 0; maxCpuPct = 100; jobTimeoutSec = 60
    })
    $prompt = Join-Path $c.Root 'prompt.txt'
    Write-Text $prompt 'Summarise this log in one line.'
    return [pscustomobject]@{ Case = $c; Prompt = $prompt; Vars = @{ ROUTER_FAKE_OLLAMA = 'down'; FAKE_DSH_MODE = $DshMode } }
}
function Wait-ForCondition([scriptblock] $Done, [string] $State, [string] $Fleet, [hashtable] $Vars, [int] $TimeoutSec = 90) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 400
        $null = Invoke-Orch $State @('fleet', 'tick', '-FleetRoot', $Fleet) $Vars
        try { if (& $Done) { return $true } } catch { }
    }
    return $false
}

# 1. Defaults are created when the table is missing; show prints them.
function Test-RouteDefaults {
    $c = New-Case 'defaults'
    $r = Invoke-Orch $c.State @('route', 'show', '-Json')
    $data = Get-JsonFrom $r.out
    $path = Join-Path $c.State 'usage\inference-routes.json'
    MustDetect 'route show creates inference-routes.json with local defaults' ($r.exit -eq 0 -and [IO.File]::Exists($path) -and $null -ne $data -and [string]$data.local.model -eq 'qwen2.5-coder:7b' -and [int]$data.maxPromptChars -eq 12000) "exit=$($r.exit) err=$($r.err)"
    $text = Invoke-Orch $c.State @('route', 'show')
    Check 'route show text lists log-read as local' ($text.exit -eq 0 -and $text.out -match 'log-read -> ollama' -and $text.out -match 'maxPromptChars=12000') $text.out
    $test = Invoke-Orch $c.State @('route', 'test', '-TaskType', 'log-read')
    Check 'route test text prints provider/model/reason' ($test.exit -eq 0 -and $test.out -match 'provider=ollama' -and $test.out -match 'reason=') $test.out
}

# 2. An agent task never runs local, even when the table says local.
function Test-AgentNeverLocal {
    $c = New-Case 'agent'
    Write-Json (Join-Path $c.State 'usage\inference-routes.json') ([ordered]@{
        local = [ordered]@{ provider = 'ollama'; model = 'qwen2.5-coder:7b' }
        maxPromptChars = 12000; maxQueueMs = 60000
        routes = [ordered]@{
            'triage' = [ordered]@{ provider = 'local'; fallback = 'deepseek' }
            'agent-work' = [ordered]@{ provider = 'ollama'; fallback = 'none' }
        }
    })
    $r = Invoke-Orch $c.State @('route', 'test', '-TaskType', 'triage', '-Needs', 'agent', '-Json')
    $d = Get-JsonFrom $r.out
    MustDetect 'agent task is refused local even when the table says local' ($r.exit -eq 0 -and $null -ne $d -and $d.provider -eq 'deepseek' -and $d.reason -match '(?i)agent') "exit=$($r.exit) out=$($r.out) err=$($r.err)"
    $r2 = Invoke-Orch $c.State @('route', 'test', '-TaskType', 'agent-work', '-Needs', 'agent', '-Json')
    $d2 = Get-JsonFrom $r2.out
    Check 'agent needs never returns the local provider' ($null -ne $d2 -and $d2.provider -eq 'deepseek') $r2.out
}

# 3. Unknown task type goes to DeepSeek.
function Test-UnknownType {
    $c = New-Case 'unknown'
    $r = Invoke-Orch $c.State @('route', 'test', '-TaskType', 'not-a-route', '-Json')
    $d = Get-JsonFrom $r.out
    MustDetect 'unknown task type goes to deepseek' ($r.exit -eq 0 -and $null -ne $d -and $d.provider -eq 'deepseek' -and $d.reason -match '(?i)unknown') "exit=$($r.exit) out=$($r.out)"
}

# 4. A prompt longer than the local budget goes to DeepSeek.
function Test-LongPrompt {
    $c = New-Case 'long'
    $r = Invoke-Orch $c.State @('route', 'test', '-TaskType', 'log-read', '-PromptChars', '13000', '-Json')
    $d = Get-JsonFrom $r.out
    MustDetect 'prompt over maxPromptChars goes to deepseek' ($r.exit -eq 0 -and $null -ne $d -and $d.provider -eq 'deepseek' -and $d.reason -match '(?i)maxPromptChars') "exit=$($r.exit) out=$($r.out)"
    $ok = Invoke-Orch $c.State @('route', 'test', '-TaskType', 'log-read', '-PromptChars', '12000', '-Json')
    $od = Get-JsonFrom $ok.out
    Check 'prompt exactly at maxPromptChars stays local' ($null -ne $od -and $od.provider -eq 'ollama') $ok.out
}

# 5. Explicit -Kind wins over the router.
function Test-ExplicitKind {
    $c = New-Case 'explicit'
    $brief = Join-Path $c.Root 'brief.md'
    $prompt = Join-Path $c.Root 'prompt.txt'
    Write-Text $brief '# task'
    Write-Text $prompt 'hello'
    $a = Invoke-Orch $c.State @('fleet', 'enqueue', '-Area', 'e1', '-TaskType', 'log-read', '-Kind', 'deepseek', '-TaskFile', $brief, '-FleetRoot', $c.Fleet)
    $b = Invoke-Orch $c.State @('fleet', 'enqueue', '-Area', 'e1', '-TaskType', 'not-a-route', '-Kind', 'ollama', '-Model', 'qwen2.5-coder:7b', '-Prompt', $prompt, '-FleetRoot', $c.Fleet)
    $jobs = Get-Jobs $c.State
    $j1 = @($jobs | Where-Object { [string]$_.id -eq 'job-0001' })[0]
    $j2 = @($jobs | Where-Object { [string]$_.id -eq 'job-0002' })[0]
    MustDetect 'explicit -Kind deepseek overrides a local task type' ($a.exit -eq 0 -and $b.exit -eq 0 -and $null -ne $j1 -and [string]$j1.kind -eq 'deepseek' -and [string]$j1.routeProvider -eq 'deepseek') "a=$($a.exit) b=$($b.exit) jobs=$($jobs | ConvertTo-Json -Compress)"
    Check 'explicit -Kind ollama overrides an unknown task type' ($null -ne $j2 -and [string]$j2.kind -eq 'ollama') ($j2 | ConvertTo-Json -Compress)
    $list = Invoke-Orch $c.State @('fleet', 'list', '-FleetRoot', $c.Fleet)
    Check 'fleet list shows provider and route reason' ($list.exit -eq 0 -and $list.out -match 'deepseek' -and $list.out -match 'explicit -Kind') $list.out
}

# 6. A failed local text job falls back exactly once and records fallbackFrom.
function Test-FallbackOnce {
    $f = New-FallbackCase 'fallback-once'
    $c = $f.Case
    $enq = Invoke-Orch $c.State @('fleet', 'enqueue', '-Area', 'z1', '-TaskType', 'log-read', '-Prompt', $f.Prompt, '-FleetRoot', $c.Fleet) $f.Vars
    Check 'router enqueues a text task as a local job' ($enq.exit -eq 0 -and $enq.out -match 'provider=ollama') "$($enq.out) $($enq.err)"
    $null = Invoke-Orch $c.State @('fleet', 'tick', '-FleetRoot', $c.Fleet) $f.Vars
    $ok = Wait-ForCondition { $j = @(Get-Jobs $c.State); return ($j.Count -ge 2 -and @($j | Where-Object { [string]$_.id -eq 'job-0001' -and [string]$_.state -eq 'finished' }).Count -eq 1) } $c.State $c.Fleet $f.Vars 90
    $jobs = Get-Jobs $c.State
    $j1 = @($jobs | Where-Object { [string]$_.id -eq 'job-0001' })[0]
    $j2 = @($jobs | Where-Object { [string]$_.id -eq 'job-0002' })[0]
    MustDetect 'failed local text job is re-enqueued once as DeepSeek and records fallbackFrom' ($ok -and $jobs.Count -eq 2 -and $null -ne $j2 -and [string]$j2.kind -eq 'deepseek' -and [string]$j2.fallbackFrom -eq 'job-0001' -and -not [string]::IsNullOrWhiteSpace([string]$j2.fallbackError) -and [string]$j1.fallbackTo -eq 'job-0002') "jobs=$($jobs | ConvertTo-Json -Compress)"
    $fallbackEvents = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'fleet.fallback' })
    Check 'the fallback is recorded as a fleet event' ($fallbackEvents.Count -eq 1) "events=$($fallbackEvents.Count)"
}

# 7. A second failure does not fall back again.
function Test-NoDoubleFallback {
    $f = New-FallbackCase 'fallback-twice' 'fail'
    $c = $f.Case
    $null = Invoke-Orch $c.State @('fleet', 'enqueue', '-Area', 'z1', '-TaskType', 'log-read', '-Prompt', $f.Prompt, '-FleetRoot', $c.Fleet) $f.Vars
    $null = Invoke-Orch $c.State @('fleet', 'tick', '-FleetRoot', $c.Fleet) $f.Vars
    $ok = Wait-ForCondition { $j = @(Get-Jobs $c.State); return ($j.Count -ge 2 -and @($j | Where-Object { [string]$_.fallbackFrom -eq 'job-0001' -and [string]$_.state -eq 'finished' }).Count -eq 1) } $c.State $c.Fleet $f.Vars 90
    $jobs = Get-Jobs $c.State
    $third = @($jobs | Where-Object { [string]$_.fallbackFrom -eq 'job-0002' })
    MustDetect 'a failed fallback job never falls back a second time' ($ok -and $jobs.Count -eq 2 -and $third.Count -eq 0) "jobs=$($jobs | ConvertTo-Json -Compress)"
}

# 8. A fallback launch is refused while bridge-launch is held.
function Test-FallbackHeld {
    $f = New-FallbackCase 'fallback-held'
    $c = $f.Case
    $null = Invoke-Orch $c.State @('fleet', 'enqueue', '-Area', 'z1', '-TaskType', 'log-read', '-Prompt', $f.Prompt, '-FleetRoot', $c.Fleet) $f.Vars
    $null = Invoke-Orch $c.State @('fleet', 'tick', '-FleetRoot', $c.Fleet) $f.Vars
    $null = Invoke-Orch $c.State @('hold', 'set', 'bridge-launch', '-Reason', 'test hold', '-Actor', 'user')
    $ok = Wait-ForCondition { $j = @(Get-Jobs $c.State); return ($j.Count -ge 2 -and @($j | Where-Object { [string]$_.fallbackFrom -eq 'job-0001' -and [string]$_.state -eq 'queued' -and [string]$_.lastRefusedReason -match '(?i)bridge-launch' }).Count -eq 1) } $c.State $c.Fleet $f.Vars 90
    $jobs = Get-Jobs $c.State
    $startedFallback = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'fleet.started' -and [string]$_.id -eq 'job-0002' })
    MustDetect 'a fallback launch is refused while bridge-launch is held' ($ok -and $jobs.Count -eq 2 -and $startedFallback.Count -eq 0) "jobs=$($jobs | ConvertTo-Json -Compress)"
}

# 9. The Compute tile builds with Ollama down and no fleet records.
function Test-ComputeEmptyDown {
    $c = New-Case 'tile-empty'
    Write-Json (Join-Path $c.State 'usage\ollama-status.json') ([ordered]@{ ok = $false; error = 'connection refused'; loaded = @(); models = @() })
    $page = Get-Page $c.State @{ ROUTER_FAKE_OLLAMA = 'down' }
    $d = $page.data
    $compute = $null
    if ($null -ne $d -and $null -ne $d.PSObject.Properties['compute']) { $compute = $d.compute }
    MustDetect 'Compute tile builds with Ollama down and no fleet records' ($page.exit -eq 0 -and $page.text -match 'id="compute-card"' -and $null -ne $compute -and [int]$compute.workers.queued -eq 0 -and [int]$compute.workers.runningLocal -eq 0 -and [int]$compute.workers.runningDeepseek -eq 0 -and [int]$compute.workers.done -eq 0 -and [int]$compute.workers.failed -eq 0 -and [int]$compute.workers.fellBack -eq 0) "exit=$($page.exit) err=$($page.err) html=$($page.text -match 'id="compute-card"')"
    Check 'the down state is shown on the tile' ($page.text -match 'id="compute-ollama">down<') "html=$($page.text -match 'id="compute-ollama">down<')"
}

# 10. Missing price shows "price unknown", never zero.
function Test-ComputePrice {
    $c = New-Case 'tile-price'
    $now = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    $job = [ordered]@{
        id = 'job-0001'; area = 'z1'; state = 'finished'; kind = 'ollama'; result = 'pass'
        fallbackFrom = ''; fallbackTo = ''; finishedUtc = $now; queueMs = 1200; evalTokensPerSec = 37.8
        promptTokens = 100; evalTokens = 200
    }
    Write-Json (Join-Path $c.State 'fleet\state.json') ([ordered]@{ version = 1; nextId = 2; jobs = @($job) })
    $page = Get-Page $c.State
    $compute = $null
    if ($null -ne $page.data -and $null -ne $page.data.PSObject.Properties['compute']) { $compute = $page.data.compute }
    MustDetect 'missing DeepSeek price shows price unknown, never 0' ($page.exit -eq 0 -and $null -ne $compute -and -not [bool]$compute.cost.known -and [string]$compute.cost.text -eq 'price unknown' -and $page.text -match 'price unknown' -and $page.text -notmatch 'id="compute-cost">\$0') "compute=$($compute | ConvertTo-Json -Compress)"
    Write-Json (Join-Path $c.State 'usage\prices.json') ([ordered]@{ deepseek = [ordered]@{ input = 0.27; output = 1.1 } })
    $priced = Get-Page $c.State
    $pc = $null
    if ($null -ne $priced.data -and $null -ne $priced.data.PSObject.Properties['compute']) { $pc = $priced.data.compute }
    Check 'a configured price computes cost saved from prompt+eval tokens' ($null -ne $pc -and [bool]$pc.cost.known -and [double]$pc.cost.usd -gt 0) "cost=$($pc | ConvertTo-Json -Compress)"
    $local = @(Get-Page $c.State).data.compute.workers
    Check 'Compute tile counts done local workers' ([int]$local.done -eq 1 -and [int]$local.failed -eq 0) ($local | ConvertTo-Json -Compress)
}

# 11. Bench fixes: queue wait uses wall minus the work, per-adapter GPU.
function Test-BenchFixes {
    . (Join-Path $orchDir 'OrchOllamaBenchProbe.ps1')
    $queue = Get-OrchOllamaQueueMs -WallMs 9000 -ServerTotalMs 8000 -LoadMs 100 -PromptEvalMs 200 -EvalMs 300
    $overhead = Get-OrchOllamaQueueMs -WallMs 9000 -ServerTotalMs 8000
    MustDetect 'queue ms = wall - (load + prompt_eval + eval), old value kept as overhead' ($queue -eq 8400 -and $overhead -eq 1000) "queue=$queue overhead=$overhead"
    $samples = @(
        [pscustomobject]@{ gpuAdapters = @(
            [pscustomobject]@{ luid = 'luid_0x0_0xa'; utilizationPct = 5; memoryBytes = 1000 },
            [pscustomobject]@{ luid = 'luid_0x0_0xb'; utilizationPct = 0; memoryBytes = 16000000000 }) },
        [pscustomobject]@{ gpuAdapters = @(
            [pscustomobject]@{ luid = 'luid_0x0_0xa'; utilizationPct = 80; memoryBytes = 2000000000 },
            [pscustomobject]@{ luid = 'luid_0x0_0xb'; utilizationPct = 0; memoryBytes = 16000000000 }) }
    )
    $summary = Get-OrchOllamaGpuAdapterSummary $samples
    $a = @($summary.adapters | Where-Object { $_.luid -eq 'luid_0x0_0xa' })[0]
    $b = @($summary.adapters | Where-Object { $_.luid -eq 'luid_0x0_0xb' })[0]
    MustDetect 'GPU adapters are kept separate and the rising one is marked ollamaAdapter' ($summary.available -and @($summary.adapters).Count -eq 2 -and [string]$summary.ollamaAdapter -eq 'luid_0x0_0xa' -and [bool]$a.ollamaAdapter -and -not [bool]$b.ollamaAdapter -and [long]$b.memoryBytes -eq 16000000000) "summary=$($summary | ConvertTo-Json -Depth 6 -Compress)"
    $grouped = Group-OrchGpuAdapters @(
        [pscustomobject]@{ instance = 'pid_1_luid_0x00000000_0x0000C0A1_phys_0_eng_0'; value = 30 },
        [pscustomobject]@{ instance = 'pid_2_luid_0x00000000_0x0000C0A1_phys_0_eng_0'; value = 50 },
        [pscustomobject]@{ instance = 'luid_0x00000000_0x0000D0B1_phys_0'; value = 10 }
    ) @([pscustomobject]@{ instance = 'luid_0x00000000_0x0000C0A1_phys_0'; value = 2048 })
    Check 'counter instance names are grouped by LUID, never summed across adapters' (@($grouped).Count -eq 2 -and [double]$grouped[0].utilizationPct -eq 80 -and [long]$grouped[0].memoryBytes -eq 2048) ($grouped | ConvertTo-Json -Compress)
}

. (Join-Path $PSScriptRoot 'Test-RouterBackends.ps1')

$tests = [ordered]@{
    'defaults' = 'Test-RouteDefaults'
    'agent' = 'Test-AgentNeverLocal'
    'unknown' = 'Test-UnknownType'
    'long-prompt' = 'Test-LongPrompt'
    'explicit-kind' = 'Test-ExplicitKind'
    'fallback-once' = 'Test-FallbackOnce'
    'fallback-twice' = 'Test-NoDoubleFallback'
    'fallback-held' = 'Test-FallbackHeld'
    'tile-empty' = 'Test-ComputeEmptyDown'
    'tile-price' = 'Test-ComputePrice'
    'bench-fixes' = 'Test-BenchFixes'
    'backend-default' = 'Test-BackendDefaults'
    'backend-one' = 'Test-BackendOneLikeT15'
    'backend-refusals' = 'Test-BackendRefusals'
    'backend-four' = 'Test-BackendFourAtOnce'
    'backend-skip' = 'Test-BackendSkipFull'
    'backend-pause' = 'Test-BackendPauseEditor'
    'backend-tile' = 'Test-BackendTileAndBench'
}
foreach ($name in $tests.Keys) {
    if (-not [string]::IsNullOrWhiteSpace($Only) -and $Only -ne $name) { continue }
    Write-Host "`n[$name]"
    try { & $tests[$name] } catch { Check "$name completed without an exception" $false $_.Exception.Message }
}
Write-Host "`nrouter: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
