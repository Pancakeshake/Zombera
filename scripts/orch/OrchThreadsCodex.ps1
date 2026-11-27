# OrchThreadsCodex.ps1 - the Codex route and its replaceable launcher seam.
# Reuses scripts/agents/Invoke-Codex.ps1; never runs the real model under tests.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:New-OrchDispatchNeverStartedError)) { . (Join-Path $PSScriptRoot 'OrchDispatchJournal.ps1') }
if (-not (Test-Path function:ConvertTo-OrchThreadProcessArg)) {
    function ConvertTo-OrchThreadProcessArg {
        param([string] $Value)
        if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }
        return $Value
    }
}
if (-not (Test-Path function:Get-OrchChatProcessCreationIdentity)) { . (Join-Path $PSScriptRoot 'OrchChatOps.ps1') }
if (-not (Test-Path function:Assert-OrchTestProviderExecutor)) { . (Join-Path $PSScriptRoot 'OrchTestProviderGuard.ps1') }

function Get-OrchThreadCodexBridgePath {
    param([string] $Root)
    if (Test-OrchUnderTestState $Root) {
        if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_THREAD_CODEX_LAUNCHER)) {
            return $env:ORCH_TEST_THREAD_CODEX_LAUNCHER
        }
        # A test-state root must never fall back to the real Codex bridge.
        return ''
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_THREAD_CODEX_BRIDGE_PATH)) { return $env:ORCH_THREAD_CODEX_BRIDGE_PATH }
    $repo = if (-not [string]::IsNullOrWhiteSpace($env:ORCH_REPO_ROOT)) { $env:ORCH_REPO_ROOT } else { 'A:\Zombera' }
    return (Join-Path $repo 'scripts\agents\Invoke-Codex.ps1')
}

function ConvertTo-OrchThreadCodexLiteral {
    param([string] $Value)
    return ("'" + ([string]$Value).Replace("'", "''") + "'")
}

# -File cannot bind a repeated named parameter, so attachments use one typed array
# inside an UTF16LE encoded script. Every value remains a single-quoted literal.
function New-OrchThreadCodexEncodedCommand {
    param([string] $Bridge, [string] $TaskFile, [string] $Lab, [int] $TimeoutSec, [string] $Role,
        [string] $Model, [string] $Effort, [string] $ProfileId, [string] $Address, [string] $SessionId,
        [string] $Tier = 'mechanical', [string[]] $Images = @())
    $parts = @('& ' + (ConvertTo-OrchThreadCodexLiteral $Bridge),
        '-TaskFile ' + (ConvertTo-OrchThreadCodexLiteral $TaskFile),
        '-LabRoot ' + (ConvertTo-OrchThreadCodexLiteral $Lab),
        '-WorkDir ' + (ConvertTo-OrchThreadCodexLiteral $Lab),
        '-TimeoutSec ' + [string]$TimeoutSec, '-ResultJson',
        '-Role ' + (ConvertTo-OrchThreadCodexLiteral $Role))
    # Mechanical is the bridge default, so only a design run needs the flag.
    if ($Tier -ne 'mechanical') { $parts += '-Tier ' + (ConvertTo-OrchThreadCodexLiteral $Tier) }
    if (-not [string]::IsNullOrWhiteSpace($Model)) { $parts += '-Model ' + (ConvertTo-OrchThreadCodexLiteral $Model) }
    if (-not [string]::IsNullOrWhiteSpace($Effort)) { $parts += '-ReasoningEffort ' + (ConvertTo-OrchThreadCodexLiteral $Effort) }
    if (-not [string]::IsNullOrWhiteSpace($ProfileId)) { $parts += '-ProfileId ' + (ConvertTo-OrchThreadCodexLiteral $ProfileId) }
    if (-not [string]::IsNullOrWhiteSpace($Address)) { $parts += '-Address ' + (ConvertTo-OrchThreadCodexLiteral $Address) }
    $imageLiteral = '@(' + ((@($Images | ForEach-Object { ConvertTo-OrchThreadCodexLiteral ([string]$_) })) -join ',') + ')'
    $parts += '-Image ' + $imageLiteral
    if (-not [string]::IsNullOrWhiteSpace($SessionId)) { $parts += '-SessionId ' + (ConvertTo-OrchThreadCodexLiteral $SessionId) }
    $scriptText = ($parts -join ' ')
    return ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($scriptText)))
}

# Async launcher, same pending/collection shape as the DeepSeek route. The recorded
# lower bound is captured BEFORE Start-Process and is the only creation guard used later.
function Invoke-OrchThreadCodex {
    param(
        [string] $Root, [string] $Name, [string] $TaskFile, [string] $Lab,
        [int] $TimeoutSec = 3600, [string] $MessageId = '', [string] $SessionId = '',
        [string] $Model = '', [string] $Effort = '', [string] $ProfileId = '',
        [ValidateSet('mechanical','design')][string] $Tier = 'mechanical',
        [ValidateSet('orchestrator','worker')][string] $Role = 'orchestrator',
        [string] $Address = '', [string[]] $Attachments = @()
    )
    if ([string]::IsNullOrWhiteSpace($Lab)) { New-OrchDispatchNeverStartedError 'chat: Codex route needs a lab' }
    try { if (-not [IO.Directory]::Exists($Lab)) { $null = [IO.Directory]::CreateDirectory($Lab) } }
    catch { New-OrchDispatchNeverStartedError 'chat: the Codex lab directory could not be created' }
    if ((Test-OrchUnderTestState $Root) -and [string]::IsNullOrWhiteSpace($env:ORCH_TEST_THREAD_CODEX_LAUNCHER)) {
        New-OrchDispatchNeverStartedError 'chat: no Codex launcher seam is set under test-state'
    }
    $bridge = Get-OrchThreadCodexBridgePath $Root
    $null = Assert-OrchTestProviderExecutor -Root $Root -Provider 'Codex' -ExecutorPath $bridge
    if ([string]::IsNullOrWhiteSpace($bridge) -or -not [IO.File]::Exists($bridge)) {
        New-OrchDispatchNeverStartedError 'chat: the Codex launcher is not available'
    }
    $dir = Get-OrchThreadDir $Root $Name
    try { if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) } }
    catch { New-OrchDispatchNeverStartedError 'chat: the thread directory could not be created' }
    if ([string]::IsNullOrWhiteSpace($MessageId)) { $MessageId = New-OrchThreadId }
    $outPath = Join-Path $dir ('.run-' + $MessageId + '.out.txt')
    $errPath = Join-Path $dir ('.run-' + $MessageId + '.err.txt')
    foreach ($p in @($outPath, $errPath)) {
        if ([IO.File]::Exists($p)) { New-OrchDispatchNeverStartedError 'chat: prior run output exists; refusing to overwrite it' }
    }
    $attachmentList = @($Attachments)
    foreach ($value in @($bridge, $TaskFile, $Lab) + @($attachmentList)) {
        if ([string]$value -match '[\x00-\x1F\x7F]') {
            New-OrchDispatchNeverStartedError 'chat: a Codex path contains an invalid control character'
        }
    }
    foreach ($attachment in $attachmentList) {
        if (-not [IO.File]::Exists([string]$attachment)) { throw 'chat: an attached image is no longer available' }
    }
    if ($attachmentList.Count -gt 0) {
        $encoded = New-OrchThreadCodexEncodedCommand -Bridge $bridge -TaskFile $TaskFile -Lab $Lab `
            -TimeoutSec $TimeoutSec -Role $Role -Tier $Tier -Model $Model -Effort $Effort -ProfileId $ProfileId `
            -Address $Address -SessionId $SessionId -Images $attachmentList
        $hostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded)
    } else {
        $hostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bridge,
            '-TaskFile', $TaskFile, '-LabRoot', $Lab, '-WorkDir', $Lab, '-TimeoutSec', [string]$TimeoutSec,
            '-ResultJson', '-Role', $Role)
        if ($Tier -ne 'mechanical') { $hostArgs += @('-Tier', $Tier) }
        if (-not [string]::IsNullOrWhiteSpace($Model)) { $hostArgs += @('-Model', $Model) }
        if (-not [string]::IsNullOrWhiteSpace($Effort)) { $hostArgs += @('-ReasoningEffort', $Effort) }
        if (-not [string]::IsNullOrWhiteSpace($ProfileId)) { $hostArgs += @('-ProfileId', $ProfileId) }
        if (-not [string]::IsNullOrWhiteSpace($Address)) { $hostArgs += @('-Address', $Address) }
        if (-not [string]::IsNullOrWhiteSpace($SessionId)) { $hostArgs += @('-SessionId', $SessionId) }
    }
    $quoted = ($hostArgs | ForEach-Object { ConvertTo-OrchThreadProcessArg ([string]$_) }) -join ' '
    $startedLowerBound = [DateTime]::UtcNow
    $hostExe = Join-Path $PSHOME 'powershell.exe'
    if (-not [IO.File]::Exists($hostExe)) {
        try { $hostExe = [string](Get-Command powershell.exe -ErrorAction Stop).Source }
        catch { New-OrchDispatchNeverStartedError 'chat: no PowerShell host was found for the Codex launcher' }
    }
    $p = Start-Process -FilePath $hostExe -ArgumentList $quoted `
        -WorkingDirectory $Lab -PassThru -WindowStyle Hidden -RedirectStandardOutput $outPath -RedirectStandardError $errPath
    if ($null -eq $p -or [int]$p.Id -le 0) { throw 'chat: the Codex launcher did not start' }
    $identity = $null
    try { $identity = Get-OrchChatProcessCreationIdentity -ProcId ([int]$p.Id) } catch { $identity = $null }
    return [pscustomobject]@{
        ok = $true; pid = [int]$p.Id; stdoutPath = $outPath; stderrPath = $errPath
        taskFile = $TaskFile; lab = $Lab; startedUtc = (New-OrchThreadUtc)
        startedLowerBoundUtc = $startedLowerBound.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
        processCreationUtc = [string]$identity.creationUtc; processStartTicks = [string]$identity.startTicks; processExpectedPath = [string]$TaskFile
        processMarker = [IO.Path]::GetFileName($bridge); bridge = $bridge; provider = 'codex'
        model = $Model; effort = $Effort; profileId = $ProfileId; role = $Role; address = $Address
    }
}

# Tests can point the bridge at a fake; this proves which exact file was selected.
function Get-OrchThreadCodexLaunchInfo {
    param([string] $Root)
    $bridge = Get-OrchThreadCodexBridgePath $Root
    return [pscustomobject]@{ path = $bridge; exists = (-not [string]::IsNullOrWhiteSpace($bridge) -and [IO.File]::Exists($bridge)) }
}
