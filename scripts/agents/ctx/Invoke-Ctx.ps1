# Invoke-Ctx.ps1 - ctx: run a command once, retain exact stdout and stderr on disk,
# and print a compact, pattern-redacted view. Windows PowerShell 5.1 only.
# Usage: ctx run [-Max <lines>] -- <command>
#        ctx show <id> [-Lines a-b] [-Grep <pattern>] [-Context <n>]
#        ctx list
#        ctx prune [-Days <n>]     preview only; ctx never deletes
# Raw streams: <cwd>\.ctx\<id>.out.txt and <id>.err.txt plus <id>.meta.json.
# Streams are copied concurrently to disk through fixed buffers; neither is buffered
# whole in memory. A short successful stdout with no stderr is written back byte-for-byte.

. (Join-Path $PSScriptRoot 'CtxCore.ps1')
. (Join-Path $PSScriptRoot 'CtxView.ps1')
try { [Console]::OutputEncoding = New-CtxUtf8 } catch { }

function Get-CtxWrapper {
    return @'
$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false } catch { }
$OutputEncoding = [Console]::OutputEncoding
$global:LASTEXITCODE = 0
$ctxCommand = $env:CTX_COMMAND
try {
    & ([ScriptBlock]::Create($ctxCommand))
} catch {
    [Console]::Error.WriteLine('ctx: ' + $_.Exception.Message)
    exit 1
}
exit $global:LASTEXITCODE
'@
}

function Invoke-CtxRun {
    param([string[]] $Tokens)
    $max = 40
    $cmdTokens = New-Object System.Collections.Generic.List[string]
    $i = 0
    $sawDash = $false
    while ($i -lt $Tokens.Count) {
        $t = [string]$Tokens[$i]
        if ($t -eq '--') { $sawDash = $true; $i++; break }
        if ($t -eq '-Max') {
            if ($i + 1 -ge $Tokens.Count) { [Console]::Error.WriteLine('ctx: -Max needs a line count'); return 2 }
            $max = 0
            if (-not [int]::TryParse([string]$Tokens[$i + 1], [ref]$max)) { [Console]::Error.WriteLine('ctx: -Max needs a number'); return 2 }
            $i += 2
            continue
        }
        if ($t -match '^-Max=(.+)$') {
            $max = 0
            if (-not [int]::TryParse($Matches[1], [ref]$max)) { [Console]::Error.WriteLine('ctx: -Max needs a number'); return 2 }
            $i++
            continue
        }
        [void]$cmdTokens.Add($t)
        $i++
    }
    if ($sawDash) {
        while ($i -lt $Tokens.Count) { [void]$cmdTokens.Add([string]$Tokens[$i]); $i++ }
    }
    if ($cmdTokens.Count -eq 0) { [Console]::Error.WriteLine('ctx: no command; use: ctx run -- <command>'); return 2 }
    if ($max -lt 1) { [Console]::Error.WriteLine('ctx: -Max must be at least 1'); return 2 }

    $cwd = [IO.Path]::GetFullPath((Get-Location).Path)
    try { $store = Assert-CtxStore -Cwd $cwd -Create }
    catch { [Console]::Error.WriteLine($_.Exception.Message); return 2 }

    $id = New-CtxId $store
    $outPath = Join-Path $store ($id + '.out.txt')
    $errPath = Join-Path $store ($id + '.err.txt')
    $metaPath = Join-Path $store ($id + '.meta.json')
    $command = Join-CtxTokens $cmdTokens.ToArray()
    $started = (Get-Date).ToUniversalTime().ToString('o')

    $wrapper = Get-CtxWrapper
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($wrapper))
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $PSHOME 'powershell.exe'
    $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -EncodedCommand ' + $encoded
    $psi.WorkingDirectory = $cwd
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = New-CtxUtf8
    $psi.StandardErrorEncoding = New-CtxUtf8
    $psi.EnvironmentVariables['CTX_COMMAND'] = $command

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $outFs = $null
    $errFs = $null
    $code = 3
    $captureError = ''
    try {
        $outFs = New-Object System.IO.FileStream($outPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read, 65536, [IO.FileOptions]::SequentialScan)
        $errFs = New-Object System.IO.FileStream($errPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read, 65536, [IO.FileOptions]::SequentialScan)
        if (-not $proc.Start()) { throw 'could not start the command process' }
        $outTask = $proc.StandardOutput.BaseStream.CopyToAsync($outFs)
        $errTask = $proc.StandardError.BaseStream.CopyToAsync($errFs)
        $proc.WaitForExit()
        $outTask.Wait()
        $errTask.Wait()
        $code = [int]$proc.ExitCode
        $outFs.Flush()
        $errFs.Flush()
    }
    catch {
        $captureError = $_.Exception.Message
        [Console]::Error.WriteLine('ctx: capture failed: ' + $captureError)
    }
    finally {
        if ($null -ne $outFs) { try { $outFs.Dispose() } catch { } }
        if ($null -ne $errFs) { try { $errFs.Dispose() } catch { } }
        try { $proc.Dispose() } catch { }
    }

    $stdoutScan = Get-CtxScan -Path $outPath
    $stderrScan = Get-CtxScan -Path $errPath
    $view = Get-CtxView -StdoutPath $outPath -StderrPath $errPath -Id $id -Command $command -ExitCode $code -Max $max
    $stdoutHash = ''
    $stderrHash = ''
    if ([IO.File]::Exists($outPath)) { $stdoutHash = Get-CtxSha256 $outPath }
    if ([IO.File]::Exists($errPath)) { $stderrHash = Get-CtxSha256 $errPath }
    $meta = [pscustomobject]@{
        version = 1
        id = $id
        command = $command
        commandSha256 = ([BitConverter]::ToString(([Security.Cryptography.SHA256]::Create()).ComputeHash([Text.Encoding]::UTF8.GetBytes($command))) -replace '-', '').ToLowerInvariant()
        displayCommand = Get-CtxSafeText $command
        exitCode = $code
        startedUtc = $started
        finishedUtc = (Get-Date).ToUniversalTime().ToString('o')
        cwd = $cwd
        max = $max
        mode = $view.Mode
        stdoutFile = $id + '.out.txt'
        stderrFile = $id + '.err.txt'
        stdoutBytes = $stdoutScan.Bytes
        stderrBytes = $stderrScan.Bytes
        stdoutLines = $stdoutScan.Lines
        stderrLines = $stderrScan.Lines
        stdoutSha256 = $stdoutHash
        stderrSha256 = $stderrHash
        captureError = $captureError
        retention = 'private; raw streams may contain secrets and are never published'
    }
    try { Write-CtxNewText -Path $metaPath -Text ($meta | ConvertTo-Json -Compress -Depth 4) }
    catch { [Console]::Error.WriteLine('ctx: could not write metadata: ' + $_.Exception.Message); return 3 }

    Write-CtxView $view
    return $code
}

function New-CtxShowState {
    return [pscustomobject]@{ Bytes = 0; Limit = $script:CtxShowBudgetBytes; Truncated = $false }
}

function Write-CtxBudgetedLine {
    param(
        [string] $Line,
        [string] $Prefix = '',
        [int] $LineBytes = $script:CtxShowLineBytes,
        [object] $State
    )
    if ($null -eq $State) { $State = New-CtxShowState }
    if ($State.Truncated) { return $false }
    $clipped = Get-CtxClippedLine -Line $Line -MaxBytes $LineBytes
    $text = $Prefix + (Get-CtxSafeText $clipped)
    $b = [Text.Encoding]::UTF8.GetByteCount($text) + 2
    if ($State.Bytes + $b -gt ($State.Limit - 220)) {
        $State.Truncated = $true
        return $false
    }
    [Console]::Out.WriteLine($text)
    $State.Bytes += $b
    return $true
}

function Write-CtxTruncationNote {
    param([string] $Path, [object] $State)
    if ($null -ne $State -and $State.Truncated) {
        [Console]::Out.WriteLine('... display limit reached; full record: ' + $Path + ' (use -Lines a-b or -Grep for a narrower view)')
    }
}

function Write-CtxStreamRange {
    param([string] $Path, [int] $From, [int] $To, [string] $Prefix = '', [object] $State)
    if (-not [IO.File]::Exists($Path)) { return }
    if ($null -eq $State) { $State = New-CtxShowState }
    $reader = New-Object System.IO.StreamReader($Path, (New-CtxUtf8), $false)
    $index = 0
    $inPem = $false
    try {
        while ($null -ne ($line = $reader.ReadLine())) {
            $index++
            if ($index -gt $To -or $State.Truncated) { break }
            if ($inPem) {
                if ($line -match '-----END[^-]{0,40}PRIVATE KEY-----') { $inPem = $false }
                if ($index -ge $From) {
                    if (-not (Write-CtxBudgetedLine -Line '[REDACTED:private-key]' -Prefix $Prefix -State $State)) { break }
                }
                continue
            }
            if ($line -match '-----BEGIN[^-]{0,40}PRIVATE KEY-----') {
                $inPem = $true
                if ($index -ge $From) {
                    if (-not (Write-CtxBudgetedLine -Line '[REDACTED:private-key]' -Prefix $Prefix -State $State)) { break }
                }
                continue
            }
            if ($index -ge $From) {
                if (-not (Write-CtxBudgetedLine -Line $line -Prefix $Prefix -State $State)) { break }
            }
        }
    }
    finally { $reader.Dispose() }
}

function Write-CtxGrep {
    param([string] $Path, [string] $Pattern, [int] $Context = 0, [string] $Prefix = '', [object] $State)
    if (-not [IO.File]::Exists($Path)) { return $false }
    if ($null -eq $State) { $State = New-CtxShowState }
    $reader = New-Object System.IO.StreamReader($Path, (New-CtxUtf8), $false)
    $before = New-Object System.Collections.Generic.Queue[object]
    $after = 0
    $matched = $false
    $lineNo = 0
    $inPem = $false
    try {
        while ($null -ne ($line = $reader.ReadLine())) {
            $lineNo++
            if ($inPem) {
                if ($line -match '-----END[^-]{0,40}PRIVATE KEY-----') { $inPem = $false }
                continue
            }
            if ($line -match '-----BEGIN[^-]{0,40}PRIVATE KEY-----') {
                $inPem = $true
                continue
            }
            if ($after -gt 0) {
                if (-not $State.Truncated) {
                    [void](Write-CtxBudgetedLine -Line $line -Prefix ($Prefix + ':' + $lineNo + ':') -State $State)
                }
                $after--
                continue
            }
            if ([regex]::IsMatch($line, $Pattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase)) {
                if (-not $State.Truncated) {
                    if ($matched) { [Console]::Out.WriteLine($Prefix + '--') }
                    foreach ($b in $before.ToArray()) {
                        [void](Write-CtxBudgetedLine -Line $b.Text -Prefix ($Prefix + '-' + $b.No + ':') -State $State)
                    }
                    [void](Write-CtxBudgetedLine -Line $line -Prefix ($Prefix + ':' + $lineNo + ':') -State $State)
                }
                $matched = $true
                $after = $Context
                $before.Clear()
            }
            else {
                if ($Context -gt 0) {
                    [void]$before.Enqueue([pscustomobject]@{ No = $lineNo; Text = $line })
                    if ($before.Count -gt $Context) { [void]$before.Dequeue() }
                }
            }
        }
    }
    finally { $reader.Dispose() }
    return $matched
}

function Invoke-CtxShow {
    param([string[]] $Tokens)
    if ($Tokens.Count -eq 0) { [Console]::Error.WriteLine('ctx: show needs an id'); return 2 }
    $id = [string]$Tokens[0]
    if (-not (Test-CtxSafeId $id)) { [Console]::Error.WriteLine("ctx: bad id '$id'"); return 2 }
    $linesSpec = ''
    $grep = ''
    $context = 0
    $i = 1
    while ($i -lt $Tokens.Count) {
        $t = [string]$Tokens[$i]
        if ($t -eq '-Lines' -and $i + 1 -lt $Tokens.Count) { $linesSpec = [string]$Tokens[$i + 1]; $i += 2; continue }
        if ($t -eq '-Grep' -and $i + 1 -lt $Tokens.Count) { $grep = [string]$Tokens[$i + 1]; $i += 2; continue }
        if ($t -eq '-Context' -and $i + 1 -lt $Tokens.Count) {
            $context = 0
            if (-not [int]::TryParse([string]$Tokens[$i + 1], [ref]$context) -or $context -lt 0) { [Console]::Error.WriteLine('ctx: -Context needs a number'); return 2 }
            $i += 2; continue
        }
        [Console]::Error.WriteLine("ctx: unknown show option '$t'"); return 2
    }
    $cwd = [IO.Path]::GetFullPath((Get-Location).Path)
    try { $store = Assert-CtxStore -Cwd $cwd }
    catch { [Console]::Error.WriteLine($_.Exception.Message); return 2 }
    $outPath = Join-Path $store ($id + '.out.txt')
    $errPath = Join-Path $store ($id + '.err.txt')
    $outOk = Test-CtxContainedFile -Store $store -Path $outPath
    $errOk = Test-CtxContainedFile -Store $store -Path $errPath
    if (-not $outOk -and -not $errOk) { [Console]::Error.WriteLine("ctx: no stored output for '$id'"); return 2 }

    if ($grep -ne '') {
        try {
            $found = $false
            $state = New-CtxShowState
            if ($outOk) {
                [Console]::Out.WriteLine('--- stdout ---')
                if (Write-CtxGrep -Path $outPath -Pattern $grep -Context $context -State $state) { $found = $true }
            }
            if ($errOk) {
                [Console]::Out.WriteLine('--- stderr ---')
                if (Write-CtxGrep -Path $errPath -Pattern $grep -Context $context -State $state) { $found = $true }
            }
            Write-CtxTruncationNote -Path $store -State $state
            if ($found) { return 0 }
            return 1
        }
        catch { [Console]::Error.WriteLine('ctx: bad -Grep pattern: ' + $_.Exception.Message); return 2 }
    }

    if ($linesSpec -ne '') {
        $m = [regex]::Match($linesSpec, '^([0-9]+)(?:-([0-9]+))?$')
        if (-not $m.Success) { [Console]::Error.WriteLine("ctx: bad -Lines '$linesSpec'; use a-b"); return 2 }
        $from = [int]$m.Groups[1].Value
        $to = $from
        if ($m.Groups[2].Success) { $to = [int]$m.Groups[2].Value }
        if ($to -lt $from) { [Console]::Error.WriteLine("ctx: bad -Lines '$linesSpec'"); return 2 }
        $state = New-CtxShowState
        if ($outOk) { Write-CtxStreamRange -Path $outPath -From $from -To $to -State $state }
        if ($errOk) {
            $errBytes = (New-Object IO.FileInfo($errPath)).Length
            if ($errBytes -gt 0) {
                [Console]::Out.WriteLine('--- stderr ---')
                Write-CtxStreamRange -Path $errPath -From $from -To $to -State $state
            }
        }
        Write-CtxTruncationNote -Path $store -State $state
        return 0
    }

    $state = New-CtxShowState
    if ($outOk) { Write-CtxStreamRange -Path $outPath -From 1 -To 2147483647 -State $state }
    if ($errOk) {
        $errBytes = (New-Object IO.FileInfo($errPath)).Length
        if ($errBytes -gt 0) {
            [Console]::Out.WriteLine('--- stderr ---')
            Write-CtxStreamRange -Path $errPath -From 1 -To 2147483647 -State $state
        }
    }
    Write-CtxTruncationNote -Path $store -State $state
    return 0
}

function Invoke-CtxList {
    param([string[]] $Tokens)
    $cwd = [IO.Path]::GetFullPath((Get-Location).Path)
    try { $store = Assert-CtxStore -Cwd $cwd }
    catch {
        if ($_.Exception.Message -match 'no ctx store') { Write-Host "no ctx files in $cwd\.ctx"; return 0 }
        [Console]::Error.WriteLine($_.Exception.Message); return 2
    }
    $rows = @()
    $bad = 0
    foreach ($f in @(Get-ChildItem -LiteralPath $store -File -Filter '*.meta.json' -ErrorAction SilentlyContinue)) {
        if (Test-CtxReparsePoint $f.FullName) { $bad++; continue }
        try {
            $m = (Read-CtxSmallText -Path $f.FullName) | ConvertFrom-Json
            $started = [datetime]::Parse([string]$m.startedUtc).ToUniversalTime()
            $cmd = [string]$m.command
            if ($cmd.Length -gt 96) { $cmd = $cmd.Substring(0, 48) + '...' + $cmd.Substring($cmd.Length - 44) }
            $rows += [pscustomobject]@{
                Id = [string]$m.id; Bytes = [long]$m.stdoutBytes + [long]$m.stderrBytes
                Exit = [int]$m.exitCode; Command = (Get-CtxSafeText $cmd); Started = $started
            }
        }
        catch { $bad++ }
    }
    if ($rows.Count -eq 0) { Write-Host "no ctx files in $store"; return 0 }
    Write-Host ('{0,-22} {1,10} {2,5} {3,7}  {4}' -f 'id', 'bytes', 'exit', 'age', 'command')
    foreach ($r in @($rows | Sort-Object Started -Descending | Select-Object -First 20)) {
        $age = (Get-Date).ToUniversalTime() - $r.Started
        $ageText = if ($age.TotalDays -ge 1) { '{0}d' -f [int]$age.TotalDays }
            elseif ($age.TotalHours -ge 1) { '{0}h' -f [int]$age.TotalHours }
            else { '{0}m' -f [int]$age.TotalMinutes }
        Write-Host ('{0,-22} {1,10} {2,5} {3,7}  {4}' -f $r.Id, $r.Bytes, $r.Exit, $ageText, $r.Command)
    }
    if ($bad -gt 0) { Write-Host "ctx: skipped $bad unreadable metadata file(s)" }
    return 0
}

function Invoke-CtxPrune {
    param([string[]] $Tokens)
    $days = 7
    $i = 0
    while ($i -lt $Tokens.Count) {
        $t = [string]$Tokens[$i]
        if ($t -eq '-Days' -and $i + 1 -lt $Tokens.Count) {
            if (-not [int]::TryParse([string]$Tokens[$i + 1], [ref]$days)) { [Console]::Error.WriteLine('ctx: -Days needs a number'); return 2 }
            $i += 2; continue
        }
        [Console]::Error.WriteLine("ctx: unknown prune option '$t'; prune is preview-only and has no apply/confirm path"); return 2
    }
    if ($days -lt 0) { [Console]::Error.WriteLine('ctx: -Days must be 0 or more'); return 2 }
    $cwd = [IO.Path]::GetFullPath((Get-Location).Path)
    try { $store = Assert-CtxStore -Cwd $cwd }
    catch {
        if ($_.Exception.Message -match 'no ctx store') { Write-Host "prune: nothing to preview in $cwd\.ctx"; return 0 }
        [Console]::Error.WriteLine($_.Exception.Message); return 2
    }
    $cutoff = (Get-Date).AddDays(-$days)
    $rows = @()
    $bytes = [long]0
    foreach ($f in @(Get-ChildItem -LiteralPath $store -File -ErrorAction SilentlyContinue)) {
        if ($f.Name -notmatch '^[0-9]{8}-[0-9]{6}-[0-9a-f]{6}\.(out\.txt|err\.txt|meta\.json)$') { continue }
        if (Test-CtxReparsePoint $f.FullName) { continue }
        if ($f.LastWriteTime -ge $cutoff) { continue }
        $id = $f.Name.Substring(0, 22)
        $bytes += $f.Length
        $rows += [pscustomobject]@{ Id = $id; Bytes = $f.Length; When = $f.LastWriteTime }
    }
    if ($rows.Count -eq 0) {
        Write-Host "prune preview: no own file is older than $days day(s); nothing deleted"
        return 0
    }
    Write-Host "prune preview: $($rows.Count) own file(s), $bytes byte(s) older than $days day(s); nothing deleted"
    foreach ($r in @($rows | Sort-Object When)) {
        Write-Host ('  {0}  {1,10}  {2:yyyy-MM-dd HH:mm}' -f $r.Id, $r.Bytes, $r.When)
    }
    Write-Host 'ctx never deletes records and has no apply/confirm path; remove them yourself if you choose.'
    return 0
}

function Show-CtxHelp {
    Write-Host @'
ctx - compact view of long shell output, full text retained on disk
  ctx run [-Max <lines>] -- <command>   run once and store exact stdout and stderr
  ctx show <id> [-Lines a-b] [-Grep <pattern>] [-Context <n>]
  ctx list                             recent runs
  ctx prune [-Days <n>]                preview only; ctx never deletes
Storage: <cwd>\.ctx\<id>.out.txt, <id>.err.txt and <id>.meta.json.
Raw streams are private and may contain secrets; the screen view is pattern-redacted.
'@
}

function Invoke-CtxMain {
    param([string[]] $ArgList)
    if ($ArgList.Count -eq 0) { Show-CtxHelp; return 0 }
    $verb = [string]$ArgList[0]
    $rest = @()
    if ($ArgList.Count -gt 1) { $rest = @($ArgList[1..($ArgList.Count - 1)]) }
    switch ($verb) {
        'run' { return (Invoke-CtxRun -Tokens $rest) }
        'show' { return (Invoke-CtxShow -Tokens $rest) }
        'list' { return (Invoke-CtxList -Tokens $rest) }
        'prune' { return (Invoke-CtxPrune -Tokens $rest) }
        'help' { Show-CtxHelp; return 0 }
        default { Show-CtxHelp; return 2 }
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    exit (Invoke-CtxMain -ArgList @($args))
}
