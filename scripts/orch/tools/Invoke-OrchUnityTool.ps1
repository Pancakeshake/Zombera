param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('gate', 'invoke')]
    [string] $Action,
    [string] $ToolName,
    [string] $ArgsFile,
    [string] $Slot,
    [string] $StateRoot,
    [string] $OrchRoot,
    [string] $RuntimeRoot,
    [ValidateRange(1000, 600000)]
    [int] $TimeoutMs = 120000,
    [switch] $TestNoIdentity
)

# Gated CLI adapter for the on-demand MCP gateway. Windows PowerShell 5.1.
# CodeRoot is read-only. All private request inputs live under the explicit
# RuntimeRoot; timeout stops use OrchProcessTree only after an exact creation
# identity is captured while the child handle is held. Failure text is generic.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\OrchToolGate.ps1')
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
. (Join-Path $PSScriptRoot 'OrchToolStreamCapture.ps1')

function Write-OrchToolJson {
    param($Value)
    [Console]::Out.Write(($Value | ConvertTo-Json -Compress -Depth 12))
}

function Exit-OrchToolJson {
    param($Value, [int] $Code)
    Write-OrchToolJson $Value
    exit $Code
}

function New-OrchToolError {
    param([string] $Code, [string] $Message, $Gate = $null)
    $value = [ordered]@{ ok = $false; code = $Code; message = $Message }
    if ($null -ne $Gate) { $value.gate = $Gate }
    return $value
}

function Test-OrchToolRuntimeSeparate {
    param([string] $RuntimeRoot)
    $full = [IO.Path]::GetFullPath($RuntimeRoot)
    $codeRoot = [IO.Path]::GetFullPath($PSScriptRoot)
    $codePrefix = $codeRoot.TrimEnd('\') + '\'
    $runtimePrefix = $full.TrimEnd('\') + '\'
    if ($full.Equals($codeRoot, [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if ($codeRoot.StartsWith($runtimePrefix, [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if ($full.StartsWith($codePrefix, [StringComparison]::OrdinalIgnoreCase)) { return $false }
    return $true
}

function Get-OrchToolInputsRoot {
    return [IO.Path]::Combine($RuntimeRoot, 'artifacts\orch\tools\inputs')
}

function Test-OrchToolArgsFile {
    param([string] $Path, [string] $InputsRoot)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    $full = [IO.Path]::GetFullPath($Path)
    $prefix = $InputsRoot.TrimEnd('\') + '\'
    if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if (-not (Test-OrchToolRuntimeRoot -RuntimeRoot $RuntimeRoot)) { return $false }
    return (Test-OrchToolNoReparseAncestors -Path $full -StopAt 'A:\')
}

# Windows command-line quoting for ProcessStartInfo.Arguments. Tool names and
# generated request paths are the only values used here.
function Quote-OrchToolArgument {
    param([string] $Value)
    if ($null -eq $Value) { return '""' }
    if ($Value -notmatch '[\s"]') { return $Value }
    $quoted = $Value -replace '(\\*)"', '$1$1\"'
    $quoted = $quoted -replace '(\\+)$', '$1$1'
    return '"' + $quoted + '"'
}

function Get-OrchToolProcessCreationTime {
    param([int] $ProcessId)
    try {
        $row = Get-CimInstance Win32_Process -Filter "ProcessId = $ProcessId" -ErrorAction Stop
        if ($null -eq $row) { return $null }
        $created = [datetime]$row.CreationDate
        if ($created -eq [datetime]::MinValue) { return $null }
        return $created
    }
    catch {
        return $null
    }
}

# Test-only bounded size audit: no raw bytes, just lengths/overflow flags. The
# path must be under the runtime root; production does not set this variable.
function Write-OrchToolStreamAudit {
    param([string] $Path, $OutResult, $ErrResult)
    if ([string]::IsNullOrWhiteSpace($Path)) { return }
    if (-not $Path.StartsWith($RuntimeRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { return }
    try {
        $line = [ordered]@{
            stdoutBytes    = [int]$OutResult.Bytes.Length
            stdoutOverflow = [bool]$OutResult.Overflow
            stdoutTotal    = [long]$OutResult.TotalBytes
            stderrBytes    = [int]$ErrResult.Bytes.Length
            stderrOverflow = [bool]$ErrResult.Overflow
            stderrTotal    = [long]$ErrResult.TotalBytes
        } | ConvertTo-Json -Compress
        [IO.File]::AppendAllText($Path, $line + "`n", (New-Object System.Text.UTF8Encoding($false)))
    }
    catch { }
}

# The only stop path. It refuses an unknown/MinValue creation identity and records
# a test-only marker when ORCH_TOOLS_STOP_LOG is set. No generic kill is used.
function Stop-OrchToolProcessTree {
    param([int] $RootId, [datetime] $StartedAfter)
    if ($StartedAfter -eq [datetime]::MinValue) { return @() }
    $stopLog = $env:ORCH_TOOLS_STOP_LOG
    if (-not [string]::IsNullOrWhiteSpace($stopLog) -and
        $stopLog.StartsWith($RuntimeRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
        try { [IO.File]::AppendAllText($stopLog, "$RootId`n", (New-Object System.Text.UTF8Encoding($false))) } catch { }
    }
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}

function Get-OrchToolCliInvocation {
    param([string] $ToolName, [string] $InputFile)
    $node = $env:ORCH_TOOLS_UNITY_CLI_NODE
    $script = $env:ORCH_TOOLS_UNITY_CLI_SCRIPT
    $hasNode = -not [string]::IsNullOrWhiteSpace($node)
    $hasScript = -not [string]::IsNullOrWhiteSpace($script)
    if ($hasNode -xor $hasScript) {
        return New-OrchToolError 'cli-config-invalid' 'The configured Unity CLI node/script pair is incomplete.'
    }
    $projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
    if (-not [IO.Directory]::Exists($projectRoot) -or
        -not (Test-OrchToolNoReparseAncestors -Path $projectRoot -StopAt 'A:\')) {
        return New-OrchToolError 'project-root-untrusted' 'The adapter project root failed the trusted-path check.'
    }
    $suffix = ' run-tool ' + (Quote-OrchToolArgument $ToolName) + ' --input-file ' +
        (Quote-OrchToolArgument $InputFile) + ' --path ' + (Quote-OrchToolArgument $projectRoot) + ' --raw'
    if ($hasNode) {
        if (-not [IO.Path]::IsPathRooted($node) -or -not [IO.Path]::IsPathRooted($script)) {
            return New-OrchToolError 'cli-config-invalid' 'The configured Unity CLI node/script paths must be absolute.'
        }
        if (-not [IO.File]::Exists($node) -or -not [IO.File]::Exists($script)) {
            return New-OrchToolError 'cli-config-invalid' 'The configured Unity CLI node/script path is missing.'
        }
        return [ordered]@{
            ok        = $true
            file      = $node
            arguments = (Quote-OrchToolArgument $script) + $suffix
        }
    }
    $cli = $env:ORCH_TOOLS_UNITY_CLI
    if ([string]::IsNullOrWhiteSpace($cli)) { $cli = 'unity-mcp-cli' }
    return [ordered]@{ ok = $true; file = $cli; arguments = $suffix.TrimStart() }
}

function Invoke-OrchToolCli {
    param([string] $ToolName, [string] $ArgsJson, [int] $TimeoutMs)
    $inputsRoot = Get-OrchToolInputsRoot
    if (-not (Test-OrchToolNoReparseAncestors -Path $inputsRoot -StopAt 'A:\' -AllowMissing)) {
        return New-OrchToolError 'runtime-root-untrusted' 'The runtime root failed the trusted-path check.'
    }
    try {
        $null = [IO.Directory]::CreateDirectory($inputsRoot)
    }
    catch {
        return New-OrchToolError 'input-write-failed' 'Could not create the private request directory.'
    }
    if (-not (Test-OrchToolNoReparseAncestors -Path $inputsRoot -StopAt 'A:\')) {
        return New-OrchToolError 'runtime-root-untrusted' 'The runtime root failed the trusted-path check.'
    }

    # Exclusive-create and retain: request inputs are private history, never overwritten
    # and never pruned by this adapter.
    $file = Join-Path $inputsRoot ([IO.Path]::GetRandomFileName() + '.json')
    try {
        $utf8 = New-Object System.Text.UTF8Encoding($false)
        $bytes = $utf8.GetBytes($ArgsJson)
        $stream = [IO.File]::Open($file, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        try { $stream.Write($bytes, 0, $bytes.Length); $stream.Flush($true) } finally { $stream.Dispose() }
    }
    catch {
        return New-OrchToolError 'input-write-failed' 'Could not create a private request input.'
    }
    if (-not (Test-OrchToolNoReparseAncestors -Path $file -StopAt 'A:\')) {
        return New-OrchToolError 'runtime-root-untrusted' 'The runtime root failed the trusted-path check.'
    }

    $invocation = Get-OrchToolCliInvocation -ToolName $ToolName -InputFile $file
    if (-not $invocation.ok) { return $invocation }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $invocation.file
    $psi.Arguments = $invocation.arguments
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $started = $false
    $identity = $null
    $identityCaptured = $false
    $stopped = @()
    $timedOut = $false
    $stdout = ''
    $overflow = $false
    $exitCode = -1
    try {
        try {
            $null = $proc.Start()
            $started = $true
            if (-not $TestNoIdentity) {
                $identity = Get-OrchToolProcessCreationTime -ProcessId $proc.Id
                $identityCaptured = ($null -ne $identity -and $identity -ne [datetime]::MinValue)
            }
            $outTask = Start-OrchToolBoundedStreamRead -Stream $proc.StandardOutput.BaseStream -Limit $OrchToolMaxStreamBytes
            $errTask = Start-OrchToolBoundedStreamRead -Stream $proc.StandardError.BaseStream -Limit $OrchToolMaxStreamBytes
            if (-not $proc.WaitForExit($TimeoutMs)) {
                $timedOut = $true
                if ($identityCaptured) {
                    $stopped = @(Stop-OrchToolProcessTree -RootId $proc.Id -StartedAfter $identity)
                    $null = $proc.WaitForExit(5000)
                }
            }
            if ($proc.HasExited) {
                $outClosed = $outTask.Wait(5000)
                $errClosed = $errTask.Wait(5000)
                if (-not $outClosed -or -not $errClosed) {
                    return New-OrchToolError 'adapter-stream-incomplete' 'The configured Unity CLI streams did not close.'
                }
                try {
                    $outResult = $outTask.Result
                    $errResult = $errTask.Result
                }
                catch {
                    return New-OrchToolError 'adapter-unavailable' 'The configured Unity CLI streams could not be read.'
                }
                Write-OrchToolStreamAudit -Path $env:ORCH_TOOLS_STREAM_LOG -OutResult $outResult -ErrResult $errResult
                $overflow = ([bool]$outResult.Overflow -or [bool]$errResult.Overflow)
                if (-not $overflow) { $stdout = [Text.Encoding]::UTF8.GetString($outResult.Bytes) }
                $exitCode = $proc.ExitCode
            }
        }
        catch {
            if ($started -and $identityCaptured) {
                try { if (-not $proc.HasExited) { $null = @(Stop-OrchToolProcessTree -RootId $proc.Id -StartedAfter $identity) } } catch { }
            }
            return New-OrchToolError 'adapter-unavailable' 'The configured Unity CLI could not be run.'
        }
        if ($timedOut) {
            if (-not $identityCaptured) {
                return New-OrchToolError 'adapter-timeout' 'The configured Unity CLI exceeded the timeout; process identity was unavailable, so no stop was attempted.'
            }
            return New-OrchToolError 'adapter-timeout' "The configured Unity CLI exceeded the timeout; stopped $($stopped.Count) process(es)."
        }
        if ($overflow) {
            return New-OrchToolError 'adapter-output-too-large' 'The configured Unity CLI output exceeded the bounded stream limit.'
        }
        if ($exitCode -ne 0) {
            return New-OrchToolError 'adapter-error' "The configured Unity CLI exited with code $exitCode."
        }
        try {
            $parsed = $stdout | ConvertFrom-Json
        }
        catch {
            return New-OrchToolError 'adapter-output-unparseable' 'The configured Unity CLI returned unreadable output.'
        }
        if ($null -eq $parsed) {
            return New-OrchToolError 'adapter-output-unparseable' 'The configured Unity CLI returned no JSON.'
        }
        return [ordered]@{ ok = $true; result = $parsed }
    }
    finally {
        $proc.Dispose()
    }
}

if (-not (Test-OrchToolRuntimeRoot -RuntimeRoot $RuntimeRoot -AllowMissing)) {
    Exit-OrchToolJson (New-OrchToolError 'runtime-root-untrusted' 'The runtime root failed the trusted-path check.') 6
}
if (-not (Test-OrchToolRuntimeSeparate -RuntimeRoot $RuntimeRoot)) {
    Exit-OrchToolJson (New-OrchToolError 'runtime-root-untrusted' 'The runtime root must be separate from the code root.') 6
}

$verdict = Get-OrchToolGateVerdict -StateRoot $StateRoot -OrchRoot $OrchRoot -Slot $Slot
if (-not $verdict.ok) {
    Exit-OrchToolJson (New-OrchToolError $verdict.code $verdict.message $verdict) 6
}
if ($Action -eq 'gate') {
    Exit-OrchToolJson ([ordered]@{ ok = $true; code = 'ok'; gate = $verdict }) 0
}

if ([string]::IsNullOrWhiteSpace($ToolName)) {
    Exit-OrchToolJson (New-OrchToolError 'tool-required' 'ToolName is required.') 2
}
try {
    $allowlist = @(Get-OrchToolAllowlist)
}
catch {
    Exit-OrchToolJson (New-OrchToolError 'catalog-unavailable' 'The tool catalog is unavailable.') 2
}
if ($allowlist -cnotcontains $ToolName) {
    Exit-OrchToolJson (New-OrchToolError 'tool-not-allowed' 'The requested tool is not in the unity-safe-reads allowlist.') 2
}
$inputsRoot = Get-OrchToolInputsRoot
if (-not (Test-OrchToolArgsFile -Path $ArgsFile -InputsRoot $inputsRoot)) {
    Exit-OrchToolJson (New-OrchToolError 'invalid-args-file' 'ArgsFile must be under the runtime inputs directory with no reparse ancestors.') 2
}
try {
    $argsText = [IO.File]::ReadAllText($ArgsFile)
    $parsedArgs = $argsText | ConvertFrom-Json
}
catch {
    Exit-OrchToolJson (New-OrchToolError 'invalid-args' 'ArgsFile is not valid JSON.') 2
}
if ($parsedArgs -isnot [pscustomobject]) {
    Exit-OrchToolJson (New-OrchToolError 'invalid-args' 'ArgsFile must contain a JSON object.') 2
}

# Enable only the requested safe tool. tool-set-enabled-state is an editor call and
# must pass the same gate immediately before it. Never disable anything.
$nameJson = ConvertTo-Json -InputObject $ToolName -Compress
$enableJson = '{"tools":[{"Name":' + $nameJson + ',"Enabled":true}],"includeLogs":false}'
$enableResult = Invoke-OrchToolCli -ToolName 'tool-set-enabled-state' -ArgsJson $enableJson -TimeoutMs $TimeoutMs
if (-not $enableResult.ok) {
    Exit-OrchToolJson (New-OrchToolError 'tool-enable-failed' 'The Unity adapter did not complete the requested tool enable.' $verdict) 7
}
$success = $enableResult.result.result.Success
$enabled = $false
if ($null -ne $success) {
    if ($success -is [System.Collections.IDictionary]) {
        if ($success.Contains($ToolName)) { $enabled = [bool]$success[$ToolName] }
    }
    else {
        $property = $success.PSObject.Properties[$ToolName]
        if ($null -ne $property) { $enabled = [bool]$property.Value }
    }
}
if (-not $enabled) {
    Exit-OrchToolJson (New-OrchToolError 'tool-enable-failed' 'The Unity adapter did not confirm the requested tool enabled.' $verdict) 7
}

# Re-check immediately before the actual editor read.
$verdict = Get-OrchToolGateVerdict -StateRoot $StateRoot -OrchRoot $OrchRoot -Slot $Slot
if (-not $verdict.ok) {
    Exit-OrchToolJson (New-OrchToolError $verdict.code $verdict.message $verdict) 6
}
$callResult = Invoke-OrchToolCli -ToolName $ToolName -ArgsJson $argsText -TimeoutMs $TimeoutMs
if (-not $callResult.ok) {
    $failureCode = 8
    if ($callResult.code -eq 'adapter-timeout') { $failureCode = 9 }
    Exit-OrchToolJson (New-OrchToolError $callResult.code $callResult.message $verdict) $failureCode
}
$enabledMap = [ordered]@{}
$enabledMap[$ToolName] = $true
Exit-OrchToolJson ([ordered]@{
    ok                  = $true
    code                = 'ok'
    result              = $callResult.result
    editorEnabled       = $enabledMap
    editorEnabledSource = 'tool-set-enabled-state'
}) 0
