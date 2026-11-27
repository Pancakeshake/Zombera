# Test-ImageHandoffLaunch.ps1 - encoded-command multi-image launcher probes.
# Windows PowerShell 5.1 only. Explicit fake executor, no real provider/HTTP.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path $repo ('test-state\image-handoff-launch-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$captureDir = Join-Path $root 'captures'
$fixtures = Join-Path $root 'fixtures'
$lab = Join-Path $root 'lab'
$null = New-Item -ItemType Directory -Path $captureDir, $fixtures, $lab -Force
$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}

. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreadsCodex.ps1')
. (Join-Path $repo 'scripts\orch\OrchTestProviderGuard.ps1')

$fake = Join-Path $root 'fake-codex-launch.ps1'
$script:calls = 0
$script:startAttempts = 0
$script:httpAttempts = 0
$script:allowStart = $true
function Start-Process {
    [CmdletBinding()]
    param([string] $FilePath, $ArgumentList, $WorkingDirectory, [switch] $PassThru, $WindowStyle,
        $RedirectStandardOutput, $RedirectStandardError)
    if ($script:launchMarker -cne 'TEST_IMAGE_LAUNCH_SEAMS') { throw 'launch process seam lost' }
    if (-not $script:allowStart) { $script:startAttempts++; throw 'PROVIDER_START_TRIPWIRE' }
    $script:calls++
    return Microsoft.PowerShell.Management\Start-Process @PSBoundParameters
}
function Invoke-WebRequest { $script:httpAttempts++; throw 'HTTP_TRIPWIRE' }
function Invoke-RestMethod { $script:httpAttempts++; throw 'HTTP_TRIPWIRE' }
function Assert-LaunchSeams {
    if ($script:launchMarker -cne 'TEST_IMAGE_LAUNCH_SEAMS') { throw 'launch marker lost' }
    if ((Get-Command Start-Process).ScriptBlock.ToString().IndexOf('TEST_IMAGE_LAUNCH_SEAMS', [StringComparison]::Ordinal) -lt 0) {
        throw 'launch process seam replaced'
    }
    if ((Get-Command Invoke-WebRequest).ScriptBlock.ToString() -notmatch 'HTTP_TRIPWIRE' -or
        (Get-Command Invoke-RestMethod).ScriptBlock.ToString() -notmatch 'HTTP_TRIPWIRE') { throw 'launch HTTP tripwire replaced' }
    if ([string]$env:ORCH_TEST_THREAD_CODEX_LAUNCHER -cne $fake) { throw 'launch fake executor env changed' }
    if ([string](Get-OrchThreadCodexBridgePath $root) -cne $fake) { throw 'launch bridge path is not the fake executor' }
    $null = Assert-OrchTestProviderExecutor -Root $root -Provider 'Codex' -ExecutorPath $fake
}
$script:launchMarker = 'TEST_IMAGE_LAUNCH_SEAMS'

[IO.File]::WriteAllText($fake, @'
[CmdletBinding()]
param([string]$TaskFile,[string]$LabRoot,[string]$WorkDir,[int]$TimeoutSec,[switch]$ResultJson,
      [string]$Model,[string]$ReasoningEffort,[string]$ProfileId,[string]$Role,[string]$Address,
      [string[]]$Image = @(),[string]$SessionId,[string]$Tier = 'mechanical')
$record = [ordered]@{
    address=$Address; role=$Role; model=$Model; effort=$ReasoningEffort; profileId=$ProfileId; sessionId=$SessionId
    taskFile=$TaskFile; labRoot=$LabRoot; workDir=$WorkDir; image=@($Image); cwd=(Get-Location).Path
    dollarSentinel=(Test-Path (Join-Path $LabRoot 'injected-dollar.txt'))
    backtickSentinel=(Test-Path (Join-Path $LabRoot 'injected-backtick.txt'))
}
[IO.File]::WriteAllText((Join-Path $env:FAKE_LAUNCH_CAPTURE_ROOT ($Address + '.json')), (ConvertTo-Json -InputObject $record -Compress -Depth 8))
'@, (New-Object Text.UTF8Encoding($false)))
$env:ORCH_TEST_THREAD_CODEX_LAUNCHER = $fake
$env:FAKE_LAUNCH_CAPTURE_ROOT = $captureDir

$png = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=')
$snow = [string][char]0x96EA
$names = @(
    "img space and apostrophe' plus+ unicode-$snow.png",
    'img-$(New-Item -ItemType File -Name injected-dollar.txt).png',
    'img-`New-Item -ItemType File -Name injected-backtick.txt`.png',
    'img&echo&semi;semicolon.png'
)
$images = @()
$i = 0
foreach ($name in $names) {
    $path = Join-Path $fixtures $name
    [IO.File]::WriteAllBytes($path, ($png + [byte[]]@(0, 0, 0, [byte]$i)))
    $images += $path
    $i++
}
$cases = @(
    [pscustomobject]@{ Address='launch-one'; Images=@($images[0]); Model='model-one'; Effort='high'; Profile='profile-one'; Role='worker'; Session='session-one' },
    [pscustomobject]@{ Address='launch-two'; Images=@($images[0],$images[1]); Model='model-two'; Effort='medium'; Profile='profile-two'; Role='orchestrator'; Session='session-two' },
    [pscustomobject]@{ Address='launch-four'; Images=@($images[0],$images[1],$images[2],$images[3]); Model='model-four'; Effort='low'; Profile='profile-four'; Role='worker'; Session='session-four' }
)
$results = @()
foreach ($case in $cases) {
    Assert-LaunchSeams
    $taskFile = Join-Path $lab ($case.Address + '-task.md')
    [IO.File]::WriteAllText($taskFile, ('task for ' + $case.Address), (New-Object Text.UTF8Encoding($false)))
    $result = Invoke-OrchThreadCodex -Root $root -Name $case.Address -TaskFile $taskFile -Lab $lab `
        -TimeoutSec 120 -MessageId ($case.Address + '-message') -SessionId $case.Session -Model $case.Model `
        -Effort $case.Effort -ProfileId $case.Profile -Role $case.Role -Address $case.Address -Attachments $case.Images
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    $capturePath = Join-Path $captureDir ($case.Address + '.json')
    while (-not [IO.File]::Exists($capturePath) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 100 }
    $capture = $null
    if ([IO.File]::Exists($capturePath)) { $capture = ConvertFrom-Json ([IO.File]::ReadAllText($capturePath, [Text.Encoding]::UTF8)) }
    $results += [pscustomobject]@{ Case=$case; Result=$result; Capture=$capture; TaskFile=$taskFile }
    $expected = @($case.Images)
    $ok = $null -ne $capture -and [int]$result.pid -gt 0 -and -not [string]::IsNullOrWhiteSpace([string]$result.startedLowerBoundUtc) -and
        [string]$capture.address -eq $case.Address -and [string]$capture.role -eq $case.Role -and
        [string]$capture.model -eq $case.Model -and [string]$capture.effort -eq $case.Effort -and
        [string]$capture.profileId -eq $case.Profile -and [string]$capture.sessionId -eq $case.Session -and
        [string]$capture.taskFile -eq $taskFile -and [string]$capture.labRoot -eq $lab -and [string]$capture.workDir -eq $lab -and
        [string]$capture.cwd -eq $lab -and @($capture.image).Count -eq $expected.Count -and -not [bool]$capture.dollarSentinel -and
        -not [bool]$capture.backtickSentinel
    for ($j = 0; $j -lt $expected.Count; $j++) {
        if ([string]$capture.image[$j] -cne [string]$expected[$j]) { $ok = $false }
    }
    Check ('encoded launch preserves ' + $expected.Count + ' literal image path(s) and all launch metadata') $ok `
        ('capture=' + $(if($capture){ConvertTo-Json $capture -Compress}else{'missing'}))
    if ($case.Address -eq 'launch-one') {
        Check 'Unicode path contains the intended U+96EA character' ($null -ne $capture -and [string]$capture.image[0].Contains($snow))
    }
}
$beforeControl = $script:calls
$script:allowStart = $false
$bad = ('bad' + [char]1 + '.png')
$badError = ''
try {
    $null = Invoke-OrchThreadCodex -Root $root -Name 'launch-control' -TaskFile (Join-Path $lab 'control-task.md') `
        -Lab $lab -MessageId 'launch-control-message' -Attachments @($bad)
} catch { $badError = [string]$_.Exception.Message }
Check 'Windows-invalid control image path is refused before Start-Process' `
    ($badError -match 'invalid control character' -and $script:calls -eq $beforeControl -and
     -not [IO.File]::Exists((Join-Path $captureDir 'launch-control.json')))

$sentinelDollar = Join-Path $lab 'injected-dollar.txt'
$sentinelBacktick = Join-Path $lab 'injected-backtick.txt'
Check 'no shell sentinel file was created by literal image values' `
    (-not [IO.File]::Exists($sentinelDollar) -and -not [IO.File]::Exists($sentinelBacktick))
Check 'exactly three valid fake provider launches and zero unexpected/HTTP tripwires' `
    ($script:calls -eq 3 -and $script:startAttempts -eq 0 -and $script:httpAttempts -eq 0 -and
     @(Get-ChildItem -LiteralPath $captureDir -Filter '*.json' -File).Count -eq 3)
Write-Host "image handoff launch: passes=$($script:passes) failures=$($script:failures) calls=$($script:calls) starts=$($script:startAttempts) http=$($script:httpAttempts) Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
