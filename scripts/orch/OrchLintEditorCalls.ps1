# OrchLintEditorCalls.ps1 - T0 read-only scanner for direct editor-CLI calls.
# Windows PowerShell 5.1 only. This file never writes anything.

function Get-OrchLintDefaultRoots {
    param([string] $Repo, [switch] $All)
    $roots = @()
    # The default scope is the three production folders in the main repo only.
    foreach ($name in @('scripts', 'tools', 'AgentScripts')) {
        $path = Join-Path $Repo $name
        if ([IO.Directory]::Exists($path)) { $roots += [IO.Path]::GetFullPath($path) }
    }
    if (-not $All) { return @($roots) }

    # -All adds the main repo's artifacts, then every worktree's four folders.
    $mainArtifacts = Join-Path $Repo 'artifacts'
    if ([IO.Directory]::Exists($mainArtifacts)) { $roots += [IO.Path]::GetFullPath($mainArtifacts) }
    $worktrees = Join-Path $Repo '.claude\worktrees'
    if ([IO.Directory]::Exists($worktrees)) {
        try {
            $names = @([IO.Directory]::EnumerateDirectories($worktrees) | Sort-Object { [IO.Path]::GetFileName($_) })
            foreach ($wt in $names) {
                foreach ($name in @('scripts', 'tools', 'AgentScripts', 'artifacts')) {
                    $path = Join-Path $wt $name
                    if ([IO.Directory]::Exists($path)) { $roots += [IO.Path]::GetFullPath($path) }
                }
            }
        } catch { }
    }
    return @($roots)
}

function Get-OrchLintRoots {
    param([string] $Repo, [string] $RawRoots, [switch] $All)
    if ([string]::IsNullOrWhiteSpace($RawRoots)) { return @(Get-OrchLintDefaultRoots -Repo $Repo -All:$All) }
    $roots = @()
    # -Roots replaces the defaults. Relative entries are repo-relative; absolute ones win.
    foreach ($item in ($RawRoots -split '[,;]')) {
        $text = ([string]$item).Trim()
        if ([string]::IsNullOrWhiteSpace($text)) { continue }
        if ([IO.Path]::IsPathRooted($text)) { $full = [IO.Path]::GetFullPath($text) }
        else { $full = [IO.Path]::GetFullPath((Join-Path $Repo $text)) }
        if ([IO.Directory]::Exists($full)) { $roots += $full }
    }
    return @($roots)
}

# The default scope uses git's index, not a filesystem walk, so ignored lab output is
# never visited. An ignored script is therefore not in the default scope, by design;
# -All, -Booking and -Roots keep the walk because a slot folder is often gitignored.
# Returns Ok=$false when git is unavailable or <repo> is not a git repository.
function Get-OrchLintGitCandidates {
    param([string] $Repo)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        # A fixture directory inside a larger repository is not itself the repo the caller
        # named, so require the discovered top level to be exactly <repo>.
        $top = @(& git -C $Repo rev-parse --show-toplevel 2>$null)
        if ($LASTEXITCODE -ne 0 -or @($top).Count -eq 0) {
            return [pscustomobject]@{ Ok = $false; Files = @() }
        }
        $topFull = [IO.Path]::GetFullPath(([string]$top[0]).Trim()).TrimEnd('\')
        if (-not $topFull.Equals($Repo.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) {
            return [pscustomobject]@{ Ok = $false; Files = @() }
        }
        $out = @(& git -C $Repo ls-files -co --exclude-standard -- scripts tools AgentScripts 2>$null)
        if ($LASTEXITCODE -ne 0) { return [pscustomobject]@{ Ok = $false; Files = @() } }
        $files = New-Object 'System.Collections.Generic.List[string]'
        foreach ($line in @($out)) {
            $text = ([string]$line).Trim()
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            $files.Add($text.Replace('/', '\'))
        }
        return [pscustomobject]@{ Ok = $true; Files = @($files.ToArray()) }
    } catch {
        return [pscustomobject]@{ Ok = $false; Files = @() }
    } finally { $ErrorActionPreference = $previous }
}

function Get-OrchLintAllowedBases {
    param([string] $Repo)
    $bases = @([IO.Path]::GetFullPath($Repo).TrimEnd('\'))
    $worktrees = Join-Path $Repo '.claude\worktrees'
    if ([IO.Directory]::Exists($worktrees)) {
        try {
            foreach ($wt in [IO.Directory]::EnumerateDirectories($worktrees)) {
                $bases += [IO.Path]::GetFullPath($wt).TrimEnd('\')
            }
        } catch { }
    }
    return @($bases)
}

# Allowed paths are relative to the repo or to a worktree directly under it: the orch
# implementation itself, the two job-runner scripts that are the sanctioned entry points,
# and the gate scripts plus their own tests.
function Test-OrchLintAllowedPath {
    param([string] $Path, [string[]] $Bases)
    foreach ($base in @($Bases)) {
        $prefix = $base + '\'
        if (-not $Path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { continue }
        $rel = $Path.Substring($prefix.Length)
        if ($rel.StartsWith('scripts\orch\', [StringComparison]::OrdinalIgnoreCase)) { return $true }
        if ($rel.StartsWith('scripts\agents\tests\', [StringComparison]::OrdinalIgnoreCase)) { return $true }
        if ($rel -ieq 'scripts\agents\SlotRules.ps1') { return $true }
        if ($rel -ieq 'scripts\Run-UnityJob.ps1') { return $true }
        if ($rel -ieq 'scripts\Restart-Unity.ps1') { return $true }
    }
    return $false
}

function Get-OrchLintMaxFiles {
    param([string] $Repo)
    $max = 200000
    $override = $env:ORCH_TEST_LINT_MAX_FILES
    if ([string]::IsNullOrWhiteSpace($override)) { return $max }
    # Test-only switch. Honoured only while scanning a test-state tree, so a stray
    # environment variable can never weaken a real scan.
    $testLab = [IO.Path]::GetFullPath('A:\ZomberaTemp\orch-lab\test-state').TrimEnd('\') + '\'
    if (-not $Repo.StartsWith($testLab, [StringComparison]::OrdinalIgnoreCase)) { return $max }
    $value = 0
    if ([int]::TryParse([string]$override, [ref]$value) -and $value -gt 0) { return $value }
    return $max
}

function Get-OrchLintMaxEntries {
    param([string] $Repo)
    $max = 3000000
    $override = $env:ORCH_TEST_LINT_MAX_ENTRIES
    if ([string]::IsNullOrWhiteSpace($override)) { $override = $env:ORCH_TEST_LINT_MAX_VISITED }
    if ([string]::IsNullOrWhiteSpace($override)) { return $max }
    # Same test-only guard as the file budget: only a test-state repo may lower it.
    $testLab = [IO.Path]::GetFullPath('A:\ZomberaTemp\orch-lab\test-state').TrimEnd('\') + '\'
    if (-not $Repo.StartsWith($testLab, [StringComparison]::OrdinalIgnoreCase)) { return $max }
    $value = 0
    if ([int]::TryParse([string]$override, [ref]$value) -and $value -gt 0) { return $value }
    return $max
}

function New-OrchLintFinding {
    param([string] $Path, [int] $Line, [string] $Text)
    $clean = ''
    if ($null -ne $Text) { $clean = ([string]$Text).Trim() }
    if ($clean.Length -gt 160) { $clean = $clean.Substring(0, 160) }
    return [pscustomobject]@{ Path = $Path; Line = $Line; Text = $clean }
}

# Returns the code part of one line, with comments removed, plus the block-comment state
# carried to the next line. Only .ps1/.psm1 have block comments; the other languages only
# need whole-line comment forms skipped.
function Get-OrchLintCodeLine {
    param([string] $Line, [string] $Ext, [bool] $InBlock)
    if ($Ext -eq '.cmd' -or $Ext -eq '.bat') {
        $trim = ([string]$Line).TrimStart()
        $patterns = $script:OrchLintPatterns
        if ($null -eq $patterns) { $patterns = Get-OrchLintPatterns }
        if ($patterns.Rem.IsMatch($trim) -or $trim.StartsWith('::')) {
            return [pscustomobject]@{ Code = ''; InBlock = $false }
        }
        return [pscustomobject]@{ Code = $Line; InBlock = $false }
    }
    if ($Ext -eq '.sh' -or $Ext -eq '.py') {
        $trim = ([string]$Line).TrimStart()
        if ($trim.StartsWith('#')) { return [pscustomobject]@{ Code = ''; InBlock = $false } }
        return [pscustomobject]@{ Code = $Line; InBlock = $false }
    }
    if ($Ext -ne '.ps1' -and $Ext -ne '.psm1') {
        return [pscustomobject]@{ Code = $Line; InBlock = $false }
    }

    $sb = New-Object System.Text.StringBuilder
    $block = $InBlock
    $quote = [char]0
    $i = 0
    while ($i -lt $Line.Length) {
        $c = $Line[$i]
        if ($block) {
            if ($c -eq '#' -and ($i + 1) -lt $Line.Length -and $Line[$i + 1] -eq '>') {
                $block = $false; $i += 2; continue
            }
            $i++; continue
        }
        if ($quote -ne [char]0) {
            [void]$sb.Append($c)
            if ($c -eq $quote) {
                if ($quote -eq [char]39 -and ($i + 1) -lt $Line.Length -and $Line[$i + 1] -eq [char]39) {
                    [void]$sb.Append($Line[$i + 1]); $i += 2; continue
                }
                if ($quote -eq [char]34) {
                    $slashes = 0
                    $j = $i - 1
                    while ($j -ge 0 -and $Line[$j] -eq '`') { $slashes++; $j-- }
                    if (($slashes % 2) -eq 1) { $i++; continue }
                }
                $quote = [char]0
            }
            $i++; continue
        }
        if ($c -eq [char]39 -or $c -eq [char]34) {
            $quote = $c; [void]$sb.Append($c); $i++; continue
        }
        if ($c -eq '<' -and ($i + 1) -lt $Line.Length -and $Line[$i + 1] -eq '#') {
            $block = $true; $i += 2; continue
        }
        if ($c -eq '#') { break }
        [void]$sb.Append($c); $i++
    }
    return [pscustomobject]@{ Code = $sb.ToString(); InBlock = $block }
}

# Call and marker patterns are built once per process. Compiled matching is what keeps
# the default 1,700-file scan in seconds instead of rebuilding the regex per file.
function Get-OrchLintPatterns {
    if ($null -ne $script:OrchLintPatterns) { return $script:OrchLintPatterns }
    $options = [Text.RegularExpressions.RegexOptions]::IgnoreCase -bor
        [Text.RegularExpressions.RegexOptions]::Compiled
    # Four accepted shapes: the literal CLI name, a variable whose name contains the
    # CLI name, and Python-style two-element lists (literal or variable first element).
    $callPattern = New-Object System.Text.RegularExpressions.Regex(
        ('\bunity(\.exe)?["'']?\s+(command|recompile|test)\b' +
            '|\$\{?[A-Za-z_:]*unity[A-Za-z_]*\}?["'']?\s+(command|recompile|test)\b' +
            '|["'']unity(\.exe)?["'']\s*,\s*["''](command|recompile|test)["'']' +
            '|\[\s*["'']?[A-Za-z_$][A-Za-z0-9_:$]*["'']?\s*,\s*["''](command|recompile|test)["'']'),
        $options)
    $markerPattern = New-Object System.Text.RegularExpressions.Regex(
        'orch-lint:\s*allow\b(.*)$', $options)
    $remPattern = New-Object System.Text.RegularExpressions.Regex('^@?REM(\s|$)', $options)
    $script:OrchLintPatterns = [pscustomobject]@{
        Call = $callPattern; Marker = $markerPattern; Rem = $remPattern
    }
    return $script:OrchLintPatterns
}

function Read-OrchLintFile {
    param([string] $Path, $Findings)
    $patterns = Get-OrchLintPatterns
    try {
        $info = New-Object IO.FileInfo($Path)
        if ([long]$info.Length -gt 1MB) { return }
        $text = [IO.File]::ReadAllText($Path)
    } catch { return }
    # The common case is a candidate extension with no call word at all. One ordinal
    # search skips splitting and matching it; the marker word keeps marker-only files
    # reporting exactly as before.
    if ($text.IndexOf('unity', [StringComparison]::OrdinalIgnoreCase) -lt 0 -and
        $text.IndexOf('orch-lint:', [StringComparison]::OrdinalIgnoreCase) -lt 0) { return }
    $lines = [regex]::Split($text, "`r`n|`r|`n")
    $ext = [IO.Path]::GetExtension($Path).ToLowerInvariant()
    $inBlock = $false
    for ($i = 0; $i -lt $lines.Length; $i++) {
        $line = [string]$lines[$i]
        $parsed = Get-OrchLintCodeLine -Line $line -Ext $ext -InBlock $inBlock
        $inBlock = [bool]$parsed.InBlock
        $code = [string]$parsed.Code
        if ([string]::IsNullOrWhiteSpace($code)) { continue }
        $marker = $patterns.Marker.Match($line)
        if ($marker.Success) {
            $reason = ([string]$marker.Groups[1].Value).Trim()
            $words = @($reason -split '\s+' | Where-Object { $_ })
            # A marker with fewer than three words is not a reason; report the marker itself.
            if ($words.Count -ge 3) { continue }
            $Findings.Add((New-OrchLintFinding $Path ($i + 1) 'allow marker without a reason'))
            continue
        }
        if ($patterns.Call.IsMatch($code)) {
            $Findings.Add((New-OrchLintFinding $Path ($i + 1) $line))
        }
    }
}

# Resolves -Booking to the folder that contains the booked file. Missing/unknown bookings
# are a usage error (exit 3), never a silent empty scan.
function Get-OrchLintBookingRoot {
    param([string] $Repo, [string] $StateRoot, [string] $BookingId)
    $root = Resolve-OrchRoot -StateRoot $StateRoot
    $store = Read-OrchStore $root
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    $booking = $null
    foreach ($b in @($state.bookings)) { if ([string]$b.id -ceq $BookingId) { $booking = $b } }
    if ($null -eq $booking) { Throw-Orch 3 "usage: unknown booking '$BookingId'" }
    $raw = [string]$booking.booking
    if ([string]::IsNullOrWhiteSpace($raw) -or $raw -eq '?') {
        Throw-Orch 3 "usage: booking '$BookingId' has no booking path"
    }
    $candidates = @()
    if ([IO.Path]::IsPathRooted($raw)) { $candidates += [IO.Path]::GetFullPath($raw) }
    else {
        $candidates += [IO.Path]::GetFullPath((Join-Path $Repo $raw))
        $candidates += [IO.Path]::GetFullPath((Join-Path $root $raw))
    }
    $full = $null
    foreach ($candidate in $candidates) {
        if ([IO.File]::Exists($candidate) -or [IO.Directory]::Exists($candidate)) { $full = $candidate; break }
    }
    if ($null -eq $full) {
        Throw-Orch 3 "usage: booking '$BookingId' path not found on disk: $($candidates[0])"
    }
    $folder = [IO.Path]::GetDirectoryName($full)
    if ([string]::IsNullOrWhiteSpace($folder) -or -not [IO.Directory]::Exists($folder)) {
        Throw-Orch 3 "usage: booking '$BookingId' folder not found: $folder"
    }
    return [IO.Path]::GetFullPath($folder)
}

function Invoke-OrchLintEditorCalls {
    param([string] $Repo, [string] $Roots, [string] $Booking, [switch] $All,
        [string] $ExtraPaths, [string] $StateRoot)
    $started = [Diagnostics.Stopwatch]::StartNew()
    if ([string]::IsNullOrWhiteSpace($Repo)) { $Repo = 'A:\Zombera' }
    $Repo = [IO.Path]::GetFullPath($Repo).TrimEnd('\')
    if (-not [IO.Directory]::Exists($Repo)) { Throw-Orch 3 "usage: repo not found: $Repo" }
    $repoPrefix = $Repo + '\'

    $rootList = @()
    if (-not [string]::IsNullOrWhiteSpace($Booking)) {
        $rootList = @(Get-OrchLintBookingRoot -Repo $Repo -StateRoot $StateRoot -BookingId $Booking)
    } else {
        $rootList = @(Get-OrchLintRoots -Repo $Repo -RawRoots $Roots -All:$All)
    }

    # The default scope only (no -Booking, no -Roots, no -All) takes its candidates from
    # git, which never lists ignored output. Every explicit scope keeps the filesystem walk.
    $source = 'walk'
    $gitFiles = @()
    $infoLines = @()
    $defaultScope = ([string]::IsNullOrWhiteSpace($Booking) -and
        [string]::IsNullOrWhiteSpace($Roots) -and -not $All)
    if ($defaultScope) {
        $git = Get-OrchLintGitCandidates $Repo
        if ($git.Ok) {
            $source = 'git'
            $gitFiles = @($git.Files)
        } else {
            $infoLines += 'INFO default scope: filesystem walk (git unavailable)'
        }
    }

    $bases = @(Get-OrchLintAllowedBases $Repo)
    $maxFiles = Get-OrchLintMaxFiles $Repo
    $maxEntries = Get-OrchLintMaxEntries $Repo
    $prune = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($name in @('Library', 'node_modules', 'bin', 'obj', 'out', '.git', 'clothes-fit',
            'player', 'Temp', '__pycache__')) {
        [void]$prune.Add($name)
    }
    $extensions = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($ext in @('.ps1', '.psm1', '.sh', '.cmd', '.bat', '.py')) { [void]$extensions.Add($ext) }
    $seenFiles = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)

    $findings = New-Object 'System.Collections.Generic.List[object]'
    $rootLines = @()
    $rootData = @()
    $visitedFiles = 0
    $visitedEntries = 0
    $budgetExhausted = $false

    foreach ($root in $rootList) {
        $rootFiles = 0
        $findingsBefore = $findings.Count
        $complete = $true
        if ($budgetExhausted) {
            $complete = $false
        } elseif ($source -eq 'git') {
            $prefix = $root.TrimEnd('\') + '\'
            # The defaults are always inside the repo, so matching the repo-relative
            # prefix is enough; the full-path check remains for any odd explicit root.
            $rootRelPrefix = $null
            if ($prefix.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
                $rootRelPrefix = $prefix.Substring($repoPrefix.Length)
            }
            foreach ($rel in $gitFiles) {
                if ($null -ne $rootRelPrefix) {
                    if (-not $rel.StartsWith($rootRelPrefix, [StringComparison]::OrdinalIgnoreCase)) { continue }
                }
                $full = $repoPrefix + $rel
                if ($null -eq $rootRelPrefix -and
                    -not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { continue }
                if (-not [IO.File]::Exists($full)) { continue }
                if ($visitedEntries -ge $maxEntries) { $budgetExhausted = $true; break }
                $visitedEntries++
                $ext = [IO.Path]::GetExtension($rel)
                if (-not $extensions.Contains($ext)) { continue }
                if ($visitedFiles -ge $maxFiles) { $budgetExhausted = $true; break }
                $visitedFiles++
                $rootFiles++
                if (-not $seenFiles.Add($full)) { continue }
                if (Test-OrchLintAllowedPath $full $bases) { continue }
                Read-OrchLintFile $full $findings
            }
            if ($budgetExhausted) { $complete = $false }
        } else {
            $stack = New-Object 'System.Collections.Generic.Stack[string]'
            $stack.Push($root)
            while ($stack.Count -gt 0) {
                $dir = $stack.Pop()
                try {
                    # Own recursion: pruned directories are never entered at all.
                    foreach ($child in [IO.Directory]::EnumerateDirectories($dir)) {
                        if ($visitedEntries -ge $maxEntries) { $budgetExhausted = $true; break }
                        $visitedEntries++
                        $name = [IO.Path]::GetFileName($child)
                        if ($prune.Contains($name)) { continue }
                        $stack.Push($child)
                    }
                } catch { }
                if ($budgetExhausted) { break }
                try {
                    foreach ($file in [IO.Directory]::EnumerateFiles($dir)) {
                        if ($visitedEntries -ge $maxEntries) { $budgetExhausted = $true; break }
                        $visitedEntries++
                        $ext = [IO.Path]::GetExtension($file)
                        if (-not $extensions.Contains($ext)) { continue }
                        if ($visitedFiles -ge $maxFiles) { $budgetExhausted = $true; break }
                        $visitedFiles++
                        $rootFiles++
                        if (-not $seenFiles.Add($file)) { continue }
                        if (Test-OrchLintAllowedPath $file $bases) { continue }
                        $info = New-Object IO.FileInfo($file)
                        if ([long]$info.Length -gt 1MB) { continue }
                        Read-OrchLintFile $file $findings
                    }
                } catch { }
                if ($budgetExhausted) { break }
            }
            if ($budgetExhausted) { $complete = $false }
        }
        $rootFindings = $findings.Count - $findingsBefore
        $completeText = 'true'; if (-not $complete) { $completeText = 'false' }
        $rootLines += "ROOT $root files=$rootFiles findings=$rootFindings complete=$completeText source=$source"
        $rootData += [ordered]@{
            path = $root; files = $rootFiles; findings = $rootFindings; complete = $complete
            source = $source
        }
    }

    # `orch check` adds its -Paths files to the default scope. They are explicit files,
    # not roots, so they never add a ROOT line and never trigger -All.
    if (-not [string]::IsNullOrWhiteSpace($ExtraPaths)) {
        foreach ($raw in ($ExtraPaths -split '[,;]')) {
            $text = ([string]$raw).Trim()
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            if ([IO.Path]::IsPathRooted($text)) { $full = [IO.Path]::GetFullPath($text) }
            else { $full = [IO.Path]::GetFullPath((Join-Path $Repo $text)) }
            if (-not [IO.File]::Exists($full)) { continue }
            $ext = [IO.Path]::GetExtension($full)
            if (-not $extensions.Contains($ext)) { continue }
            if ($budgetExhausted) { continue }
            if ($visitedEntries -ge $maxEntries) { $budgetExhausted = $true; continue }
            $visitedEntries++
            if ($visitedFiles -ge $maxFiles) { $budgetExhausted = $true; continue }
            $visitedFiles++
            if (-not $seenFiles.Add($full)) { continue }
            if (Test-OrchLintAllowedPath $full $bases) { continue }
            $info = New-Object IO.FileInfo($full)
            if ([long]$info.Length -gt 1MB) { continue }
            Read-OrchLintFile $full $findings
        }
    }

    $started.Stop()
    $secs = $started.Elapsed.TotalSeconds.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture)
    $sorted = @($findings | Sort-Object @{ Expression = { [string]$_.Path } }, @{ Expression = { [int]$_.Line } })
    $lines = @()
    foreach ($line in $infoLines) { $lines += $line }
    foreach ($line in $rootLines) { $lines += $line }
    foreach ($f in $sorted) { $lines += "FINDING $($f.Path):$($f.Line) $($f.Text)" }
    $verdict = 'PASS'
    if ($sorted.Count -gt 0 -or $budgetExhausted) { $verdict = 'FAIL' }
    $budgetText = 'false'; if ($budgetExhausted) { $budgetText = 'true' }
    $lines += "EDITOR-CALLS files=$visitedFiles findings=$($sorted.Count) budgetExhausted=$budgetText verdict=$verdict secs=$secs"
    $script:OrchResultExit = 0
    if ($verdict -eq 'FAIL') { $script:OrchResultExit = 2 }
    return (New-OrchOutput $lines ([ordered]@{
        files = $visitedFiles; findings = $sorted.Count; budgetExhausted = $budgetExhausted
        verdict = $verdict; roots = @($rootData); results = @($sorted)
    }))
}

function Invoke-LintCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'editor-calls' {
            $repo = Get-OrchOpt $parsed 'repo'
            $roots = Get-OrchOpt $parsed 'roots'
            $booking = Get-OrchOpt $parsed 'booking'
            $all = ((Get-OrchOpt $parsed 'all') -eq 'true')
            return (Invoke-OrchLintEditorCalls -Repo $repo -Roots $roots -Booking $booking `
                -All:$all -StateRoot $Root)
        }
        default { Throw-Orch 3 "usage: unknown lint command '$Verb'" }
    }
}
