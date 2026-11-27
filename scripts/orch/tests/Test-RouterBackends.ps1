# Test-RouterBackends.ps1 - T15b slot-aware local backend list. Dot-sourced by Test-Router.ps1.
# Windows PowerShell 5.1 only. Every Ollama call is the fake seam; no network.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $orchDir 'OrchOllama.ps1')

function New-Backend {
    param([string] $Name, [string] $Url = 'http://127.0.0.1:11434', [int] $Slots = 1,
        [double] $Weight = 1, [string] $Gpu = 'RX 6600', [bool] $Pause = $false)
    return [ordered]@{
        name = $Name; baseUrl = $Url; slots = $Slots; weight = $Weight
        gpu = $Gpu; pauseDuringEditorSlot = $Pause
    }
}
function Write-BackendConfig([string] $State, $Backends, $Extra = $null) {
    $config = [ordered]@{ backends = @($Backends) }
    if ($null -ne $Extra) { foreach ($k in $Extra.Keys) { $config[$k] = $Extra[$k] } }
    Write-Json (Join-Path $State 'usage\ollama-config.json') $config
}
function Read-BackendConfig([string] $State) {
    $path = Join-Path $State 'usage\ollama-config.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop) } catch { return $null }
}
function New-OllamaJobRecord([int] $Index, [string] $Backend, [string] $State = 'running', $Rate = $null) {
    return [pscustomobject]@{
        id = ('job-{0:d4}' -f $Index); kind = 'ollama'; backend = $Backend; state = $State
        finishedUtc = $(if ($State -eq 'finished') { '2026-11-05T00:00:0{0}Z' -f ($Index % 10) } else { '' })
        evalTokensPerSec = $Rate
    }
}

# 1. No backends means the one rx6600 backend; a baseUrl-only config migrates to it.
function Test-BackendDefaults {
    $c = New-Case 'backend-default'
    $r = Invoke-Orch $c.State @('ollama', 'status', '-Json') @{ ROUTER_FAKE_OLLAMA = 'ok' }
    $cfg = Read-BackendConfig $c.State
    $one = $null
    if ($null -ne $cfg -and @($cfg.backends).Count -eq 1) { $one = @($cfg.backends)[0] }
    MustDetect 'default config is one rx6600 backend with 4 slots' ($r.exit -eq 0 -and $null -ne $one -and
        [string]$one.name -eq 'rx6600' -and [string]$one.baseUrl -eq 'http://127.0.0.1:11434' -and
        [int]$one.slots -eq 4 -and [double]$one.weight -eq 1 -and [string]$one.gpu -eq 'RX 6600' -and
        -not [bool]$one.pauseDuringEditorSlot) "cfg=$(Get-Content (Join-Path $c.State 'usage\ollama-config.json') -Raw)"

    $m = New-Case 'backend-migrate'
    Write-Text (Join-Path $m.State 'usage\ollama-config.json') '{"baseUrl":"http://localhost:11434","keepMe":"yes","maxPromptChars":9999}'
    $mr = Invoke-Orch $m.State @('ollama', 'status', '-Json') @{ ROUTER_FAKE_OLLAMA = 'ok' }
    $mc = Read-BackendConfig $m.State
    $mo = $null
    if ($null -ne $mc -and @($mc.backends).Count -eq 1) { $mo = @($mc.backends)[0] }
    MustDetect 'baseUrl-only config migrates to the one rx6600 backend and keeps other keys' ($mr.exit -eq 0 -and
        $null -ne $mo -and [string]$mo.name -eq 'rx6600' -and [int]$mo.slots -eq 4 -and
        [string]$mc.keepMe -eq 'yes' -and [int]$mc.maxPromptChars -eq 9999) "cfg=$(Get-Content (Join-Path $m.State 'usage\ollama-config.json') -Raw)"
    MustDetect 'a localhost baseUrl is rewritten to 127.0.0.1' ($null -ne $mo -and [string]$mo.baseUrl -eq 'http://127.0.0.1:11434') "baseUrl=$($mo.baseUrl)"
    Check 'the localhost rewrite warns about the lookup cost' ($mr.err -match '(?i)localhost' -and $mr.err -match '(?i)127\.0\.0\.1') $mr.err
}

# 2. A one-backend config routes and reports exactly like T15.
function Test-BackendOneLikeT15 {
    $c = New-Case 'backend-one'
    Write-BackendConfig $c.State @(New-Backend 'rx6600' 'http://127.0.0.1:11434' 4 1 'RX 6600')
    $route = Invoke-Orch $c.State @('route', 'test', '-TaskType', 'log-read', '-Json')
    $rd = Get-JsonFrom $route.out
    $status = Invoke-Orch $c.State @('ollama', 'status', '-Json') @{ ROUTER_FAKE_OLLAMA = 'ok' }
    $sd = Get-JsonFrom $status.out
    $count = 0
    if ($null -ne $sd -and $null -ne $sd.PSObject.Properties['backends']) { $count = @($sd.backends).Count }
    MustDetect 'a one-backend config behaves exactly like T15' ($route.exit -eq 0 -and $null -ne $rd -and
        [string]$rd.provider -eq 'ollama' -and $status.exit -eq 0 -and $null -ne $sd -and $sd.ok -and $count -eq 1) "route=$($route.out) status=$($status.out)"
    $text = Invoke-Orch $c.State @('ollama', 'status') @{ ROUTER_FAKE_OLLAMA = 'ok' }
    Check 'the status text names the backend and its slots' ($text.exit -eq 0 -and $text.out -match 'rx6600' -and $text.out -match 'slots=0/4') $text.out
}

# 3. The 6800 XT is refused whatever else the config says; non-local URLs are refused.
function Test-BackendRefusals {
    $c = New-Case 'backend-6800'
    Write-BackendConfig $c.State @(
        (New-Backend 'rx6600' 'http://127.0.0.1:11434' 4 1 'RX 6600'),
        (New-Backend 'unity' 'http://127.0.0.1:11435' 4 1 'AMD Radeon RX 6800 XT' $true)
    )
    $r = Invoke-Orch $c.State @('ollama', 'status', '-Json') @{ ROUTER_FAKE_OLLAMA = 'ok' }
    MustDetect 'a backend whose gpu names the 6800 XT is refused with a reason' ($r.exit -ne 0 -and $r.err -match '(?i)6800' -and $r.err -match '(?i)refus') "exit=$($r.exit) err=$($r.err)"

    $n = New-Case 'backend-nonlocal'
    Write-BackendConfig $n.State @(New-Backend 'remote' 'http://192.168.1.9:11434' 4 1 'RX 6600')
    $nr = Invoke-Orch $n.State @('ollama', 'status', '-Json') @{ ROUTER_FAKE_OLLAMA = 'ok' }
    MustDetect 'a non-local baseUrl is refused' ($nr.exit -ne 0 -and $nr.err -match '(?i)non-local') "exit=$($nr.exit) err=$($nr.err)"
}

# 4. Four fake jobs fill the four slots; the fifth waits. This runs the real scheduler
#    with five areas and a slow fake request, not a hand-built state file.
function Test-BackendFourAtOnce {
    $c = New-Case 'backend-four'
    $src = New-FakeSource 'source-backend-four'
    $areas = @('b1', 'b2', 'b3', 'b4', 'b5')
    foreach ($area in $areas) {
        $lab = Invoke-Orch $c.State @('lab', 'new', '-Area', $area, '-Source', $src, '-Paths', 'src', '-FleetRoot', $c.Fleet)
        if ($lab.exit -ne 0) { throw "lab new $area failed: $($lab.err)" }
    }
    Write-Json (Join-Path $c.State 'fleet\config.json') ([ordered]@{
        maxWorkers = 10; maxHeavy = 3; minFreeGB = 0; maxCpuPct = 100; jobTimeoutSec = 120
    })
    Write-BackendConfig $c.State @(New-Backend 'rx6600' 'http://127.0.0.1:11434' 4 1 'RX 6600')
    $prompt = Join-Path $c.Root 'prompt.txt'
    Write-Text $prompt 'say something short'
    foreach ($area in $areas) {
        $e = Invoke-Orch $c.State @('fleet', 'enqueue', '-Area', $area, '-Kind', 'ollama', '-Model', 'qwen2.5-coder:7b',
            '-Prompt', $prompt, '-FleetRoot', $c.Fleet)
        if ($e.exit -ne 0) { throw "enqueue $area failed: $($e.err)" }
    }
    $vars = @{ ROUTER_FAKE_OLLAMA = 'ok'; ROUTER_FAKE_CHAT_MS = '8000' }
    $tick = Invoke-Orch $c.State @('fleet', 'tick', '-FleetRoot', $c.Fleet) $vars
    $jobs = @(Get-Jobs $c.State)
    $running = @($jobs | Where-Object { [string]$_.state -eq 'running' })
    $queued = @($jobs | Where-Object { [string]$_.state -eq 'queued' })
    $waiting = @($queued | Where-Object { [string]$_.lastRefusedReason -match '(?i)no free local slot' })
    MustDetect '4 fake jobs run at once on the 4-slot backend and a 5th waits' ($tick.exit -eq 0 -and
        $jobs.Count -eq 5 -and $running.Count -eq 4 -and $queued.Count -eq 1 -and $waiting.Count -eq 1 -and
        @($running | Where-Object { [string]$_.backend -eq 'rx6600' }).Count -eq 4) "tick=$($tick.out) jobs=$($jobs | ConvertTo-Json -Compress)"
    # startedUtc is written just after Start-Process; the child existed a moment earlier.
    foreach ($j in $running) { Stop-OwnTree ([int]$j.pid) -StartedAfter (([datetime]$j.startedUtc).AddSeconds(-2)) }
}

# 5. The selector skips a full backend and prefers the most weight x free slots.
function Test-BackendSkipFull {
    $c = New-Case 'backend-skip'
    Write-BackendConfig $c.State @(
        (New-Backend 'full' 'http://127.0.0.1:11434' 1 1 'RX 6600'),
        (New-Backend 'spare' 'http://127.0.0.1:11435' 3 1 'RX 6600')
    )
    $state = [pscustomobject]@{ jobs = @((New-OllamaJobRecord 1 'full' 'running')) }
    $load = @(Get-OrchOllamaBackendLoad -Root $c.State -State $state)
    $sel = Select-OrchOllamaBackend -Backends $load
    MustDetect 'a full backend is skipped for one with free slots' ($null -ne $sel -and [string]$sel.name -eq 'spare' -and
        @($load | Where-Object { [string]$_.name -eq 'full' -and [int]$_.free -eq 0 }).Count -eq 1) "load=$($load | ConvertTo-Json -Compress) sel=$($sel.name)"

    $w = New-Case 'backend-weight'
    Write-BackendConfig $w.State @(
        (New-Backend 'thin' 'http://127.0.0.1:11434' 1 1 'RX 6600'),
        (New-Backend 'wide' 'http://127.0.0.1:11435' 1 3 'RX 6600')
    )
    $wload = @(Get-OrchOllamaBackendLoad -Root $w.State -State ([pscustomobject]@{ jobs = @() }))
    $wsel = Select-OrchOllamaBackend -Backends $wload
    Check 'the selector picks the most weight x free slots' ($null -ne $wsel -and [string]$wsel.name -eq 'wide') "sel=$($wsel.name)"

    $s = New-Case 'backend-slots'
    Write-BackendConfig $s.State @(New-Backend 'rx6600' 'http://127.0.0.1:11434' 4 1 'RX 6600')
    $busy = [pscustomobject]@{ jobs = @(1..4 | ForEach-Object { New-OllamaJobRecord $_ 'rx6600' 'running' }) }
    $sload = @(Get-OrchOllamaBackendLoad -Root $s.State -State $busy)
    $ssel = Select-OrchOllamaBackend -Backends $sload
    Check 'four busy slots leave no room for a fifth job' (@($sload)[0].busy -eq 4 -and @($sload)[0].free -eq 0 -and $null -eq $ssel) "load=$($sload | ConvertTo-Json -Compress)"
}

# 6. A held editor slot stops new jobs on a pause-flagged backend.
function Test-BackendPauseEditor {
    $c = New-Case 'backend-pause'
    Write-BackendConfig $c.State @(
        (New-Backend 'shared' 'http://127.0.0.1:11434' 4 10 'RX 6600' $true),
        (New-Backend 'spare' 'http://127.0.0.1:11435' 4 1 'RX 6600')
    )
    $free = @(Get-OrchOllamaBackendLoad -Root $c.State -State ([pscustomobject]@{ jobs = @() }) -EditorHeld $false)
    $held = @(Get-OrchOllamaBackendLoad -Root $c.State -State ([pscustomobject]@{ jobs = @() }) -EditorHeld $true)
    $selFree = Select-OrchOllamaBackend -Backends $free
    $selHeld = Select-OrchOllamaBackend -Backends $held
    Check 'without an editor slot the pause-flagged backend can win by weight' ($null -ne $selFree -and [string]$selFree.name -eq 'shared') "sel=$($selFree.name)"
    $paused = @($held | Where-Object { [string]$_.name -eq 'shared' })[0]

    $f = New-FallbackCase 'backend-pause-tick'
    $fc = $f.Case
    Write-BackendConfig $fc.State @(New-Backend 'shared' 'http://127.0.0.1:11434' 4 1 'RX 6600' $true)
    $null = Invoke-Orch $fc.State @('hold', 'set', 'editor', '-Reason', 'test pause', '-Actor', 'user')
    $enq = Invoke-Orch $fc.State @('fleet', 'enqueue', '-Area', 'z1', '-TaskType', 'log-read', '-Prompt', $f.Prompt, '-FleetRoot', $fc.Fleet) $f.Vars
    $tick = Invoke-Orch $fc.State @('fleet', 'tick', '-FleetRoot', $fc.Fleet) $f.Vars
    $job = @(Get-Jobs $fc.State)[0]
    MustDetect 'a held editor slot stops new jobs on a pause-flagged backend' ($enq.exit -eq 0 -and $tick.exit -eq 0 -and
        [bool]$paused.paused -and $null -ne $selHeld -and [string]$selHeld.name -eq 'spare' -and
        $null -ne $job -and [string]$job.state -eq 'queued' -and [string]$job.lastRefusedReason -match '(?i)no free local slot') "tick=$($tick.out) job=$(if ($null -ne $job) { $job | ConvertTo-Json -Compress })"
    foreach ($j in @(Get-Jobs $fc.State | Where-Object { [string]$_.state -eq 'running' })) { Stop-OwnTree ([int]$j.pid) -StartedAfter (([datetime]$j.startedUtc).AddSeconds(-2)) }
}

# 7. The Compute tile lists every backend, and bench -Backend splits by weight.
function Test-BackendTileAndBench {
    $c = New-Case 'backend-tile'
    Write-BackendConfig $c.State @(
        (New-Backend 'rx6600' 'http://127.0.0.1:11434' 4 1 'RX 6600'),
        (New-Backend 'spare' 'http://127.0.0.1:11435' 4 3 'RX 6600')
    )
    $status = Invoke-Orch $c.State @('ollama', 'status') @{ ROUTER_FAKE_OLLAMA = 'ok' }
    Check 'orch ollama status shows every backend' ($status.exit -eq 0 -and $status.out -match 'rx6600' -and $status.out -match 'spare' -and $status.out -match 'slots=0/4') $status.out
    $page = Get-Page $c.State @{ ROUTER_FAKE_OLLAMA = 'ok' }
    $compute = $null
    if ($null -ne $page.data -and $null -ne $page.data.PSObject.Properties['compute']) { $compute = $page.data.compute }
    $names = @()
    if ($null -ne $compute -and $null -ne $compute.PSObject.Properties['backends']) { $names = @($compute.backends | ForEach-Object { [string]$_.name }) }
    MustDetect 'the Compute tile lists every backend' ($page.exit -eq 0 -and $names.Count -eq 2 -and $names -contains 'rx6600' -and
        $names -contains 'spare' -and $page.text -match 'id="compute-backend-rx6600"' -and $page.text -match 'id="compute-backend-spare"') "names=$($names -join ',') exit=$($page.exit) err=$($page.err)"

    $bench = Invoke-Orch $c.State @('ollama', 'bench', '-Model', 'qwen2.5-coder:7b', '-Concurrency', '2', '-Requests', '8', '-Backend', 'all', '-Json') @{ ROUTER_FAKE_OLLAMA = 'ok' }
    $bd = Get-JsonFrom $bench.out
    $sum = 0
    $count = 0
    if ($null -ne $bd -and $null -ne $bd.PSObject.Properties['backends']) {
        foreach ($b in @($bd.backends)) { $sum += [int]$b.requests; $count++ }
    }
    Check 'bench -Backend all splits requests across backends by weight' ($bench.exit -eq 0 -and $null -ne $bd -and
        [string]$bd.backend -eq 'all' -and $count -eq 2 -and $sum -eq 8 -and [int]$bd.completed -eq 8) "bench=$($bench.out) err=$($bench.err)"
    $one = Invoke-Orch $c.State @('ollama', 'bench', '-Model', 'qwen2.5-coder:7b', '-Concurrency', '1', '-Requests', '2', '-Backend', 'spare', '-Json') @{ ROUTER_FAKE_OLLAMA = 'ok' }
    $od = Get-JsonFrom $one.out
    Check 'bench -Backend <name> runs against only that backend' ($one.exit -eq 0 -and $null -ne $od -and
        [string]$od.backend -eq 'spare' -and @($od.backends).Count -eq 1 -and @($od.backends)[0].name -eq 'spare') "bench=$($one.out) err=$($one.err)"
}
