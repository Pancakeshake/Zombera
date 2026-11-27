# OrchThreadsClaude.ps1 - the Claude route and its replaceable launcher seam.
# Windows PowerShell 5.1 only. The real claude.exe never runs under tests.

if (-not (Test-Path function:ConvertTo-OrchThreadProcessArg)) {
    function ConvertTo-OrchThreadProcessArg {
        param([string] $Value)
        if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }
        return $Value
    }
}
if (-not (Test-Path function:Stop-OrchProcessTree)) { . (Join-Path $PSScriptRoot 'OrchProcessTree.ps1') }
if (-not (Test-Path function:Assert-OrchTestProviderExecutor)) { . (Join-Path $PSScriptRoot 'OrchTestProviderGuard.ps1') }

function Get-OrchThreadClaudeExe {
    $cmd = Get-Command claude -ErrorAction SilentlyContinue
    if ($null -ne $cmd -and -not [string]::IsNullOrWhiteSpace([string]$cmd.Source)) { return [string]$cmd.Source }
    $fallback = 'C:\Users\codyc\.local\bin\claude.exe'
    if ([IO.File]::Exists($fallback)) { return $fallback }
    return 'claude'
}

function Get-OrchThreadClaudeEnabled {
    param([string] $Root)
    $path = Join-Path (Get-OrchThreadsRoot $Root) 'claude-route.json'
    if (-not [IO.File]::Exists($path)) { return $true }
    try { $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { return $true }
    if ($null -ne $obj -and $null -ne $obj.PSObject.Properties['enabled']) { return [bool]$obj.enabled }
    return $true
}

# Seam: tests replace the claude process with ORCH_TEST_THREAD_CLAUDE_LAUNCHER.
function Invoke-OrchThreadClaude {
    param([string] $Root, [string] $Name, [string] $Prompt, [string] $Cwd, [string] $SessionId,
        [string] $Model = '', [string] $Effort = '', [string] $ProfileId = '', [string] $Role = 'orchestrator', [string[]] $Attachments = @())
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $launchSessionId = [string]$SessionId
    if ([string]::IsNullOrWhiteSpace($launchSessionId)) { $launchSessionId = [guid]::NewGuid().ToString() }
    $fake = ''
    if ((Test-OrchUnderTestState $Root) -and -not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_THREAD_CLAUDE_LAUNCHER)) {
        $fake = $env:ORCH_TEST_THREAD_CLAUDE_LAUNCHER
    }
    $executor = if (-not [string]::IsNullOrWhiteSpace($fake)) { $fake } else { Get-OrchThreadClaudeExe }
    $null = Assert-OrchTestProviderExecutor -Root $Root -Provider 'Claude' -ExecutorPath $executor
    if (-not [string]::IsNullOrWhiteSpace($fake)) {
        $psi.FileName = Join-Path $PSHOME 'powershell.exe'
        $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $fake) |
            ForEach-Object { ConvertTo-OrchThreadProcessArg ([string]$_) }) -join ' '
        $psi.EnvironmentVariables['ORCH_THREAD_CLAUDE_SESSION'] = $launchSessionId
        $psi.EnvironmentVariables['ORCH_THREAD_CLAUDE_MODEL'] = [string]$Model
        $psi.EnvironmentVariables['ORCH_THREAD_CLAUDE_EFFORT'] = [string]$Effort
        $psi.EnvironmentVariables['ORCH_THREAD_CLAUDE_ROLE'] = [string]$Role
        $psi.EnvironmentVariables['ORCH_THREAD_CLAUDE_IMAGES'] = (@($Attachments) -join [IO.Path]::PathSeparator)
    } elseif (Test-OrchUnderTestState $Root) {
        return [pscustomobject]@{ ok = $false; exit = -1; stdout = ''; stderr = 'no Claude launcher seam is set under test-state'; timedOut = $false }
    } else {
        $psi.FileName = $executor
        $claudeArgs = @('-p', '--output-format', 'json')
        if (-not [string]::IsNullOrWhiteSpace($SessionId)) { $claudeArgs += @('--resume', $SessionId) }
        else { $claudeArgs += @('--session-id', $launchSessionId) }
        if (-not [string]::IsNullOrWhiteSpace($Model)) { $claudeArgs += @('--model', $Model) }
        if (-not [string]::IsNullOrWhiteSpace($Effort)) { $claudeArgs += @('--effort', $Effort) }
        foreach ($imagePath in @($Attachments)) {
            $imageDirectory = [IO.Path]::GetDirectoryName([string]$imagePath)
            if (-not [string]::IsNullOrWhiteSpace($imageDirectory)) { $claudeArgs += @('--add-dir', $imageDirectory) }
        }
        $psi.Arguments = ($claudeArgs | ForEach-Object { ConvertTo-OrchThreadProcessArg ([string]$_) }) -join ' '
    }
    $psi.WorkingDirectory = $Cwd
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    try { $null = $p.Start() }
    catch { return [pscustomobject]@{ ok = $false; exit = -1; stdout = ''; stderr = $_.Exception.Message; timedOut = $false } }
    $processCreationTime = $p.StartTime.ToUniversalTime()
    try {
        $p.StandardInput.Write($Prompt)
        $p.StandardInput.Close()
    } catch { }
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(1800000)
    if (-not $exited) {
        try { $null = Stop-OrchProcessTree -RootId $p.Id -StartedAfter $processCreationTime } catch { }
        try { $null = $p.WaitForExit(5000) } catch { }
    }
    $out = ''; $err = ''
    try { if ($outTask.Wait(5000)) { $out = $outTask.Result } } catch { }
    try { if ($errTask.Wait(5000)) { $err = $errTask.Result } } catch { }
    $exit = -1
    if ($p.HasExited) { $exit = [int]$p.ExitCode }
    return [pscustomobject]@{ ok = ($exited -and $exit -eq 0); exit = $exit; stdout = $out; stderr = $err; timedOut = (-not $exited); sessionId = $launchSessionId }
}

function ConvertFrom-OrchThreadClaudeJson {
    param([string] $Text)
    $result = [pscustomobject]@{ ok = $false; text = ''; sessionId = ''; cost = $null; usage = $null; durationMs = $null }
    if ([string]::IsNullOrWhiteSpace($Text)) { return $result }
    $raw = $Text.Trim()
    $obj = $null
    try { $obj = ConvertFrom-Json -InputObject $raw -ErrorAction Stop } catch { $obj = $null }
    if ($null -eq $obj) { $result.text = $raw; $result.ok = $true; return $result }
    $result.ok = $true
    foreach ($k in @('result', 'text', 'content')) {
        if ($null -ne $obj.PSObject.Properties[$k] -and -not [string]::IsNullOrWhiteSpace([string]$obj.$k)) { $result.text = [string]$obj.$k; break }
    }
    if ([string]::IsNullOrWhiteSpace($result.text)) { $result.text = $raw }
    if ($null -ne $obj.PSObject.Properties['session_id']) { $result.sessionId = [string]$obj.session_id }
    elseif ($null -ne $obj.PSObject.Properties['sessionId']) { $result.sessionId = [string]$obj.sessionId }
    if ($null -ne $obj.PSObject.Properties['total_cost_usd']) { $result.cost = $obj.total_cost_usd }
    if ($null -ne $obj.PSObject.Properties['cost_usd']) { $result.cost = $obj.cost_usd }
    if ($null -ne $obj.PSObject.Properties['usage']) { $result.usage = $obj.usage }
    if ($null -ne $obj.PSObject.Properties['duration_ms']) { $result.durationMs = $obj.duration_ms }
    return $result
}

function Send-OrchThreadToClaude {
    param([string] $Root, [string] $Name, [string] $Text, [string] $MessageId, $Rows = $null,
        [string] $ForceSessionId = '', [switch] $AllowMissingRow, [string] $ExtraContext = '',
        [string] $Model = '', [string] $Effort = '', [string] $ProfileId = '', [string] $Role = 'orchestrator', [string[]] $Attachments = @())
    if (-not (Get-OrchThreadClaudeEnabled $Root)) {
        $r = Add-OrchThreadSystem -Root $Root -Name $Name -Text 'refused: claude route is disabled' -SourceId ('claude-refused:' + $MessageId)
        return [pscustomobject]@{ ok = $false; id = $MessageId; status = 'refused'; note = 'claude route is disabled'; message = $r.Message }
    }
    $row = Get-OrchThreadRow $Root $Name $Rows
    $sessionId = $ForceSessionId
    if ([string]::IsNullOrWhiteSpace($sessionId) -and $null -ne $row) { $sessionId = [string]$row.cliSessionId }
    if ([string]::IsNullOrWhiteSpace($sessionId) -and -not $AllowMissingRow) {
        $r = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('refused: no Claude session for ' + $Name) -SourceId ('claude-refused:' + $MessageId)
        return [pscustomobject]@{ ok = $false; id = $MessageId; status = 'refused'; note = 'no Claude session'; message = $r.Message }
    }
    foreach ($imagePath in @($Attachments)) {
        if (-not [IO.File]::Exists([string]$imagePath)) { Throw-Orch 3 'chat: an attached image is no longer available' }
    }
    if ([string]::IsNullOrWhiteSpace($sessionId) -and -not $AllowMissingRow) {
        $r = Add-OrchThreadSystem -Root $Root -Name $Name -Text 'refused: no Claude session id' -SourceId ('claude-refused:' + $MessageId)
        return [pscustomobject]@{ ok = $false; id = $MessageId; status = 'refused'; note = 'no Claude session'; message = $r.Message }
    }
    $working = ($null -ne $row -and [string]$row.state -eq 'working' -and [string]$row.cliSessionId -eq $sessionId)
    if (-not $working) {
        foreach ($candidate in @(Get-OrchThreadRows $Root)) {
            if ([string]$candidate.cliSessionId -eq $sessionId -and [string]$candidate.state -eq 'working') { $working = $true; break }
        }
    }
    if ($working) {
        $r = Add-OrchThreadSystem -Root $Root -Name $Name -Text 'refused: the Claude session is working' -SourceId ('claude-refused:' + $MessageId)
        return [pscustomobject]@{ ok = $false; id = $MessageId; status = 'refused'; note = 'Claude session is working'; message = $r.Message }
    }
    $lockPath = Join-Path (Get-OrchThreadDir $Root $Name) '.claude.lock'
    $lock = $null
    try {
        $null = [IO.Directory]::CreateDirectory((Get-OrchThreadDir $Root $Name))
        try { $lock = New-Object IO.FileStream($lockPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None) }
        catch {
            $r = Add-OrchThreadSystem -Root $Root -Name $Name -Text 'refused: another Claude-route call is running' -SourceId ('claude-refused:' + $MessageId)
            return [pscustomobject]@{ ok = $false; id = $MessageId; status = 'refused'; note = 'another Claude-route call is running'; message = $r.Message }
        }
        $history = @(Read-OrchThreadMessages -Root $Root -Name $Name)
        $history = @($history | Where-Object { [string]$_.id -ne $MessageId })
        $lastClaude = -1
        for ($i = 0; $i -lt $history.Count; $i++) { if ([string]$history[$i].from -eq 'claude') { $lastClaude = $i } }
        $since = @()
        if ($lastClaude -ge 0 -and $lastClaude + 1 -lt $history.Count) { $since = @($history[($lastClaude + 1)..($history.Count - 1)]) }
        elseif ($lastClaude -lt 0) { $since = @($history) }
        $lines = @()
        if (-not [string]::IsNullOrWhiteSpace($ExtraContext)) {
            $lines += @('## Grand Orchestrator task', $ExtraContext, '')
        }
        $lines += @('## Thread context since your last reply')
        if ($since.Count -eq 0) { $lines += '(none)' } else { $lines += @(Format-OrchThreadHistory $since 4000) }
        $lines += @('## User message', $Text)
        if (@($Attachments).Count -gt 0) {
            $lines += @('', '## User-provided image attachments', 'No text accompanied these images. Read the listed image files if they are needed to answer; do not infer approval from image content.')
            foreach ($attachment in @($Attachments)) { $lines += ('image: ' + [string]$attachment) }
        }
        $prompt = ($lines -join "`r`n")
        $cwd = ''
        if ($null -ne $row) { $cwd = [string]$row.cwd }
        if ([string]::IsNullOrWhiteSpace($cwd) -or -not [IO.Directory]::Exists($cwd)) { $cwd = Get-OrchThreadDir $Root $Name }
        $run = Invoke-OrchThreadClaude -Root $Root -Name $Name -Prompt $prompt -Cwd $cwd -SessionId $sessionId `
            -Model $Model -Effort $Effort -ProfileId $ProfileId -Role $Role -Attachments $Attachments
        if ($null -eq $run -or -not $run.ok) {
            $why = 'claude failed'
            if ($null -ne $run -and -not [string]::IsNullOrWhiteSpace([string]$run.stderr)) { $why = [string]$run.stderr }
            if ($null -ne $run -and [bool]$run.timedOut) { $why = 'claude timed out' }
            $r = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('failed: ' + $why) -SourceId ('claude-failed:' + $MessageId)
            return [pscustomobject]@{ ok = $false; id = $MessageId; status = 'failed'; note = $why; message = $r.Message }
        }
        $parsed = ConvertFrom-OrchThreadClaudeJson ([string]$run.stdout)
        if (([string]::IsNullOrWhiteSpace($parsed.text)) -and $null -ne $run.PSObject.Properties['result']) {
            $parsed.text = [string]$run.result
        }
        $text = [string]$parsed.text
        if ($text.Length -gt $script:OrchThreadReplyMax) { $text = $text.Substring(0, $script:OrchThreadReplyMax) }
        $extra = @{}
        $extra['provider'] = 'claude'
        if (-not [string]::IsNullOrWhiteSpace($ProfileId)) { $extra['profileId'] = $ProfileId }
        if (-not [string]::IsNullOrWhiteSpace($Model)) { $extra['model'] = $Model }
        if (-not [string]::IsNullOrWhiteSpace($Effort)) { $extra['effort'] = $Effort }
        if (-not [string]::IsNullOrWhiteSpace($Role)) { $extra['role'] = $Role }
        if (-not [string]::IsNullOrWhiteSpace($run.sessionId)) { $sessionId = [string]$run.sessionId }
        if ($null -ne $parsed.cost) { $extra['cost'] = $parsed.cost }
        if ($null -ne $parsed.usage) { $extra['usage'] = $parsed.usage }
        if ($null -ne $parsed.durationMs) { $extra['durationMs'] = $parsed.durationMs }
        if (-not [string]::IsNullOrWhiteSpace([string]$parsed.sessionId)) { $sessionId = [string]$parsed.sessionId }
        if ([string]::IsNullOrWhiteSpace($sessionId)) { $sessionId = [string]$run.sessionId }
        $added = Add-OrchThreadMessage -Root $Root -Name $Name -From 'claude' -Route 'claude' -Text $text `
            -SessionId $sessionId -Status 'done' -SourceId ('claude:' + $MessageId) -Extra $extra
        return [pscustomobject]@{ ok = $true; id = $MessageId; status = 'sent'; note = 'claude replied'; message = $added.Message; reply = $text }
    } finally {
        if ($null -ne $lock) {
            try { $lock.Dispose() } catch { }
            try { if ([IO.File]::Exists($lockPath)) { [IO.File]::Delete($lockPath) } } catch { }
        }
    }
}
