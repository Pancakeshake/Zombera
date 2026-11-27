if (-not (Test-Path function:Get-OrchLiveRepoRoot) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchGateCommands.ps1 - the gated orch commands: unity and commit.
# Extracted from OrchCommands.ps1 so every file stays under the 500-line limit.

function Get-OrchGateOrNull {
    param([string] $Root, [bool] $Explicit = $true)
    $gate = Get-OrchGate -StateRoot $Root
    if (-not $gate.present) { Write-OrchNoStoreNotice $gate.root $Explicit; return $null }
    return $gate
}

function Add-OrchUnityRefused {
    param([string] $Root, [string] $Actor, [string] $Slot, [object[]] $CallArgs, [string] $Rule, [string] $Reason)
    try {
        $null = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
            param($state, $events)
            return [ordered]@{ cmd = 'unity.refused'; slot = $Slot; args = @($CallArgs); rule = $Rule; reason = $Reason }
        }
    } catch { }
}

# The one gate decision used by both `orch <editor noun>` and `orch check`. Keeping it in
# one function is what makes a check editor turn obey exactly the same hold/health/slot rules.
function Get-OrchUnityGateDecision {
    param([string[]] $UnityArgs, [string] $Slot, [string] $Root, [bool] $Explicit = $true)
    $gate = Get-OrchGateOrNull $Root $Explicit
    $rule = ''
    $reason = ''
    # editor_status ('command editor_status') is the ~1 s readiness read; status takes ~4.5 s.
    $isEditorStatus = ($UnityArgs.Count -ge 2 -and [string]$UnityArgs[0] -eq 'command' -and [string]$UnityArgs[1] -eq 'editor_status')
    $isReadOnly = $isEditorStatus -or ($UnityArgs.Count -gt 0 -and ([string]$UnityArgs[0] -in @('status', 'list')))
    if ($null -ne $gate) {
        if ($gate.health -ne 'ok') {
            $rule = 'store'; $reason = "store=$($gate.health)"
        } elseif ($gate.holds.ContainsKey('editor')) {
            # Everything is refused under hold editor, status and list included.
            $rule = 'editor'; $reason = [string]$gate.holds['editor']
        } elseif (-not $isReadOnly) {
            if ([string]::IsNullOrWhiteSpace($Slot)) {
                $rule = 'editor'; $reason = '-Slot is required and must name the current editor holder'
            } elseif ($null -eq $gate.holder -or [string]$gate.holder.id -cne $Slot) {
                $rule = 'editor'; $reason = "-Slot '$Slot' is not the current editor holder"
            } elseif ([string]$gate.holder.kind -ne 'editor') {
                $rule = 'editor'; $reason = "-Slot '$Slot' is kind $($gate.holder.kind), not editor"
            }
        }
    }
    return [pscustomobject]@{ Gate = $gate; Rule = $rule; Reason = $reason; ReadOnly = $isReadOnly }
}

# A test-state root must never fall through to the real editor on PATH.
function Resolve-OrchUnityExe {
    param([string] $Root, [string] $UnityExe)
    $exe = $UnityExe
    if ([string]::IsNullOrWhiteSpace($exe)) {
        if (Test-OrchUnderTestState $Root) {
            Throw-Orch 3 'test state root needs -UnityExe'
        }
        $exe = 'unity'
    }
    $found = Get-Command $exe -ErrorAction SilentlyContinue
    if (-not $found -and -not (Test-Path -LiteralPath $exe)) { Throw-Orch 3 "unity CLI not found: $exe" }
    return $exe
}

# Quote one argument for a Windows command line. Backslashes before a quote are doubled,
# as CreateProcess expects; simple arguments are left alone.
function Quote-OrchProcessArg {
    param([string] $Value)
    if ($null -eq $Value -or $Value.Length -eq 0) { return '""' }
    if ($Value -notmatch '[\s"]') { return $Value }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    $slashes = 0
    foreach ($ch in $Value.ToCharArray()) {
        if ($ch -eq '\') { $slashes++; continue }
        if ($ch -eq '"') {
            [void]$sb.Append(('\' * (($slashes * 2) + 1)))
            [void]$sb.Append('"')
        } else {
            if ($slashes -gt 0) { [void]$sb.Append(('\' * $slashes)) }
            [void]$sb.Append($ch)
        }
        $slashes = 0
    }
    if ($slashes -gt 0) { [void]$sb.Append(('\' * ($slashes * 2))) }
    [void]$sb.Append('"')
    return $sb.ToString()
}

function ConvertTo-OrchArgumentString {
    param([string[]] $Arguments)
    if ($null -eq $Arguments -or $Arguments.Count -eq 0) { return '' }
    $parts = @()
    foreach ($a in $Arguments) { $parts += (Quote-OrchProcessArg ([string]$a)) }
    return ($parts -join ' ')
}

# Run a child with stdout and stderr captured separately. Both streams are drained
# asynchronously so a full pipe can never deadlock the child or the parent.
function Invoke-OrchCapturedProcess {
    param([string] $Exe, [string[]] $Arguments)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $psi.StandardErrorEncoding = New-Object System.Text.UTF8Encoding($false)
    $argLine = ConvertTo-OrchArgumentString $Arguments
    if ($Exe -match '(?i)\.ps1$') {
        $psi.FileName = Join-Path $PSHOME 'powershell.exe'
        $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File ' + (Quote-OrchProcessArg $Exe)
        if ($argLine) { $psi.Arguments += ' ' + $argLine }
    } elseif ($Exe -match '(?i)\.(cmd|bat)$') {
        $psi.FileName = Join-Path $env:SystemRoot 'System32\cmd.exe'
        $psi.Arguments = '/d /c ' + (Quote-OrchProcessArg $Exe)
        if ($argLine) { $psi.Arguments += ' ' + $argLine }
    } else {
        $psi.FileName = $Exe
        $psi.Arguments = $argLine
    }
    $startUtc = Get-OrchUtc
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $stdout = ''; $stderr = ''; $code = -1
    $outTask = $null; $errTask = $null
    try {
        $null = $p.Start()
        $p.StandardInput.Close()
        $outTask = $p.StandardOutput.ReadToEndAsync()
        $errTask = $p.StandardError.ReadToEndAsync()
        $p.WaitForExit()
        $stdout = $outTask.Result
        $stderr = $errTask.Result
        $code = $p.ExitCode
    } catch {
        # A call that never started still leaves a unity.call event with exit and duration.
        $stderr = "orch: editor call failed: $($_.Exception.Message)"
        $code = -1
    } finally {
        $clock.Stop()
        try { $p.Dispose() } catch { }
    }
    return [pscustomobject]@{
        ExitCode = [int]$code
        Stdout = [string]$stdout
        Stderr = [string]$stderr
        DurationMs = [int]$clock.ElapsedMilliseconds
        StartUtc = [string]$startUtc
    }
}

function Invoke-UnityCommand {
    param([string[]] $Tokens, [string] $Root, [string] $Actor, [bool] $Explicit = $true)
    # The powershell.exe -File host eats a bare "--", so -UnityArgs is the separator that
    # survives child-process tests. Both are accepted; -UnityArgs takes one arg per token.
    $split = -1
    if ($null -ne $Tokens) {
        for ($i = 0; $i -lt $Tokens.Count; $i++) {
            $tok = [string]$Tokens[$i]
            if ($tok -eq '--' -or $tok -ieq '-UnityArgs') { $split = $i; break }
        }
    }
    $before = @()
    $unityArgs = @()
    if ($null -ne $Tokens) {
        if ($split -ge 0) {
            if ($split -gt 0) { $before = @($Tokens[0..($split - 1)]) }
            if ($split + 1 -lt $Tokens.Count) { $unityArgs = @($Tokens[($split + 1)..($Tokens.Count - 1)]) }
        } else {
            $before = @($Tokens)
        }
    }
    $parsed = ConvertTo-OrchArgs $before
    if ($unityArgs.Count -eq 0) { $unityArgs = @($parsed.Positionals) }
    $slot = Get-OrchOpt $parsed 'slot'
    $unityExe = Get-OrchOpt $parsed 'unityexe'
    if (-not $Actor) { $Actor = 'orch' }

    $decision = Get-OrchUnityGateDecision -UnityArgs $unityArgs -Slot $slot -Root $Root -Explicit $Explicit
    $gate = $decision.Gate
    if ($decision.Rule) {
        if ($null -ne $gate -and $gate.health -eq 'ok') { Add-OrchUnityRefused $Root $Actor $slot $unityArgs $decision.Rule $decision.Reason }
        Throw-Orch 6 "held: $($decision.Rule) ($($decision.Reason))"
    }

    $exe = Resolve-OrchUnityExe -Root $Root -UnityExe $unityExe
    $captured = Invoke-OrchCapturedProcess -Exe $exe -Arguments $unityArgs
    $stdout = [string]$captured.Stdout
    $stderr = [string]$captured.Stderr
    $code = [int]$captured.ExitCode
    $stdoutBytes = [Text.Encoding]::UTF8.GetByteCount($stdout)

    # The caller gets the child's bytes, not a re-rendered line list.
    if ($env:ORCH_TEST_UNITY_OLD_PRINT -eq '1' -and (Test-OrchUnderTestState $Root)) {
        # Must-detect control: the old wrapper returned the exe lines plus a final
        # New-OrchOutput whose Text was ''; the caller printed only that empty Text.
        [Console]::Out.Write('')
    } else {
        [Console]::Out.Write($stdout)
    }
    [Console]::Error.Write($stderr)

    if ($null -ne $gate) {
        $null = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
            param($state, $events)
            return [ordered]@{
                cmd = 'unity.call'; slot = $slot; args = @($unityArgs); exit = $code
                startUtc = [string]$captured.StartUtc; durationMs = [int]$captured.DurationMs; stdoutBytes = [int]$stdoutBytes
            }
        }
    }
    $script:OrchResultExit = $code
    return (New-OrchOutput '' ([ordered]@{ exit = $code; slot = $slot; args = @($unityArgs) }))
}

function Invoke-CommitCommand {
    param($Parsed, [string] $Root, [string] $Actor, [bool] $Explicit = $true)
    $rawPaths = Require-OrchValue (Require-OrchOpt $Parsed 'paths') '-Paths'
    $messageFile = Require-OrchValue (Require-OrchOpt $Parsed 'messagefile') '-MessageFile'
    $repo = Get-OrchOpt $Parsed 'repo'
    if (-not $repo) { $repo = Get-OrchLiveRepoRoot }
    if (-not $Actor) { $Actor = 'orch' }
    if (-not (Test-Path -LiteralPath $messageFile)) { Throw-Orch 3 "message file does not exist: $messageFile" }
    $paths = @()
    foreach ($p in ($rawPaths -split ',')) {
        $one = ([string]$p).Trim().Replace('\', '/')
        if ($one) { $paths += $one }
    }
    if ($paths.Count -eq 0) { Throw-Orch 3 'usage: -Paths is required' }

    $gate = Get-OrchGateOrNull $Root $Explicit
    if ($null -ne $gate) {
        if ($gate.health -ne 'ok') { Throw-Orch 2 "refused: store=$($gate.health)" }
        if ($gate.holds.ContainsKey('commits')) { Throw-Orch 2 "refused: hold commits $([string]$gate.holds['commits'])" }
        $read = Get-OrchReadState $Root
        foreach ($b in @($read.State.bookings)) {
            if ([string]$b.state -eq 'holding') { Throw-Orch 2 "refused: booking '$([string]$b.id)' is holding" }
        }
    }

    $staged = @(& git -C $repo diff --cached --name-only 2>$null)
    if ($LASTEXITCODE -ne 0) { Throw-Orch 2 'refused: could not read the staged set' }
    $staged = @($staged | ForEach-Object { ([string]$_).Trim().Replace('\', '/') } | Where-Object { $_ })
    $set = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($p in $paths) { [void]$set.Add($p) }
    $same = ($staged.Count -eq $set.Count)
    if ($same) { foreach ($s in $staged) { if (-not $set.Contains($s)) { $same = $false } } }
    if (-not $same) {
        Throw-Orch 2 "refused: staged set ($($staged -join ', ')) does not equal -Paths ($($paths -join ', '))"
    }

    $trailer = 'Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>'
    $message = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $messageFile).Path, [Text.Encoding]::UTF8)
    if ($message.IndexOf($trailer, [StringComparison]::Ordinal) -lt 0) {
        $message = $message.TrimEnd() + "`r`n`r`n" + $trailer + "`r`n"
    }
    $gitDir = Join-Path $repo '.git'
    $tmp = Join-Path $gitDir ('.orch-commit-' + $PID + '.txt')
    if (-not (Test-Path -LiteralPath $gitDir)) { $tmp = (Resolve-Path -LiteralPath $messageFile).Path + '.orch-tmp' }
    [IO.File]::WriteAllText($tmp, $message, (New-Object System.Text.UTF8Encoding($false)))
    try {
        $out = @(& git -C $repo commit -F $tmp 2>&1)
        $code = $LASTEXITCODE
    } finally {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    }
    if ($code -ne 0) { Throw-Orch 1 "commit failed: $($out -join ' ')" }
    $sha = [string](& git -C $repo rev-parse HEAD)
    $sha = $sha.Trim()

    if ($null -ne $gate) {
        $null = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
            param($state, $events)
            return [ordered]@{ cmd = 'commit'; sha = $sha; paths = @($paths) }
        }
    }
    return (New-OrchOutput "committed $sha" ([ordered]@{ sha = $sha; paths = @($paths) }))
}
