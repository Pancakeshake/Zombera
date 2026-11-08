# Test-OrchRecipePlayerDrive.ps1 - fake-only tests for the player.drive recipe.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$runRoot = Join-Path $testState ('playerdrive-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runRoot -Force
$recipeExe = Join-Path $labRoot 'scripts\orch\Invoke-OrchRecipe.ps1'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchGateCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\tools\OrchToolStreamCapture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipePaths.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeCatalog.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeGate.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeProcess.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeValidate.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeRun.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeBench.ps1')
$script:passes = 0; $script:failures = 0; $script:started = New-Object System.Collections.ArrayList
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function New-Case([string] $Name) {
    $dir = Join-Path $runRoot $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function Write-Text([string] $Path, [string] $Text) {
    $parent = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $parent)) { $null = New-Item -ItemType Directory -Path $parent -Force }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function New-PlayerProject([string] $Name) {
    $root = Join-Path (New-Case $Name) 'project'
    $build = Join-Path $root 'artifacts\build\player'
    $null = New-Item -ItemType Directory -Path $build -Force
    Write-Text (Join-Path $build 'Zombera.exe') 'fake-player-exe'
    return [pscustomobject]@{
        Root = $root; Build = $build
        Descriptor = (Join-Path $build '.unity-pipeline-runtime-port')
        PidFile = (Join-Path $build 'fake-player.pid')
    }
}
function Get-Events {
    $path = Join-Path $runRoot 'fake-events.jsonl'
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    return @(Get-Content -LiteralPath $path | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json })
}
function Wait-Descriptor([string] $Path, [int] $Seconds = 10) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) {
        if (Test-Path -LiteralPath $Path) { return $true }
        Start-Sleep -Milliseconds 100
    }
    return $false
}
function Read-FakeId([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return 0 }
    $value = 0
    if ([int]::TryParse(([IO.File]::ReadAllText($Path)).Trim(), [ref]$value)) { return $value }
    return 0
}
function Stop-Id([int] $Id) {
    if ($Id -le 0) { return }
    Stop-Process -Id $Id -Force -ErrorAction SilentlyContinue
}
function Start-FakePlayer([string] $Build, [int] $Seconds) {
    $log = Join-Path (Split-Path -Parent $Build) 'player.log'
    $p = Start-Process -FilePath $psExe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $fake,
        'fake-player', $Build, [string]$Seconds, $log) -PassThru -WindowStyle Hidden
    [void]$script:started.Add($p)
    return $p
}
function Invoke-Drive($Root, [string] $Mode, [hashtable] $Params, [int] $Timeout = 60) {
    $env:ORCH_PLAYER_FAKE_MODE = $Mode
    $env:ORCH_PLAYER_FAKE_ROOT = $runRoot
    $recipe = Get-OrchRecipeById $catalog 'tool.player-drive'
    return Invoke-OrchRecipeRun -Catalog $catalog -Recipe $recipe -Parameters $Params -LabRoot $labRoot `
        -StateRoot $state -Slot '' -TestExecutorPath $fake -TestTimeoutSeconds $Timeout `
        -TestIdentity 'normal' -ProjectArtifactRoot $Root
}
function Invoke-Cli([string[]] $Arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $recipeExe) + $Arguments | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    $psi.WorkingDirectory = $runRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start(); $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $null = $p.WaitForExit(120000)
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(10000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(10000)) { $stderr = $err.Result } } catch { }
    $code = if ($p.HasExited) { $p.ExitCode } else { -999 }
    $p.Dispose()
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr }
}
$fake = Join-Path $runRoot 'fake.ps1'
$fakeBody = @'
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$root = [string]$env:ORCH_PLAYER_FAKE_ROOT
$mode = [string]$env:ORCH_PLAYER_FAKE_MODE
$argv = @($args)
if ($argv.Count -gt 0 -and $argv[0] -eq 'fake-player') {
    $buildDir = [string]$argv[1]
    $runSeconds = [int]$argv[2]
    $selfId = $PID
    [IO.File]::WriteAllText((Join-Path $buildDir 'fake-player.pid'), [string]$selfId, (New-Object Text.UTF8Encoding($false)))
    $descriptor = Join-Path $buildDir '.unity-pipeline-runtime-port'
    $quitFlag = Join-Path $buildDir '.quit-flag'
    $playerId = $selfId
    if ($mode -eq 'identity-mismatch' -and -not [string]::IsNullOrWhiteSpace([string]$env:ORCH_PLAYER_FAKE_DECOY_PID)) {
        $playerId = [int]$env:ORCH_PLAYER_FAKE_DECOY_PID
    }
    if ($mode -ne 'no-descriptor') {
        $doc = [ordered]@{
            pid = $playerId; port = 45999; platform = 'WindowsPlayer'; unityVersion = '6000.0.0f1'
            buildGuid = 'fake-build'; startedAt = (Get-Date).ToUniversalTime().ToString('o')
            lastHeartbeat = (Get-Date).ToUniversalTime().ToString('o'); workingDirectory = $buildDir
            evalToken = 'SECRET-TOKEN-0123'
        }
        [IO.File]::WriteAllText($descriptor, ($doc | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding($false)))
    }
    $deadline = (Get-Date).AddSeconds([Math]::Max(1, $runSeconds))
    while ((Get-Date) -lt $deadline) {
        if ($mode -ne 'quit-ignored' -and (Test-Path -LiteralPath $quitFlag)) { break }
        Start-Sleep -Milliseconds 200
    }
    if (Test-Path -LiteralPath $descriptor) { Remove-Item -LiteralPath $descriptor -Force -ErrorAction SilentlyContinue }
    exit 0
}
$event = [ordered]@{ utc = (Get-Date).ToUniversalTime().ToString('o'); args = $argv } | ConvertTo-Json -Compress -Depth 5
[IO.File]::AppendAllText((Join-Path $root 'fake-events.jsonl'), $event + "`n", (New-Object Text.UTF8Encoding($false)))
function Get-ArgAfter([string] $Flag) {
    for ($i = 0; $i -lt $argv.Count; $i++) {
        if ($argv[$i] -eq $Flag -and ($i + 1) -lt $argv.Count) { return [string]$argv[$i + 1] }
    }
    return ''
}
function Write-Table([string] $Command, [bool] $Success, [string] $ResultJson) {
    $flag = 'false'; if ($Success) { $flag = 'true' }
    [Console]::Out.WriteLine('Command' + "`t" + 'Success' + "`t" + 'Result' + "`t" + 'Parameters')
    [Console]::Out.WriteLine($Command + "`t" + $flag + "`t" + $ResultJson + "`t" + '{}')
}
if ($argv.Count -ge 2 -and $argv[0] -eq 'command') {
    $command = [string]$argv[1]
    $buildDir = Get-ArgAfter '--runtime-path'
    if ($command -eq 'runtime_status') {
        if ($mode -eq 'status-fail') {
            Write-Table 'runtime_status' $false '{"message":"runtime server not ready"}'
            exit 1
        }
        $status = [ordered]@{
            IsPlaying = $true; LoadedLevelName = 'World'; FrameCount = 123
            PipelineDriver = [ordered]@{ IsServerRunning = $true; ActualPort = 45999 }
        }
        Write-Table 'runtime_status' $true ('{"result":' + ($status | ConvertTo-Json -Compress -Depth 4) + '}')
        exit 0
    }
    if ($command -eq 'eval') {
        Write-Table 'eval' $true '{"result":"Playing"}'
        exit 0
    }
    if ($command -eq 'quit') {
        if ($mode -ne 'quit-ignored') {
            [IO.File]::WriteAllText((Join-Path $buildDir '.quit-flag'), '1', (New-Object Text.UTF8Encoding($false)))
        }
        Write-Table 'quit' $true '{"result":"Application quit scheduled; the player will exit shortly."}'
        exit 0
    }
}
if ($argv.Count -ge 4 -and $argv[0] -eq 'launch-player') {
    if ($mode -eq 'launch-fail') {
        [Console]::Error.WriteLine('fake launch-player refused to start')
        exit 2
    }
    $child = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $MyInvocation.MyCommand.Path,
        'fake-player', [string]$argv[1], [string]$argv[2], [string]$argv[3])
    Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') `
        -ArgumentList $child -WindowStyle Hidden | Out-Null
    [Console]::Out.WriteLine('launched')
    exit 0
}
[Console]::Error.WriteLine('unknown player-drive fake mode'); exit 99
'@
[IO.File]::WriteAllText($fake, $fakeBody, (New-Object Text.UTF8Encoding($false)))
$catalog = Read-OrchRecipeCatalog
$state = New-Case 'state'
$decoy = $null
$prePlayer = $null
try {
    Write-Host '1: happy launch, runtime_status, eval and quit'
    $p = New-PlayerProject 'happy'
    $env:ORCH_PLAYER_FAKE_DECOY_PID = ''
    $r = Invoke-Drive $p.Root 'happy' @{ runSeconds = 20; bootTimeoutSeconds = 10 } 60
    $drive = $r.Result.playerDrive
    Check 'happy exits 0 and passes' ($r.ExitCode -eq 0 -and $r.Result.status -eq 'passed') "exit=$($r.ExitCode) $($r.Result.errorCode)"
    Check 'happy closes with quit' ($drive.closedBy -eq 'quit') ([string]$drive.closedBy)
    Check 'happy reads World and Playing' ($drive.loadedLevel -eq 'World' -and $drive.gameState -eq 'Playing') ($drive | ConvertTo-Json -Compress)
    Check 'happy writes its two declared outputs' (@('player-drive.json', 'commands.txt' | Where-Object { -not (Test-Path (Join-Path $r.Result.artifacts.runDir $_)) }).Count -eq 0) $r.Result.artifacts.runDir
    $fakeId = Read-FakeId $p.PidFile
    Check 'happy fake player is gone' ($fakeId -gt 0 -and $null -eq (Get-Process -Id $fakeId -ErrorAction SilentlyContinue)) "id=$fakeId"
    $events = @(Get-Events)
    $calls = @($events | Where-Object { @($_.args).Count -gt 0 -and [string](@($_.args)[0]) -eq 'command' })
    $wrongPath = @($calls | Where-Object { -not ((@($_.args) -join ' ') -match ('--runtime-path ' + [regex]::Escape($p.Build))) })
    Check 'happy every CLI call uses --runtime-path build' ($calls.Count -ge 3 -and $wrongPath.Count -eq 0) "calls=$($calls.Count) bad=$($wrongPath.Count)"
    Check 'happy no CLI call uses --project-path' (@($calls | Where-Object { @($_.args) -contains '--project-path' }).Count -eq 0) ''
    $secret = @(Get-ChildItem -LiteralPath $r.Result.artifacts.runDir -Recurse -File -Force | Where-Object {
        try { ([IO.File]::ReadAllText($_.FullName)) -match 'SECRET-TOKEN-0123' } catch { $false }
    })
    Check 'happy evalToken is never written under the run dir' ($secret.Count -eq 0) ([string]$secret.Count)

    Write-Host '2: an already-running player blocks without launching'
    $p = New-PlayerProject 'player-running'
    $env:ORCH_PLAYER_FAKE_MODE = 'happy'
    $env:ORCH_PLAYER_FAKE_DECOY_PID = ''
    $prePlayer = Start-FakePlayer $p.Build 30
    Check 'player-running fake wrote its descriptor' (Wait-Descriptor $p.Descriptor 15) $p.Descriptor
    $eventsBefore = @(Get-Events).Count
    $r = Invoke-Drive $p.Root 'happy' @{ runSeconds = 20; bootTimeoutSeconds = 10 } 30
    Check 'player-running is blocked' ($r.ExitCode -eq 6 -and $r.Result.errorCode -eq 'player-running') "exit=$($r.ExitCode) $($r.Result.errorCode)"
    $launches = @(Get-Events | Select-Object -Skip $eventsBefore | Where-Object { @($_.args).Count -gt 0 -and [string](@($_.args)[0]) -eq 'launch-player' })
    Check 'player-running starts no launch-player' ($launches.Count -eq 0) ([string]$launches.Count)
    Check 'player-running leaves the pre-started process alive' ($null -ne (Get-Process -Id $prePlayer.Id -ErrorAction SilentlyContinue)) "id=$($prePlayer.Id)"

    Write-Host '3: a missing descriptor times out'
    $p = New-PlayerProject 'no-descriptor'
    $env:ORCH_PLAYER_FAKE_DECOY_PID = ''
    $r = Invoke-Drive $p.Root 'no-descriptor' @{ runSeconds = 2; bootTimeoutSeconds = 2 } 60
    Check 'no descriptor is descriptor-timeout' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'descriptor-timeout') "exit=$($r.ExitCode) $($r.Result.errorCode)"

    Write-Host '4: a descriptor pid from before the launch is an identity mismatch'
    $p = New-PlayerProject 'identity-mismatch'
    $decoy = Start-Process -FilePath $psExe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass',
        '-Command', 'Start-Sleep -Seconds 60') -PassThru -WindowStyle Hidden
    [void]$script:started.Add($decoy)
    $env:ORCH_PLAYER_FAKE_DECOY_PID = [string]$decoy.Id
    $r = Invoke-Drive $p.Root 'identity-mismatch' @{ runSeconds = 20; bootTimeoutSeconds = 10 } 60
    Check 'identity mismatch fails' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'identity-mismatch') "exit=$($r.ExitCode) $($r.Result.errorCode)"
    Check 'identity mismatch never stops the decoy' ($null -ne (Get-Process -Id $decoy.Id -ErrorAction SilentlyContinue)) "id=$($decoy.Id)"

    Write-Host '5: an ignored quit is force-stopped after verification'
    $p = New-PlayerProject 'quit-ignored'
    $env:ORCH_PLAYER_FAKE_DECOY_PID = ''
    $r = Invoke-Drive $p.Root 'quit-ignored' @{ runSeconds = 60; bootTimeoutSeconds = 10 } 90
    $drive = $r.Result.playerDrive
    Check 'quit ignored is stopped and passes' ($r.ExitCode -eq 0 -and $r.Result.status -eq 'passed' -and $drive.closedBy -eq 'stopped') "exit=$($r.ExitCode) $($drive.closedBy)"
    $fakeId = Read-FakeId $p.PidFile
    Check 'quit ignored fake player is gone' ($fakeId -gt 0 -and $null -eq (Get-Process -Id $fakeId -ErrorAction SilentlyContinue)) "id=$fakeId"

    Write-Host '6: a runtime_status that never succeeds is server-timeout but still closes'
    $p = New-PlayerProject 'server-timeout'
    $env:ORCH_PLAYER_FAKE_DECOY_PID = ''
    $r = Invoke-Drive $p.Root 'status-fail' @{ runSeconds = 20; bootTimeoutSeconds = 3 } 60
    $drive = $r.Result.playerDrive
    Check 'status always failing is server-timeout' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'server-timeout') "exit=$($r.ExitCode) $($r.Result.errorCode)"
    Check 'server-timeout still closes the player' ($drive.closedBy -eq 'quit' -or $drive.closedBy -eq 'stopped') ([string]$drive.closedBy)
    $fakeId = Read-FakeId $p.PidFile
    Check 'server-timeout fake player is gone' ($fakeId -gt 0 -and $null -eq (Get-Process -Id $fakeId -ErrorAction SilentlyContinue)) "id=$fakeId"

    Write-Host '7: a failed launch records launch-failed, a reason and no process'
    $p = New-PlayerProject 'launch-fail'
    $env:ORCH_PLAYER_FAKE_DECOY_PID = ''
    $r = Invoke-Drive $p.Root 'launch-fail' @{ runSeconds = 2; bootTimeoutSeconds = 2 } 30
    $launchCheck = @($r.Result.checks | Where-Object { $_.name -eq 'launch' })[0]
    $failed = ($r.ExitCode -eq 1) -and ($r.Result.errorCode -eq 'launch-failed')
    $reason = ($null -ne $launchCheck) -and -not [string]::IsNullOrWhiteSpace([string]$launchCheck.detail)
    $noProcess = -not (Test-Path -LiteralPath $p.PidFile)
    Check 'failed launch is launch-failed with a non-empty detail and no process' ($failed -and $reason -and $noProcess) "exit=$($r.ExitCode) code=$($r.Result.errorCode) detail=$($launchCheck.detail)"

    Write-Host '8: Plan starts nothing and lists the three command lines'
    $eventsBefore = @(Get-Events).Count
    $env:ORCH_PLAYER_FAKE_MODE = 'happy'
    $r = Invoke-Cli @('Plan', '-Recipe', 'tool.player-drive', '-StateRoot', $state, '-Json')
    Check 'plan exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $plan = if ($r.exit -eq 0) { $r.out | ConvertFrom-Json } else { $null }
    $argvLines = @()
    if ($null -ne $plan) { $argvLines = @($plan.argv) }
    $hasAll = ($argvLines.Count -eq 3) -and
        (@($argvLines | Where-Object { $_ -match '^command runtime_status --runtime-path ' }).Count -eq 1) -and
        (@($argvLines | Where-Object { $_ -match '^command eval .* --runtime-path ' }).Count -eq 1) -and
        (@($argvLines | Where-Object { $_ -match '^command quit --runtime-path ' }).Count -eq 1)
    Check 'plan lists the three command lines' $hasAll ($argvLines -join ' | ')
    Check 'plan starts no process' (@(Get-Events).Count -eq $eventsBefore) ''
} finally {
    foreach ($p in @($script:started)) { if ($null -ne $p) { Stop-Id $p.Id } }
    foreach ($file in @(Get-ChildItem -LiteralPath $runRoot -Recurse -Filter 'fake-player.pid' -File -Force -ErrorAction SilentlyContinue)) {
        Stop-Id (Read-FakeId $file.FullName)
    }
    $env:ORCH_PLAYER_FAKE_DECOY_PID = ''
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
