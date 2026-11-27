# Test-OllamaFleet.ps1 - one `ollama` fleet job end to end, fake seam only.
# Dot-sourced by Test-Ollama.ps1; it uses that script's Check/Invoke-Orch helpers.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
function Invoke-FleetGit {
    param([string] $Repo, [string[]] $GitArgs)
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $text = @(& git -C $Repo @GitArgs 2>&1 | ForEach-Object { [string]$_ }) }
    finally { $ErrorActionPreference = $old }
    if ($LASTEXITCODE -ne 0) { throw "git $($GitArgs -join ' ') failed: $($text -join ' ')" }
    return ($text -join "`n")
}

function Test-FleetOllama {
    $case = New-Case 'fleet'
    $src = Join-Path $case 'source'
    $fleet = Join-Path $case 'fleet'
    $state = Join-Path $case 'state'
    $null = New-Item -ItemType Directory -Path (Join-Path $src 'src'), $fleet, $state -Force
    $null = Invoke-FleetGit $src @('init', '-q')
    $null = Invoke-FleetGit $src @('config', 'user.email', 'ollama-test@example.invalid')
    $null = Invoke-FleetGit $src @('config', 'user.name', 'Ollama Test')
    Write-Text (Join-Path $src 'src\a.txt') 'a0'
    $null = Invoke-FleetGit $src @('add', '-A')
    $null = Invoke-FleetGit $src @('commit', '-q', '-m', 'base')

    $lab = Invoke-Orch $state @('lab', 'new', '-Area', 'zombies', '-Source', $src, '-Paths', 'src', '-FleetRoot', $fleet)
    Check 'fleet lab created for ollama job' ($lab.exit -eq 0) "exit=$($lab.exit) err=$($lab.err)"
    $owners = Invoke-Orch $state @('owners', 'set', '-Area', 'zombies', '-Globs', 'src/**')
    Check 'fleet owners set for ollama job' ($owners.exit -eq 0) "exit=$($owners.exit) err=$($owners.err)"
    Write-Json (Join-Path $state 'fleet\config.json') ([ordered]@{
        maxWorkers = 10; maxHeavy = 3; minFreeGB = 0; maxCpuPct = 100; jobTimeoutSec = 120
    })

    $promptFile = Join-Path $case 'prompt.txt'
    Write-Text $promptFile 'Write a Unity zombie script. Reply with text only.'
    $marker = Join-Path $case 'deepseek-was-called.txt'
    $vars = @{
        ORCH_TEST_OLLAMA_MODE = 'ok'; ORCH_TEST_OLLAMA_SLEEP_MS = '50'
        ORCH_FLEET_DSH_ENTRY = (Join-Path $LabRoot 'scripts\agents\tests\fake-dsh.js')
        ORCH_MAIL_DSH_ENTRY = (Join-Path $LabRoot 'scripts\agents\tests\fake-dsh.js')
        FAKE_DSH_RECORD = $marker
    }
    $enq = Invoke-Orch $state @('fleet', 'enqueue', '-Area', 'zombies', '-Kind', 'ollama',
        '-Model', 'qwen2.5-coder:7b', '-Prompt', $promptFile, '-FleetRoot', $fleet) $vars
    Check 'enqueue accepts -Kind ollama -Model -Prompt' ($enq.exit -eq 0) "exit=$($enq.exit) err=$($enq.err)"

    $tick = Invoke-Orch $state @('fleet', 'tick', '-FleetRoot', $fleet) $vars
    Check 'tick starts the ollama job' ($tick.exit -eq 0 -and $tick.out -match 'started=1') "exit=$($tick.exit) out=$($tick.out) err=$($tick.err)"

    $job = $null
    $deadline = (Get-Date).AddSeconds(40)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 400
        $null = Invoke-Orch $state @('fleet', 'tick', '-FleetRoot', $fleet) $vars
        $statePath = Join-Path $state 'fleet\state.json'
        if ([IO.File]::Exists($statePath)) {
            try {
                $st = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($statePath)) -ErrorAction Stop
                if (@($st.jobs).Count -gt 0) { $job = @($st.jobs)[0] }
                if ($null -ne $job -and [string]$job.state -eq 'finished') { break }
            } catch { }
        }
    }
    Check 'ollama fleet job finishes' ($null -ne $job -and [string]$job.state -eq 'finished') "state=$($job.state)"
    Check 'ollama fleet job passes and is offered' ($null -ne $job -and [string]$job.result -eq 'pass' -and [bool]$job.offeredForLanding -and [string]$job.kind -eq 'ollama')
    $resultFile = ''
    if ($null -ne $job) { $resultFile = [string]$job.resultFile }
    $record = $null
    if (-not [string]::IsNullOrWhiteSpace($resultFile) -and [IO.File]::Exists($resultFile)) {
        try { $record = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($resultFile)) -ErrorAction Stop } catch { }
    }
    MustDetect 'ollama job writes reply and timings to its result file' ($null -ne $record -and [string]$record.reply -eq 'fake reply' -and [int]$record.timings.totalMs -eq 900) $resultFile
    $labPath = Join-Path $fleet 'zombies'
    $bridgeDir = Join-Path $labPath 'artifacts\agent-bridge'
    $bridgeRan = ([IO.Directory]::Exists($bridgeDir) -and @([IO.Directory]::GetDirectories($bridgeDir)).Count -gt 0)
    MustDetect 'ollama job never calls the DeepSeek bridge' ((-not [IO.File]::Exists($marker)) -and (-not $bridgeRan)) "marker=$([IO.File]::Exists($marker)) bridgeDir=$bridgeRan"
    $list = Invoke-Orch $state @('fleet', 'list', '-FleetRoot', $fleet)
    Check 'ollama job shows in fleet list' ($list.exit -eq 0 -and $list.out -match 'job-0001') "exit=$($list.exit)"
}
