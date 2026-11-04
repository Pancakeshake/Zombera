# SigmapContext.ps1 - read-only SigMap queries for briefs, hints and preflight.
# Windows PowerShell 5.1 only. `--query --json` prints to stdout and writes nothing;
# every other SigMap form (ask/generate/learn/gain/track) writes shared state and is
# deliberately absent here. The live index is queried with WorkingDirectory -Repo.

$script:SigmapLabTestRoot = [IO.Path]::GetFullPath((Join-Path (Join-Path $PSScriptRoot '..\..') 'test-state')).TrimEnd('\')

# Test hooks are honoured only below the lab test-state. A stray variable outside
# the lab can never point the real preflight or a real brief at a fake command.
function Test-SigmapUnderTestState {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $root = [IO.Path]::GetFullPath($script:SigmapLabTestRoot).TrimEnd('\') + '\'
        $full = [IO.Path]::GetFullPath($Path)
    } catch { return $false }
    return $full.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)
}

function Get-SigmapTestOverride {
    param([string] $Name)
    $raw = [Environment]::GetEnvironmentVariable($Name, 'Process')
    if ([string]::IsNullOrWhiteSpace($raw)) { return $null }
    if (-not (Test-SigmapUnderTestState $raw)) { return $null }
    return [IO.Path]::GetFullPath($raw)
}

function Test-SigmapTestSwitch {
    param([string] $Name)
    $value = [Environment]::GetEnvironmentVariable($Name, 'Process')
    if ($value -ne '1') { return $false }
    # The switch only exists when the fake command itself is a lab fixture.
    return ($null -ne (Get-SigmapTestOverride 'ORCH_TEST_SIGMAP'))
}

function Resolve-SigmapCommand {
    if (Test-SigmapTestSwitch 'ORCH_TEST_SIGMAP_MISSING') {
        return [pscustomobject]@{ Path = $null; Error = 'sigmap command not found' }
    }
    $fake = Get-SigmapTestOverride 'ORCH_TEST_SIGMAP'
    if ($fake) {
        if (-not [IO.File]::Exists($fake)) {
            return [pscustomobject]@{ Path = $null; Error = "sigmap not found: $fake" }
        }
        return [pscustomobject]@{ Path = $fake; Error = $null }
    }
    # Get-Command sigmap prefers sigmap.ps1, which ProcessStartInfo cannot launch.
    # The npm .cmd shim is the executable entry point this bridge wants.
    $cmd = Get-Command sigmap.cmd -ErrorAction SilentlyContinue
    if ($null -eq $cmd) { $cmd = Get-Command sigmap -ErrorAction SilentlyContinue }
    if ($null -eq $cmd) {
        return [pscustomobject]@{ Path = $null; Error = 'sigmap command not found' }
    }
    $path = [string]$cmd.Source
    if ([string]::IsNullOrWhiteSpace($path)) { $path = [string]$cmd.Path }
    if ([string]::IsNullOrWhiteSpace($path)) {
        return [pscustomobject]@{ Path = $null; Error = 'sigmap command has no path' }
    }
    if ($path.EndsWith('.ps1', [StringComparison]::OrdinalIgnoreCase)) {
        $sibling = [IO.Path]::ChangeExtension($path, '.cmd')
        if ([IO.File]::Exists($sibling)) { $path = $sibling }
    }
    return [pscustomobject]@{ Path = [IO.Path]::GetFullPath($path); Error = $null }
}

function Quote-SigmapArg {
    param([string] $Value)
    if ($null -eq $Value) { return '""' }
    if ($Value.Length -gt 0 -and $Value -notmatch '[\s"]') { return $Value }
    return '"' + ($Value -replace '"', '\"') + '"'
}

function Invoke-SigmapProcess {
    param([string[]] $Arguments, [string] $Repo, [int] $TimeoutSec)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $resolved = Resolve-SigmapCommand
    if (-not $resolved.Path) {
        return [pscustomobject]@{ Ok = $false; Stdout = ''; Error = $resolved.Error; Secs = 0.0; TimedOut = $false }
    }
    $source = [string]$resolved.Path
    $extension = [IO.Path]::GetExtension($source).ToLowerInvariant()
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.WorkingDirectory = $Repo
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $argText = (@($Arguments | ForEach-Object { Quote-SigmapArg ([string]$_) }) -join ' ')
    if ($extension -eq '.ps1') {
        $hostExe = Join-Path $PSHOME 'powershell.exe'
        $psi.FileName = $hostExe
        $psi.Arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ' + (Quote-SigmapArg $source) + ' ' + $argText
    } elseif ($extension -eq '.cmd' -or $extension -eq '.bat') {
        $psi.FileName = $env:ComSpec
        $psi.Arguments = '/d /s /c "' + (Quote-SigmapArg $source) + ' ' + $argText + '"'
    } else {
        $psi.FileName = $source
        $psi.Arguments = $argText
    }
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    try {
        $null = $proc.Start()
        # An inherited console stdin can leave a child waiting forever. Closing it is
        # the only signal a read-loop child needs to finish.
        try { $proc.StandardInput.Close() } catch { }
    } catch {
        $clock.Stop()
        return [pscustomobject]@{ Ok = $false; Stdout = ''; Error = "could not start sigmap: $($_.Exception.Message)"; Secs = [math]::Round($clock.Elapsed.TotalSeconds, 2); TimedOut = $false }
    }
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    $exited = $proc.WaitForExit([math]::Max(1, $TimeoutSec) * 1000)
    if (-not $exited) {
        # Kill the whole tree of THIS process id: a .cmd shim's node child otherwise survives.
        $procId = [int]$proc.Id
        try { $null = & taskkill.exe /T /F /PID $procId 2>&1 } catch { }
        try { $null = $proc.WaitForExit(3000) } catch { }
        if (-not $proc.HasExited) { try { $proc.Kill() } catch { } }
        try { $null = $errTask.Wait(1000) } catch { }
        $clock.Stop()
        return [pscustomobject]@{ Ok = $false; Stdout = ''; Error = "timeout after ${TimeoutSec}s"; Secs = [math]::Round($clock.Elapsed.TotalSeconds, 2); TimedOut = $true; ExitCode = $null }
    }
    $stdout = ''
    if ($outTask.Wait(5000)) { $stdout = [string]$outTask.Result }
    try { $null = $errTask.Wait(1000) } catch { }
    $code = 0
    try { $code = [int]$proc.ExitCode } catch { }
    $clock.Stop()
    if ($code -ne 0) {
        return [pscustomobject]@{ Ok = $false; Stdout = $stdout; Error = "sigmap exited $code"; Secs = [math]::Round($clock.Elapsed.TotalSeconds, 2); TimedOut = $false; ExitCode = $code }
    }
    return [pscustomobject]@{ Ok = $true; Stdout = $stdout; Error = $null; Secs = [math]::Round($clock.Elapsed.TotalSeconds, 2); TimedOut = $false; ExitCode = $code }
}

# AGENTS.md section 6 records `--query ZombieController` putting the real file at
# rank 8 behind seven files with the same score, so rank order means nothing in a tie.
function Get-SigmapTiedRanks {
    param([object[]] $Results)
    $groups = @{}
    foreach ($r in @($Results)) {
        $key = [double]$r.score
        if (-not $groups.ContainsKey($key)) { $groups[$key] = New-Object 'System.Collections.ArrayList' }
        [void]$groups[$key].Add([int]$r.rank)
    }
    $tied = @()
    foreach ($key in $groups.Keys) {
        if ($groups[$key].Count -gt 1) { $tied += @($groups[$key]) }
    }
    return @($tied | Sort-Object)
}

function Get-SigmapQuery {
    param(
        [Parameter(Mandatory = $true)][string] $Question,
        [string] $Repo = 'A:\Zombera',
        [int] $Top = 8,
        [int] $TimeoutSec = 20
    )
    $result = [ordered]@{
        ok = $false; question = $Question; results = @(); tied = @(); error = $null; secs = 0.0
    }
    try {
        if ([string]::IsNullOrWhiteSpace($Question)) {
            $result.error = 'question is empty'
            return [pscustomobject]$result
        }
        if ($Top -lt 1 -or $TimeoutSec -lt 1) {
            $result.error = 'Top and TimeoutSec must be positive'
            return [pscustomobject]$result
        }
        $run = Invoke-SigmapProcess @('--query', $Question, '--json') $Repo $TimeoutSec
        $result.secs = $run.Secs
        if (-not $run.Ok) {
            $result.error = $run.Error
            return [pscustomobject]$result
        }
        $raw = [string]$run.Stdout
        if (Test-SigmapTestSwitch 'ORCH_TEST_SIGMAP_ASK') {
            # Must-detect control: an ask-like shared file, not per-process stdout.
            $shared = Get-SigmapTestOverride 'ORCH_TEST_SIGMAP_ASK_FILE'
            if (-not $shared -or -not [IO.File]::Exists($shared)) {
                $result.error = 'ask control file missing'
                return [pscustomobject]$result
            }
            $raw = [IO.File]::ReadAllText($shared, [Text.Encoding]::UTF8)
        }
        if ([string]::IsNullOrWhiteSpace($raw)) {
            $result.error = 'sigmap returned no stdout'
            return [pscustomobject]$result
        }
        $parsed = ConvertFrom-Json -InputObject $raw -ErrorAction Stop
        $items = @($parsed.results)
        if ($items.Count -eq 0) {
            $result.error = 'sigmap returned zero results'
            return [pscustomobject]$result
        }
        $mapped = @()
        $index = 0
        foreach ($item in $items) {
            if ($index -ge $Top) { break }
            $index++
            $rank = $index
            if ($null -ne $item.rank) { $rank = [int]$item.rank }
            $score = 0.0
            try { $score = [double]$item.score } catch { }
            $sigs = @()
            foreach ($sig in @($item.sigs)) { $sigs += [string]$sig }
            $file = ([string]$item.file).Replace('\', '/')
            $mapped += [pscustomobject]@{ rank = $rank; file = $file; score = $score; sigs = @($sigs) }
        }
        $result.results = @($mapped)
        $result.tied = @(Get-SigmapTiedRanks $mapped)
        $result.ok = $true
    } catch {
        $result.ok = $false
        $result.error = "sigmap JSON parse failed: $($_.Exception.Message)"
    }
    return [pscustomobject]$result
}

function Get-SigmapHealth {
    param([string] $Repo = 'A:\Zombera', [int] $TimeoutSec = 20)
    try {
        $run = Invoke-SigmapProcess @('--health', '--json') $Repo $TimeoutSec
        if (-not $run.Ok) {
            return [pscustomobject]@{ ok = $false; score = $null; error = $run.Error; secs = $run.Secs }
        }
        $parsed = ConvertFrom-Json -InputObject ([string]$run.Stdout) -ErrorAction Stop
        if ($null -eq $parsed.score) {
            return [pscustomobject]@{ ok = $false; score = $null; error = 'health has no score'; secs = $run.Secs }
        }
        return [pscustomobject]@{ ok = $true; score = $parsed.score; error = $null; secs = $run.Secs }
    } catch {
        return [pscustomobject]@{ ok = $false; score = $null; error = "health parse failed: $($_.Exception.Message)"; secs = 0.0 }
    }
}

function Format-SigmapContext {
    param($Query)
    if ($null -eq $Query -or -not $Query.ok) { return '' }
    $header = '## Start here (SigMap, may be stale)'
    $footer = 'The index rebuilds only on commit and live carries uncommitted work: read the real files before editing.'
    $tied = @($Query.tied | ForEach-Object { [int]$_ })
    $lines = @()
    foreach ($r in @($Query.results)) {
        $sigs = @($r.sigs | Select-Object -First 4)
        $line = '- ' + [string]$r.file
        if ($sigs.Count -gt 0) { $line += ': ' + (@($sigs | ForEach-Object { [string]$_ }) -join '; ') }
        if ($tied -contains [int]$r.rank) { $line += ' (same score: order is arbitrary)' }
        $lines += ($line -replace "`r?`n", ' ')
    }
    $maxChars = 2500
    $text = $header
    foreach ($line in $lines) {
        $candidate = $text + "`n" + $line
        if (($candidate + "`n" + $footer).Length -le $maxChars) {
            $text = $candidate
        } else {
            $budget = $maxChars - $footer.Length - 2 - $text.Length - 1
            if ($budget -gt 10) { $text = $text + "`n" + $line.Substring(0, $budget - 3) + '...' }
            break
        }
    }
    $text = $text + "`n" + $footer
    if ($text.Length -gt $maxChars) { $text = $text.Substring(0, $maxChars) }
    return $text
}

function Get-DeepSeekBriefText {
    param([string[]] $Task, [string] $TaskFile)
    if ($TaskFile) { return (Get-Content -LiteralPath $TaskFile -Raw).Trim() }
    return ($Task -join ' ').Trim()
}

function Add-SigmapContextToBrief {
    param(
        [string] $BriefText,
        [string] $Question,
        [string] $RunDir,
        [string] $Repo = 'A:\Zombera'
    )
    $query = Get-SigmapQuery -Question $Question -Repo $Repo
    $block = Format-SigmapContext $query
    $trace = "sigmap: ok=$($query.ok.ToString().ToLowerInvariant()) files=$(@($query.results).Count) secs=$($query.secs)"
    if (-not $query.ok) { $trace += " error=$($query.error)" }
    if ($block) {
        try {
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            [IO.File]::WriteAllText((Join-Path $RunDir 'sigmap-context.md'), $block + "`n", $utf8)
            $BriefText = $BriefText.TrimEnd() + "`n`n" + $block
        } catch {
            $trace += " write-error=$($_.Exception.Message)"
        }
    }
    return [pscustomobject]@{ BriefText = $BriefText; Trace = $trace; Query = $query }
}
