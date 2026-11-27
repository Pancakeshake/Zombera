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

$script:SigmapProcessIdentityReader = $null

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
        return [pscustomobject]@{ Path = $null; PrefixArguments = @(); NativeArguments = $false; Error = 'sigmap command not found' }
    }
    $fake = Get-SigmapTestOverride 'ORCH_TEST_SIGMAP'
    if ($fake) {
        if (-not [IO.File]::Exists($fake)) {
            return [pscustomobject]@{ Path = $null; PrefixArguments = @(); NativeArguments = $false; Error = "sigmap not found: $fake" }
        }
        $fakeCmd = [IO.Path]::GetExtension($fake) -match '^\.(cmd|bat)$'
        if ($fakeCmd) { return (Resolve-SigmapNpmShim $fake) }
        return [pscustomobject]@{ Path = $fake; PrefixArguments = @(); NativeArguments = $false; Error = $null }
    }
    # Get-Command sigmap may prefer its PowerShell script; prefer the .cmd sibling,
    # whose package entry point is launched directly through node.exe below.
    $cmd = Get-Command sigmap.cmd -ErrorAction SilentlyContinue
    if ($null -eq $cmd) { $cmd = Get-Command sigmap -ErrorAction SilentlyContinue }
    if ($null -eq $cmd) {
        return [pscustomobject]@{ Path = $null; PrefixArguments = @(); NativeArguments = $false; Error = 'sigmap command not found' }
    }
    $path = [string]$cmd.Source
    if ([string]::IsNullOrWhiteSpace($path)) { $path = [string]$cmd.Path }
    if ([string]::IsNullOrWhiteSpace($path)) {
        return [pscustomobject]@{ Path = $null; PrefixArguments = @(); NativeArguments = $false; Error = 'sigmap command has no path' }
    }
    if ($path.EndsWith('.ps1', [StringComparison]::OrdinalIgnoreCase)) {
        $sibling = [IO.Path]::ChangeExtension($path, '.cmd')
        if ([IO.File]::Exists($sibling)) { $path = $sibling }
    }
    if ($path.EndsWith('.cmd', [StringComparison]::OrdinalIgnoreCase) -or $path.EndsWith('.bat', [StringComparison]::OrdinalIgnoreCase)) {
        return (Resolve-SigmapNpmShim $path)
    }
    return [pscustomobject]@{ Path = [IO.Path]::GetFullPath($path); PrefixArguments = @(); NativeArguments = $true; Error = $null }
}

function Resolve-SigmapNpmShim {
    param([string] $ShimPath)
    $directory = [IO.Path]::GetDirectoryName($ShimPath)
    $entry = Join-Path (Join-Path $directory 'node_modules\sigmap') 'gen-context.js'
    if (-not [IO.File]::Exists($entry)) {
        return [pscustomobject]@{ Path = $null; PrefixArguments = @(); NativeArguments = $true; Error = "sigmap npm entry point not found: $entry" }
    }
    $node = Join-Path $directory 'node.exe'
    if (-not [IO.File]::Exists($node)) {
        $found = Get-Command node.exe -ErrorAction SilentlyContinue
        if ($null -ne $found) { $node = [string]$found.Source } else { $node = '' }
    }
    if ([string]::IsNullOrWhiteSpace($node) -or -not [IO.File]::Exists($node)) {
        return [pscustomobject]@{ Path = $null; PrefixArguments = @(); NativeArguments = $true; Error = 'node.exe not found for sigmap npm shim' }
    }
    return [pscustomobject]@{ Path = [IO.Path]::GetFullPath($node); PrefixArguments = @([IO.Path]::GetFullPath($entry)); NativeArguments = $true; Error = $null }
}

function Quote-SigmapArg {
    param([string] $Value)
    if ($null -eq $Value) { return '""' }
    if ($Value.Length -gt 0 -and $Value -notmatch '[\s"]') { return $Value }
    return '"' + ($Value -replace '"', '\"') + '"'
}

function Quote-SigmapNativeArg {
    param([string] $Value)
    $builder = New-Object Text.StringBuilder
    [void]$builder.Append('"')
    $slashes = 0
    foreach ($ch in ([string]$Value).ToCharArray()) {
        if ($ch -eq '\') { $slashes++; continue }
        if ($ch -eq '"') {
            [void]$builder.Append(('\' * (2 * $slashes + 1))).Append('"')
        } else {
            if ($slashes -gt 0) { [void]$builder.Append(('\' * $slashes)) }
            [void]$builder.Append($ch)
        }
        $slashes = 0
    }
    if ($slashes -gt 0) { [void]$builder.Append(('\' * (2 * $slashes))) }
    [void]$builder.Append('"')
    return $builder.ToString()
}

function Get-SigmapProcessIdentity {
    param([int] $ProcessId)
    if ($script:SigmapProcessIdentityReader -is [scriptblock]) {
        return @(& $script:SigmapProcessIdentityReader $ProcessId)
    }
    return @(Get-CimInstance Win32_Process -Filter "ProcessId = $ProcessId" -ErrorAction Stop | Select-Object -First 1)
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
    $allArguments = @($resolved.PrefixArguments) + @($Arguments)
    $quote = if ($resolved.NativeArguments) { 'Quote-SigmapNativeArg' } else { 'Quote-SigmapArg' }
    $argText = (@($allArguments | ForEach-Object { & $quote ([string]$_) }) -join ' ')
    if ($extension -eq '.ps1') {
        $hostExe = Join-Path $PSHOME 'powershell.exe'
        $psi.FileName = $hostExe
        $psi.Arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ' + (Quote-SigmapArg $source) + ' ' + $argText
    } else {
        $psi.FileName = $source
        $psi.Arguments = $argText
    }
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    try {
        $null = $proc.Start()
        $null = $proc.Handle
        $startedAt = $proc.StartTime.ToUniversalTime()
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
        # Use the shared tree helper only while the held handle and CIM identity agree.
        if (-not $proc.HasExited) {
            try {
                if (-not (Get-Command Stop-OrchProcessTree -ErrorAction SilentlyContinue)) {
                    . (Join-Path (Split-Path $PSScriptRoot -Parent) 'orch\\OrchProcessTree.ps1')
                }
                $identity = @(Get-SigmapProcessIdentity -ProcessId $proc.Id)
                if ($identity.Count -gt 0) {
                    $created = ConvertTo-OrchProcessTreeTime $identity[0].CreationDate
                    $heldStart = [datetime]::SpecifyKind($startedAt, [DateTimeKind]::Utc)
                    if ($null -ne $created -and [math]::Abs(($created - $heldStart).Ticks) -le 10 -and -not $proc.HasExited) {
                        $null = Stop-OrchProcessTree -RootId $proc.Id -StartedAfter $created
                    }
                }
            } catch { }
        }
        try { $null = $proc.WaitForExit(3000) } catch { }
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

function Get-SigmapQueryIdentifier {
    param([string] $Question)
    if ($Question -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*$') { return $Matches[1] }
    return ''
}

function Get-SigmapNameMatch {
    param($Item, [string] $Identifier)
    if (-not $Identifier) { return 0 }
    $base = [IO.Path]::GetFileNameWithoutExtension([string]$Item.file)
    if ($base -ieq $Identifier) { return 2 }
    if ($base.StartsWith($Identifier + '.', [StringComparison]::OrdinalIgnoreCase)) { return 1 }
    foreach ($sig in @($Item.sigs)) {
        if ([string]$sig -match ('(?i)^class\s+' + [regex]::Escape($Identifier) + '$')) { return 1 }
    }
    return 0
}

function Sort-SigmapScoreRunsByNameMatch {
    param([object[]] $Results)
    $sorted = New-Object System.Collections.ArrayList
    $start = 0
    while ($start -lt $Results.Count) {
        $end = $start + 1
        while ($end -lt $Results.Count -and [double]$Results[$end].score -eq [double]$Results[$start].score) { $end++ }
        $run = @($Results[$start..($end - 1)])
        foreach ($item in @($run | Sort-Object @{ Expression = 'nameMatch'; Descending = $true }, @{ Expression = 'sigCount'; Descending = $true }, @{ Expression = 'rank'; Ascending = $true })) { [void]$sorted.Add($item) }
        $start = $end
    }
    return @($sorted.ToArray())
}

function Get-SigmapQuery {
    param(
        [Parameter(Mandatory = $true)][string] $Question,
        [string] $Repo = $(if ($env:ORCH_REPO_ROOT) { $env:ORCH_REPO_ROOT } else { 'A:\Zombera' }),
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
        $identifier = Get-SigmapQueryIdentifier $Question
        $mapped = @()
        $index = 0
        foreach ($item in $items) {
            $index++
            $rank = $index
            if ($null -ne $item.rank) { $rank = [int]$item.rank }
            $score = 0.0
            try { $score = [double]$item.score } catch { }
            $sigs = @()
            foreach ($sig in @($item.sigs)) { $sigs += [string]$sig }
            $file = ([string]$item.file).Replace('\', '/')
            $mapped += [pscustomobject]@{ rank = $rank; file = $file; score = $score; sigs = @($sigs); sigCount = $sigs.Count; nameMatch = (Get-SigmapNameMatch $item $identifier) }
        }
        # Reorder only within equal-score runs; preserve the index's score tiers and upstream rank.
        if ($identifier) {
            $mapped = @(Sort-SigmapScoreRunsByNameMatch $mapped)
        }
        $allTiedRanks = @(Get-SigmapTiedRanks $mapped)
        if ($mapped.Count -gt $Top) { $mapped = @($mapped | Select-Object -First $Top) }
        $result.results = @($mapped)
        $result.tied = $allTiedRanks
        $result.ok = $true
    } catch {
        $result.ok = $false
        $result.error = "sigmap JSON parse failed: $($_.Exception.Message)"
    }
    return [pscustomobject]$result
}

function Get-SigmapHealth {
    param([string] $Repo = $(if ($env:ORCH_REPO_ROOT) { $env:ORCH_REPO_ROOT } else { 'A:\Zombera' }), [int] $TimeoutSec = 20)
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
    $header = '## Start here (SigMap retrieval hints only; verify AGENTS.md and source)'
    $footer = 'The index rebuilds only on commit and live carries uncommitted work: read the real files before editing.'
    $tied = @($Query.tied | ForEach-Object { [int]$_ })
    $lines = @()
    foreach ($r in @($Query.results)) {
        $sigs = @($r.sigs | Select-Object -First 4)
        $line = '- rank ' + [string]$r.rank + ' (score ' + [string]$r.score + ', ' + [string]$r.sigCount + ' sigs) ' + [string]$r.file
        if ([int]$r.nameMatch -eq 2) { $line += ' [exact basename]' }
        elseif ([int]$r.nameMatch -eq 1) { $line += ' [name prefix/class]' }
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
    if ($TaskFile) {
        $text = [IO.File]::ReadAllText($TaskFile)
        if ([string]::IsNullOrWhiteSpace($text)) { return '' }
    } else { $text = ($Task -join ' ').Trim() }
    if ([string]::IsNullOrWhiteSpace($text)) { return '' }
    $helper = Join-Path $PSScriptRoot 'ctx\CtxPrompt.ps1'
    if ([IO.File]::Exists($helper)) {
        . $helper
        if (Get-Command Add-CtxPromptGuidance -ErrorAction SilentlyContinue) {
            $guided = [string](Add-CtxPromptGuidance -Text $text -AgentsRoot $PSScriptRoot)
            if (-not $guided.StartsWith($text, [StringComparison]::Ordinal)) { throw 'ctx guidance must preserve the original task text' }
            return $guided
        }
    }
    return $text
}

function Add-SigmapContextToBrief {
    param(
        [string] $BriefText,
        [string] $Question,
        [string] $RunDir,
        [string] $Repo = $(if ($env:ORCH_REPO_ROOT) { $env:ORCH_REPO_ROOT } else { 'A:\Zombera' })
    )
    $query = Get-SigmapQuery -Question $Question -Repo $Repo
    $block = Format-SigmapContext $query
    $trace = "sigmap: ok=$($query.ok.ToString().ToLowerInvariant()) files=$(@($query.results).Count) secs=$($query.secs)"
    if (-not $query.ok) { $trace += " error=$($query.error)" }
    if ($block) {
        try {
            $utf8 = New-Object System.Text.UTF8Encoding($false)
            [IO.File]::WriteAllText((Join-Path $RunDir 'sigmap-context.md'), $block + "`n", $utf8)
            $BriefText += "`n`n" + $block
        } catch {
            $trace += " write-error=$($_.Exception.Message)"
        }
    }
    return [pscustomobject]@{ BriefText = $BriefText; Trace = $trace; Query = $query }
}
