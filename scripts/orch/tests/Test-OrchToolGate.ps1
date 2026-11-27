# Focused tests for the real non-exiting orch gate verdict. No Unity, Blender, MCP,
# or CLI call is made. The fixture store lives under this lab's gitignored test-state.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchToolGate.ps1')
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
. (Join-Path $PSScriptRoot '..\tools\OrchToolStreamCapture.ps1')

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$testStateRoot = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state'))
$caseRoot = [IO.Path]::GetFullPath((Join-Path $testStateRoot ('orch-tools-gate-' + [guid]::NewGuid().ToString('N'))))
if (-not $caseRoot.StartsWith($testStateRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to run outside the lab test-state: $caseRoot"
}
$script:Failed = 0

function Assert-OrchGateTest {
    param([bool] $Condition, [string] $Message)
    if ($Condition) {
        Write-Output "ok - $Message"
    }
    else {
        Write-Output "FAIL - $Message"
        $script:Failed++
    }
}

function Invoke-OrchGateAdapter {
    param([string] $AdapterPath, [string[]] $Arguments)
    $out = & powershell.exe -NoProfile -NonInteractive -File $AdapterPath @Arguments 2>&1
    $code = $LASTEXITCODE
    $text = (@($out) | ForEach-Object { [string]$_ }) -join "`n"
    $payload = $null
    try { $payload = $text | ConvertFrom-Json } catch { }
    return [pscustomobject]@{ Code = $code; Text = $text; Payload = $payload }
}

function Get-OrchGateFileCount {
    param([string] $Root)
    if (-not [IO.Directory]::Exists($Root)) { return 0 }
    return @(Get-ChildItem -LiteralPath $Root -Recurse -File -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -notmatch '\\node_modules\\' }).Count
}

function Write-OrchGateEvents {
    param([string] $Root, [object[]] $Events)
    $null = [IO.Directory]::CreateDirectory($Root)
    $lines = @($Events | ForEach-Object { $_ | ConvertTo-Json -Compress -Depth 8 })
    $text = ($lines -join "`n") + "`n"
    [IO.File]::WriteAllText((Join-Path $Root 'events.jsonl'), $text, (New-Object System.Text.UTF8Encoding($false)))
}

function New-OrchGateBookEvent {
    param([int] $Seq, [string] $Id, [string] $Kind = 'editor')
    return @{
        seq = $Seq; utc = '2026-01-01T00:00:00.000Z'; actor = 'lab-test'; cmd = 'queue.book'
        id = $Id; owner = 'lab-test'; kind = $Kind; booking = 'gate-fixture'
    }
}

function New-OrchGateGoEvent {
    param([int] $Seq, [string] $Id)
    return @{
        seq = $Seq; utc = '2026-01-01T00:00:01.000Z'; actor = 'lab-test'; cmd = 'queue.go'; id = $Id
    }
}

function New-OrchGateHoldEvent {
    param([int] $Seq, [string] $Name)
    return @{
        seq = $Seq; utc = '2026-01-01T00:00:02.000Z'; actor = 'lab-test'; cmd = 'hold.set'
        name = $Name; reason = 'fixture hold'
    }
}

function New-OrchGateClearEvent {
    param([int] $Seq, [string] $Name)
    return @{
        seq = $Seq; utc = '2026-01-01T00:00:03.000Z'; actor = 'lab-test'; cmd = 'hold.clear'; name = $Name
    }
}

try {
    $smallBytes = [Text.Encoding]::UTF8.GetBytes('{"ok":true}')
    $smallStream = New-Object IO.MemoryStream
    $smallStream.Write($smallBytes, 0, $smallBytes.Length)
    $smallStream.Position = 0
    $smallTask = Start-OrchToolBoundedStreamRead -Stream $smallStream -Limit 1024
    $null = $smallTask.Wait(5000)
    $smallResult = $smallTask.Result
    Assert-OrchGateTest ($smallResult.Bytes.Length -eq $smallBytes.Length) 'bounded capture retains small output'
    Assert-OrchGateTest (-not $smallResult.Overflow) 'bounded capture does not flag small output'
    $smallStream.Dispose()

    $largeBytes = New-Object byte[] 4096
    for ($i = 0; $i -lt $largeBytes.Length; $i++) { $largeBytes[$i] = 65 }
    $largeStream = New-Object IO.MemoryStream
    $largeStream.Write($largeBytes, 0, $largeBytes.Length)
    $largeStream.Position = 0
    $largeTask = Start-OrchToolBoundedStreamRead -Stream $largeStream -Limit 1024
    $null = $largeTask.Wait(5000)
    $largeResult = $largeTask.Result
    Assert-OrchGateTest ($largeResult.Bytes.Length -eq 1024) 'bounded capture retains at most the limit'
    Assert-OrchGateTest ($largeResult.Overflow) 'bounded capture flags overflow'
    Assert-OrchGateTest ($largeResult.TotalBytes -eq 4096) 'bounded capture drains all bytes'
    $largeStream.Dispose()

    $missingRoot = Join-Path $caseRoot 'missing'
    $missing = Get-OrchToolGateVerdict -StateRoot $missingRoot -Slot 'slot-1'
    Assert-OrchGateTest (-not $missing.ok) 'missing store is denied'
    Assert-OrchGateTest ($missing.code -eq 'gate-missing') 'missing store reports gate-missing'

    $liveRoot = Join-Path $caseRoot 'held-slot'
    Write-OrchGateEvents -Root $liveRoot -Events @(
        (New-OrchGateBookEvent -Seq 1 -Id 'slot-1'),
        (New-OrchGateGoEvent -Seq 2 -Id 'slot-1')
    )
    $allowed = Get-OrchToolGateVerdict -StateRoot $liveRoot -Slot 'slot-1'
    Assert-OrchGateTest ($allowed.ok) 'owned editor holder with no holds is allowed'
    Assert-OrchGateTest ($allowed.holder.id -eq 'slot-1') 'verdict reports the holder id'
    Assert-OrchGateTest ($allowed.holds.Count -eq 0) 'verdict reports no holds'

    $wrongSlot = Get-OrchToolGateVerdict -StateRoot $liveRoot -Slot 'slot-2'
    Assert-OrchGateTest (-not $wrongSlot.ok) 'non-holder slot is denied'
    Assert-OrchGateTest ($wrongSlot.code -eq 'slot-not-holder') 'non-holder reports slot-not-holder'

    $emptySlot = Get-OrchToolGateVerdict -StateRoot $liveRoot -Slot ''
    Assert-OrchGateTest (-not $emptySlot.ok) 'empty slot is denied'
    Assert-OrchGateTest ($emptySlot.code -eq 'slot-required') 'empty slot reports slot-required'

    Write-OrchGateEvents -Root $liveRoot -Events @(
        (New-OrchGateBookEvent -Seq 1 -Id 'slot-1'),
        (New-OrchGateGoEvent -Seq 2 -Id 'slot-1'),
        (New-OrchGateHoldEvent -Seq 3 -Name 'editor')
    )
    $held = Get-OrchToolGateVerdict -StateRoot $liveRoot -Slot 'slot-1'
    Assert-OrchGateTest (-not $held.ok) 'any active hold is denied'
    Assert-OrchGateTest ($held.code -eq 'gate-held') 'active hold reports gate-held'
    Assert-OrchGateTest ($held.holds.Count -eq 1) 'verdict lists the active hold'

    Write-OrchGateEvents -Root $liveRoot -Events @(
        (New-OrchGateBookEvent -Seq 1 -Id 'slot-1'),
        (New-OrchGateGoEvent -Seq 2 -Id 'slot-1'),
        (New-OrchGateHoldEvent -Seq 3 -Name 'editor'),
        (New-OrchGateClearEvent -Seq 4 -Name 'editor')
    )
    $cleared = Get-OrchToolGateVerdict -StateRoot $liveRoot -Slot 'slot-1'
    Assert-OrchGateTest ($cleared.ok) 'cleared hold is allowed again'

    # --- adapter runtime root, gate, timeout identity and privacy ---
    $adapterPath = Join-Path $PSScriptRoot '..\tools\Invoke-OrchUnityTool.ps1'
    $fakeCli = Join-Path $PSScriptRoot '..\tools\test\fake-unity-cli.cmd'
    $fakeJs = Join-Path $PSScriptRoot '..\tools\test\fake-unity-cli.mjs'
    $runtimeRoot = [IO.Path]::GetFullPath((Join-Path $labRoot ('runtime\gate-test-' + [guid]::NewGuid().ToString('N'))))
    $inputsRoot = Join-Path $runtimeRoot 'artifacts\orch\tools\inputs'
    $null = [IO.Directory]::CreateDirectory($inputsRoot)
    $argsFile = Join-Path $inputsRoot ('gate-test-' + [guid]::NewGuid().ToString('N') + '.json')
    [IO.File]::WriteAllText($argsFile, '{"nothing":"probe"}', (New-Object System.Text.UTF8Encoding($false)))

    $codeRoot = Join-Path $labRoot 'scripts\orch\tools'
    $oldArtifactsRoot = Join-Path $labRoot 'artifacts'
    $codeBefore = Get-OrchGateFileCount $codeRoot
    $oldBefore = Get-OrchGateFileCount $oldArtifactsRoot

    $savedCli = $env:ORCH_TOOLS_UNITY_CLI
    $savedNode = $env:ORCH_TOOLS_UNITY_CLI_NODE
    $savedScript = $env:ORCH_TOOLS_UNITY_CLI_SCRIPT
    $savedCallLog = $env:FAKE_CLI_CALL_LOG
    $savedMarker = $env:FAKE_CLI_CHILD_FILE
    $savedSecret = $env:FAKE_CLI_SECRET
    $savedStopLog = $env:ORCH_TOOLS_STOP_LOG
    $savedMode = $env:FAKE_CLI_MODE
    $savedStreamLog = $env:ORCH_TOOLS_STREAM_LOG
    $savedArgvLog = $env:FAKE_CLI_ARGV_LOG
    $markers = @()
    try {
        $gate = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'gate', '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', $runtimeRoot
        )
        Assert-OrchGateTest ($gate.Code -eq 0) 'adapter gate action exits 0 for the holder'
        Assert-OrchGateTest ($gate.Payload.ok -eq $true) 'adapter gate action returns ok'

        $denied = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'invoke', '-ToolName', 'editor-application-get-state', '-ArgsFile', $argsFile,
            '-Slot', 'slot-2', '-StateRoot', $liveRoot, '-RuntimeRoot', $runtimeRoot
        )
        Assert-OrchGateTest ($denied.Code -eq 6) 'adapter invoke with a non-holder slot exits 6'
        Assert-OrchGateTest ($denied.Payload.code -eq 'slot-not-holder') 'adapter invoke returns the concrete gate code'
        Assert-OrchGateTest (-not $denied.Text.Contains($liveRoot)) 'adapter failure does not expose the store path'

        $outside = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'gate', '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', 'A:\Zombera\artifacts\orch'
        )
        Assert-OrchGateTest ($outside.Code -eq 6) 'live-path runtime root is rejected'
        Assert-OrchGateTest ($outside.Payload.code -eq 'runtime-root-untrusted') 'live-path runtime root reports untrusted'

        $relative = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'gate', '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', '.\runtime'
        )
        Assert-OrchGateTest ($relative.Code -eq 6) 'relative runtime root is rejected'
        Assert-OrchGateTest ($relative.Payload.code -eq 'runtime-root-untrusted') 'relative runtime root reports untrusted'

        $codeRuntime = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'gate', '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', $codeRoot
        )
        Assert-OrchGateTest ($codeRuntime.Code -eq 6) 'code-root runtime root is rejected'
        Assert-OrchGateTest ($codeRuntime.Payload.code -eq 'runtime-root-untrusted') 'code-root runtime root reports untrusted'

        $codeSubdirRuntime = Join-Path $codeRoot ('forbidden-runtime-' + [guid]::NewGuid().ToString('N'))
        $codeSubdir = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'gate', '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', $codeSubdirRuntime
        )
        Assert-OrchGateTest ($codeSubdir.Code -eq 6) 'code-subdir runtime root is rejected'
        Assert-OrchGateTest ($codeSubdir.Payload.code -eq 'runtime-root-untrusted') 'code-subdir runtime root reports untrusted'
        Assert-OrchGateTest (-not (Test-Path $codeSubdirRuntime)) 'code-subdir runtime root was not created'

        $junction = Join-Path $testStateRoot ('reparse-' + [guid]::NewGuid().ToString('N'))
        try {
            $null = New-Item -ItemType Junction -Path $junction -Target $runtimeRoot -ErrorAction Stop
            $reparse = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
                '-Action', 'gate', '-Slot', 'slot-1', '-StateRoot', $liveRoot,
                '-RuntimeRoot', (Join-Path $junction 'nested')
            )
            Assert-OrchGateTest ($reparse.Code -eq 6) 'reparse-point runtime root is rejected'
            Assert-OrchGateTest ($reparse.Payload.code -eq 'runtime-root-untrusted') 'reparse runtime root reports untrusted'
        }
        catch {
            Assert-OrchGateTest $false 'reparse runtime root test could not run'
        }

        $env:ORCH_TOOLS_UNITY_CLI = $fakeCli
        $env:ORCH_TOOLS_UNITY_CLI_NODE = $null
        $env:ORCH_TOOLS_UNITY_CLI_SCRIPT = $null
        $callLog = Join-Path $runtimeRoot ('fake-calls-' + [guid]::NewGuid().ToString('N') + '.log')
        $marker = Join-Path $runtimeRoot ('fake-tree-' + [guid]::NewGuid().ToString('N') + '.json')
        $env:FAKE_CLI_CALL_LOG = $callLog
        $env:FAKE_CLI_CHILD_FILE = $marker
        $markers += $marker

        $empty = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'invoke', '-ToolName', 'editor-application-get-state', '-ArgsFile', $argsFile,
            '-StateRoot', $liveRoot, '-RuntimeRoot', $runtimeRoot
        )
        Assert-OrchGateTest ($empty.Code -eq 6) 'adapter invoke without a slot exits 6'
        Assert-OrchGateTest ($empty.Payload.code -eq 'slot-required') 'adapter invoke without a slot reports slot-required'
        Assert-OrchGateTest (-not (Test-Path $callLog)) 'adapter does not call the CLI without a slot'

        $stopLog1 = Join-Path $runtimeRoot ('stop-log-' + [guid]::NewGuid().ToString('N') + '.log')
        $env:ORCH_TOOLS_STOP_LOG = $stopLog1
        $timeout = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'invoke', '-ToolName', 'editor-application-get-state', '-ArgsFile', $argsFile,
            '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', $runtimeRoot, '-TimeoutMs', '4000'
        )
        Assert-OrchGateTest ($timeout.Code -eq 9) 'adapter timeout exits 9'
        Assert-OrchGateTest ($timeout.Payload.code -eq 'adapter-timeout') 'adapter timeout returns adapter-timeout'
        Assert-OrchGateTest ($timeout.Payload.message -match 'stopped \d+ process') 'timeout reports the house stop count'
        Assert-OrchGateTest (Test-Path $stopLog1) 'timeout called the creation-checked stop'
        Assert-OrchGateTest (Test-Path $marker) 'fake CLI started and recorded its process tree'
        Assert-OrchGateTest (Test-Path $argsFile) 'adapter retained the request input file'
        if (Test-Path $marker) {
            $tree = Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json
            Start-Sleep -Milliseconds 500
            $stillSelf = Get-Process -Id ([int]$tree.self) -ErrorAction SilentlyContinue
            $stillChild = Get-Process -Id ([int]$tree.child) -ErrorAction SilentlyContinue
            Assert-OrchGateTest ($null -eq $stillSelf) 'timeout stopped the fake CLI process'
            Assert-OrchGateTest ($null -eq $stillChild) 'timeout stopped the fake CLI child process'
        }

        $marker2 = Join-Path $runtimeRoot ('fake-tree-' + [guid]::NewGuid().ToString('N') + '.json')
        $callLog2 = Join-Path $runtimeRoot ('fake-calls-' + [guid]::NewGuid().ToString('N') + '.log')
        $stopLog2 = Join-Path $runtimeRoot ('stop-log-' + [guid]::NewGuid().ToString('N') + '.log')
        $env:FAKE_CLI_CHILD_FILE = $marker2
        $env:FAKE_CLI_CALL_LOG = $callLog2
        $env:ORCH_TOOLS_STOP_LOG = $stopLog2
        $markers += $marker2
        $noIdentity = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'invoke', '-ToolName', 'editor-application-get-state', '-ArgsFile', $argsFile,
            '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', $runtimeRoot,
            '-TimeoutMs', '4000', '-TestNoIdentity'
        )
        Assert-OrchGateTest ($noIdentity.Code -eq 9) 'missing-identity timeout exits 9'
        Assert-OrchGateTest ($noIdentity.Payload.code -eq 'adapter-timeout') 'missing-identity timeout returns adapter-timeout'
        Assert-OrchGateTest ($noIdentity.Payload.message -match 'no stop was attempted') 'missing identity refuses to stop'
        Assert-OrchGateTest (Test-Path $marker2) 'missing-identity fake CLI started'
        Assert-OrchGateTest (-not (Test-Path $stopLog2)) 'missing identity did not call the stop seam'
        if (Test-Path $marker2) {
            $tree2 = Get-Content -LiteralPath $marker2 -Raw | ConvertFrom-Json
            $expected = [datetime]::MinValue
            try { $expected = [datetime]::Parse([string]$tree2.selfStart) } catch { }
            $current2 = Get-Process -Id ([int]$tree2.self) -ErrorAction SilentlyContinue
            if ($null -ne $current2 -and $expected -ne [datetime]::MinValue) {
                $null = @(Stop-OrchProcessTree -RootId ([int]$tree2.self) -StartedAfter $expected)
                Start-Sleep -Milliseconds 500
                Assert-OrchGateTest ($null -eq (Get-Process -Id ([int]$tree2.self) -ErrorAction SilentlyContinue)) 'identity cleanup stopped the fake CLI'
                Assert-OrchGateTest ($null -eq (Get-Process -Id ([int]$tree2.child) -ErrorAction SilentlyContinue)) 'identity cleanup stopped the fake CLI child'
            }
        }

        $secret = 'FAKE_SECRET_MARKER_' + [guid]::NewGuid().ToString('N')
        $env:ORCH_TOOLS_UNITY_CLI_NODE = (Get-Command node -ErrorAction Stop).Source
        $env:ORCH_TOOLS_UNITY_CLI_SCRIPT = $fakeJs
        $env:FAKE_CLI_SECRET = $secret
        $env:FAKE_CLI_MODE = $null
        $env:ORCH_TOOLS_STREAM_LOG = $null
        $argvLog = Join-Path $runtimeRoot ('fake-argv-' + [guid]::NewGuid().ToString('N') + '.jsonl')
        $env:FAKE_CLI_ARGV_LOG = $argvLog
        $secretResult = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'invoke', '-ToolName', 'editor-application-get-state', '-ArgsFile', $argsFile,
            '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', $runtimeRoot, '-TimeoutMs', '4000'
        )
        Assert-OrchGateTest ($secretResult.Code -eq 8) 'secret failure exits 8'
        Assert-OrchGateTest ($secretResult.Payload.code -eq 'adapter-error') 'secret failure returns adapter-error'
        Assert-OrchGateTest ($secretResult.Payload.message -eq 'The configured Unity CLI exited with code 2.') 'secret failure message is generic'
        Assert-OrchGateTest (-not $secretResult.Text.Contains($secret)) 'secret marker is absent from the public failure'
        $argvRows = @(Get-Content -LiteralPath $argvLog | ForEach-Object { $_ | ConvertFrom-Json })
        $candidateProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
        Assert-OrchGateTest ($argvRows.Count -eq 2) 'fake CLI captured enable and read invocations'
        foreach ($expectedTool in @('tool-set-enabled-state', 'editor-application-get-state')) {
            $argvRow = @($argvRows | Where-Object { $_[1] -eq $expectedTool }) | Select-Object -First 1
            Assert-OrchGateTest ($null -ne $argvRow) "fake CLI captured $expectedTool"
            if ($null -ne $argvRow) {
                $pathIndex = [array]::IndexOf([string[]]$argvRow, '--path')
                $rawIndex = [array]::IndexOf([string[]]$argvRow, '--raw')
                $inputIndex = [array]::IndexOf([string[]]$argvRow, '--input-file')
                Assert-OrchGateTest ($argvRow[0] -eq 'run-tool' -and $pathIndex -ge 0 -and $argvRow[$pathIndex + 1] -eq $candidateProject -and @($argvRow | Where-Object { $_ -eq '--path' }).Count -eq 1) "$expectedTool pins the adapter project root without a client override"
                Assert-OrchGateTest ($rawIndex -ge 0 -and @($argvRow | Where-Object { $_ -eq '--raw' }).Count -eq 1) "$expectedTool requests raw JSON output"
                Assert-OrchGateTest ($inputIndex -ge 0 -and $argvRow[$inputIndex + 1].StartsWith($runtimeRoot, [StringComparison]::OrdinalIgnoreCase)) "$expectedTool keeps input file under runtime"
            }
        }

        $streamLogOut = Join-Path $runtimeRoot ('stream-log-' + [guid]::NewGuid().ToString('N') + '-out.jsonl')
        $env:FAKE_CLI_MODE = 'oversize-stdout'
        $env:ORCH_TOOLS_STREAM_LOG = $streamLogOut
        $oversizeOut = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'invoke', '-ToolName', 'editor-application-get-state', '-ArgsFile', $argsFile,
            '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', $runtimeRoot, '-TimeoutMs', '8000'
        )
        Assert-OrchGateTest ($oversizeOut.Code -eq 8) 'oversized stdout exits 8'
        Assert-OrchGateTest ($oversizeOut.Payload.code -eq 'adapter-output-too-large') 'oversized stdout reports adapter-output-too-large'
        Assert-OrchGateTest ($oversizeOut.Payload.message -eq 'The configured Unity CLI output exceeded the bounded stream limit.') 'oversized stdout message is generic'
        Assert-OrchGateTest (-not $oversizeOut.Text.Contains($secret)) 'oversized stdout does not leak the secret'
        Assert-OrchGateTest (Test-Path $streamLogOut) 'oversized stdout stream audit exists'
        if (Test-Path $streamLogOut) {
            $logLines = @(Get-Content -LiteralPath $streamLogOut)
            $logOut = $logLines[$logLines.Count - 1] | ConvertFrom-Json
            Assert-OrchGateTest ($logOut.stdoutOverflow -eq $true) 'oversized stdout overflow is flagged'
            Assert-OrchGateTest ($logOut.stdoutBytes -le $OrchToolMaxStreamBytes) 'oversized stdout retained bytes are bounded'
            Assert-OrchGateTest ($logOut.stdoutTotal -gt $OrchToolMaxStreamBytes) 'oversized stdout was fully drained'
            Assert-OrchGateTest ($logOut.stderrBytes -le $OrchToolMaxStreamBytes) 'oversized stdout stderr retained bytes are bounded'
            Assert-OrchGateTest (-not ((Get-Content -LiteralPath $streamLogOut -Raw).Contains($secret))) 'stream audit has no secret'
        }

        $streamLogErr = Join-Path $runtimeRoot ('stream-log-' + [guid]::NewGuid().ToString('N') + '-err.jsonl')
        $env:FAKE_CLI_MODE = 'oversize-stderr'
        $env:ORCH_TOOLS_STREAM_LOG = $streamLogErr
        $oversizeErr = Invoke-OrchGateAdapter -AdapterPath $adapterPath -Arguments @(
            '-Action', 'invoke', '-ToolName', 'editor-application-get-state', '-ArgsFile', $argsFile,
            '-Slot', 'slot-1', '-StateRoot', $liveRoot, '-RuntimeRoot', $runtimeRoot, '-TimeoutMs', '8000'
        )
        Assert-OrchGateTest ($oversizeErr.Code -eq 8) 'oversized stderr exits 8'
        Assert-OrchGateTest ($oversizeErr.Payload.code -eq 'adapter-output-too-large') 'oversized stderr reports adapter-output-too-large'
        Assert-OrchGateTest ($oversizeErr.Payload.message -eq 'The configured Unity CLI output exceeded the bounded stream limit.') 'oversized stderr message is generic'
        Assert-OrchGateTest (-not $oversizeErr.Text.Contains($secret)) 'oversized stderr does not leak the secret'
        Assert-OrchGateTest (Test-Path $streamLogErr) 'oversized stderr stream audit exists'
        if (Test-Path $streamLogErr) {
            $logLines = @(Get-Content -LiteralPath $streamLogErr)
            $logErr = $logLines[$logLines.Count - 1] | ConvertFrom-Json
            Assert-OrchGateTest ($logErr.stderrOverflow -eq $true) 'oversized stderr overflow is flagged'
            Assert-OrchGateTest ($logErr.stderrBytes -le $OrchToolMaxStreamBytes) 'oversized stderr retained bytes are bounded'
            Assert-OrchGateTest ($logErr.stderrTotal -gt $OrchToolMaxStreamBytes) 'oversized stderr was fully drained'
            Assert-OrchGateTest ($logErr.stdoutOverflow -eq $false) 'oversized stderr stdout did not overflow'
            Assert-OrchGateTest (-not ((Get-Content -LiteralPath $streamLogErr -Raw).Contains($secret))) 'stderr stream audit has no secret'
        }
    }
    finally {
        $env:ORCH_TOOLS_UNITY_CLI = $savedCli
        $env:ORCH_TOOLS_UNITY_CLI_NODE = $savedNode
        $env:ORCH_TOOLS_UNITY_CLI_SCRIPT = $savedScript
        $env:FAKE_CLI_CALL_LOG = $savedCallLog
        $env:FAKE_CLI_CHILD_FILE = $savedMarker
        $env:FAKE_CLI_SECRET = $savedSecret
        $env:ORCH_TOOLS_STOP_LOG = $savedStopLog
        $env:FAKE_CLI_MODE = $savedMode
        $env:ORCH_TOOLS_STREAM_LOG = $savedStreamLog
        $env:FAKE_CLI_ARGV_LOG = $savedArgvLog
        foreach ($markerPath in $markers) {
            if (-not (Test-Path $markerPath)) { continue }
            try {
                $tree = Get-Content -LiteralPath $markerPath -Raw | ConvertFrom-Json
                $current = Get-Process -Id ([int]$tree.self) -ErrorAction SilentlyContinue
                if ($null -ne $current -and -not [string]::IsNullOrWhiteSpace([string]$tree.selfStart)) {
                    $expected = [datetime]::MinValue
                    try { $expected = [datetime]::Parse([string]$tree.selfStart) } catch { }
                    if ($expected -ne [datetime]::MinValue -and [Math]::Abs(($current.StartTime - $expected).TotalSeconds) -lt 2) {
                        $null = @(Stop-OrchProcessTree -RootId ([int]$tree.self) -StartedAfter $expected)
                    }
                }
            }
            catch { }
        }
    }

    $codeAfter = Get-OrchGateFileCount $codeRoot
    $oldAfter = Get-OrchGateFileCount $oldArtifactsRoot
    Assert-OrchGateTest ($codeAfter -eq $codeBefore) 'no writes under the code root'
    Assert-OrchGateTest ($oldAfter -eq $oldBefore) 'no writes under the old lab artifacts root'
    Assert-OrchGateTest (Test-Path $argsFile) 'request input retained under runtime'
    Assert-OrchGateTest ($argsFile.StartsWith($runtimeRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) 'request input is under the runtime root'

    $commitRoot = Join-Path $caseRoot 'commit-slot'
    Write-OrchGateEvents -Root $commitRoot -Events @(
        (New-OrchGateBookEvent -Seq 1 -Id 'slot-commit' -Kind 'commit'),
        (New-OrchGateGoEvent -Seq 2 -Id 'slot-commit')
    )
    $commit = Get-OrchToolGateVerdict -StateRoot $commitRoot -Slot 'slot-commit'
    Assert-OrchGateTest (-not $commit.ok) 'non-editor booking kind is denied'
    Assert-OrchGateTest ($commit.code -eq 'slot-not-editor') 'non-editor kind reports slot-not-editor'
}
finally {
    if ([IO.Directory]::Exists($caseRoot)) {
        $check = [IO.Path]::GetFullPath($caseRoot)
        if ($check.StartsWith($testStateRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $check -Recurse -Force
        }
    }
}

if ($script:Failed -gt 0) {
    Write-Output "gate tests failed: $($script:Failed)"
    exit 1
}
Write-Output 'gate tests passed'
exit 0
