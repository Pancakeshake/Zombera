# OrchDispatchRuns.ps1 - read-only bridge-run facts for the T18 dispatcher.
# Split from OrchDispatchProfile.ps1 to keep both files under 500 lines.
# Windows PowerShell 5.1 only. No writes, no launches, no git and no network.

if (-not (Test-Path function:Get-OrchDispatchFullPath)) {
    function Get-OrchDispatchFullPath {
        param([string] $Path)
        if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
        try { return [IO.Path]::GetFullPath($Path) } catch { return $Path }
    }
}

function Read-OrchDispatchText {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return '' }
    try { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) } catch { return '' }
}

function Find-OrchDispatchSessionId {
    param([string[]] $Texts)
    $patterns = @('(?im)session(?:Id)?[:\s=]+([A-Za-z0-9_-]{6,})', '(?i)\bsession\s+([A-Za-z0-9_-]{6,})')
    foreach ($text in @($Texts)) {
        foreach ($pattern in $patterns) {
            $m = [regex]::Match([string]$text, $pattern)
            if ($m.Success) { return $m.Groups[1].Value }
        }
    }
    return ''
}

function Measure-OrchDispatchDirBytes {
    param([string] $Dir)
    $total = [long]0
    if ([string]::IsNullOrWhiteSpace($Dir) -or -not [IO.Directory]::Exists($Dir)) { return $total }
    try {
        foreach ($f in [IO.Directory]::GetFiles($Dir, '*', [IO.SearchOption]::AllDirectories)) {
            try {
                $fi = [IO.FileInfo]$f
                if (($fi.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) { $total += [long]$fi.Length }
            } catch { }
        }
    } catch { }
    return $total
}

function Get-OrchDispatchRunMeta {
    param([string] $Dir)
    $full = Get-OrchDispatchFullPath $Dir
    $name = ''
    if (-not [string]::IsNullOrWhiteSpace($full)) { $name = [IO.Path]::GetFileName($full) }
    $facts = [pscustomobject]@{
        path = $full; name = $name; sessionId = ''; bytes = [long]0; workDir = ''; ended = $false
        result = 'no result recorded'; start = ''
    }
    if ([string]::IsNullOrWhiteSpace($full) -or -not [IO.Directory]::Exists($full)) { return $facts }
    $summary = Read-OrchDispatchText (Join-Path $full 'summary.txt')
    $final = Read-OrchDispatchText (Join-Path $full 'final.txt')
    $facts.sessionId = Find-OrchDispatchSessionId @(
        $summary, (Read-OrchDispatchText (Join-Path $full 'task.txt')), (Read-OrchDispatchText (Join-Path $full 'stderr.txt')))
    $wm = [regex]::Match($summary, '(?im)^\s*workdir:\s*(.+?)\s*$')
    if ($wm.Success) { $facts.workDir = $wm.Groups[1].Value.Trim().Trim('"', "'") }
    $em = [regex]::Match($summary, '(?im)^\s*exit:\s*(-?\d+)')
    if ($em.Success) { $facts.ended = $true; $facts.result = 'exit ' + $em.Groups[1].Value }
    elseif (-not [string]::IsNullOrWhiteSpace($final)) {
        $result = (([string]$final -split '\r?\n')[0]).Trim()
        if ($result.Length -gt 180) { $result = $result.Substring(0, 180) }
        if (-not [string]::IsNullOrWhiteSpace($result)) { $facts.result = $result }
    }
    if ($name -match '^(\d{8})-(\d{6})-') {
        try {
            $facts.start = [DateTime]::ParseExact($Matches[1] + $Matches[2], 'yyyyMMddHHmmss',
                [Globalization.CultureInfo]::InvariantCulture).ToString('yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
        } catch { $facts.start = '' }
    }
    if ([string]::IsNullOrWhiteSpace($facts.start)) {
        try { $facts.start = ([IO.DirectoryInfo]$full).LastWriteTimeUtc.ToString('yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture) } catch { }
    }
    return $facts
}

function Get-OrchDispatchRunFacts {
    param([string] $Dir)
    $facts = Get-OrchDispatchRunMeta $Dir
    if (-not [string]::IsNullOrWhiteSpace([string]$facts.path) -and [IO.Directory]::Exists([string]$facts.path)) {
        $facts.bytes = Measure-OrchDispatchDirBytes ([string]$facts.path)
    }
    return $facts
}

function Get-OrchDispatchRunDirs {
    param([string] $Root, $Profiles = @())
    $root = Get-OrchDispatchFullPath $Root
    $bases = New-Object 'System.Collections.Generic.List[string]'
    $baseSeen = @{}
    $rootBase = Join-Path (Join-Path $root 'artifacts') 'agent-bridge'
    foreach ($base in @($rootBase, (Join-Path $rootBase 'runs'))) {
        $key = ([string]$base).ToLowerInvariant()
        if (-not $baseSeen.ContainsKey($key)) { $baseSeen[$key] = $true; $bases.Add($base) }
    }
    foreach ($p in @($Profiles)) {
        if ($null -eq $p) { continue }
        foreach ($basePath in @([string]$p.lab, [string]$p.cwd)) {
            if ([string]::IsNullOrWhiteSpace($basePath)) { continue }
            # A git checkout is the live repo, not a DeepSeek lab. Scanning it would
            # attribute every run in the repo to every chat that shares that cwd.
            $git = Join-Path $basePath '.git'
            if ([IO.File]::Exists($git) -or [IO.Directory]::Exists($git)) { continue }
            $base = Join-Path (Join-Path $basePath 'artifacts') 'agent-bridge'
            foreach ($candidate in @($base, (Join-Path $base 'runs'))) {
                $key = ([string]$candidate).ToLowerInvariant()
                if (-not $baseSeen.ContainsKey($key)) { $baseSeen[$key] = $true; $bases.Add($candidate) }
            }
        }
    }
    $out = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    foreach ($base in @($bases.ToArray())) {
        if (-not [IO.Directory]::Exists($base)) { continue }
        try { if (([IO.File]::GetAttributes($base) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue } } catch { continue }
        try { $dirs = @([IO.Directory]::GetDirectories($base)) } catch { continue }
        foreach ($d in $dirs) {
            if ([IO.Path]::GetFileName($d) -notmatch '^\d{8}-\d{6}-\d+$') { continue }
            try { if (([IO.File]::GetAttributes($d) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue } } catch { continue }
            $key = ([string]$d).ToLowerInvariant()
            if (-not $seen.ContainsKey($key)) { $seen[$key] = $true; $out.Add($d) }
        }
    }
    return @($out.ToArray() | Sort-Object { [IO.Path]::GetFileName($_) } -Descending)
}

function Set-OrchDispatchProfileRun {
    param($Profile, $Facts, [string] $Dir = '')
    if ($null -eq $Profile -or $null -eq $Facts) { return $Profile }
    $path = $Dir
    if ([string]::IsNullOrWhiteSpace($path) -and $null -ne $Facts.PSObject.Properties['path']) { $path = [string]$Facts.path }
    $session = ''
    if ($null -ne $Facts.PSObject.Properties['sessionId']) { $session = [string]$Facts.sessionId }
    $bytes = [long]0
    if ($null -ne $Facts.PSObject.Properties['bytes']) { $bytes = [long]$Facts.bytes }
    $Profile.sessionId = $session
    $Profile.deepseekSessionId = $session
    $Profile.sessionBytes = $bytes
    $Profile.sessionRunDir = $path
    return $Profile
}

function Get-OrchDispatchRunSortKey {
    param([string] $Dir, [string] $Start)
    $leaf = ''
    try { $leaf = [IO.Path]::GetFileName([string]$Dir) } catch { $leaf = '' }
    if ($leaf -match '^(\d{8}-\d{6})-(\d+)$') {
        $n = 0
        if ([int]::TryParse($Matches[2], [ref]$n)) {
            return ($Matches[1] + '-' + $n.ToString('D10', [Globalization.CultureInfo]::InvariantCulture))
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($Start)) { return $Start }
    return $leaf
}

function Test-OrchDispatchRunMatchesProfile {
    param($Profile, $Facts, [string] $Dir, $RunLeaves = $null)
    if ($null -eq $Profile -or $null -eq $Facts) { return $false }
    $hay = [string]$Profile.handoffText
    $checkHay = $true
    if ($null -ne $RunLeaves -and $RunLeaves -is [System.Collections.IDictionary]) {
        $leaf = [IO.Path]::GetFileName([string]$Dir)
        if ($leaf -match '^\d{8}-\d{6}-\d+$' -and -not $RunLeaves.Contains($leaf)) { $checkHay = $false }
    }
    if ($checkHay -and -not [string]::IsNullOrWhiteSpace($hay)) {
        $normHay = $hay -replace '\\', '/'
        foreach ($needle in @($Dir, (Join-Path ([string]$Dir) 'task.txt'))) {
            if ([string]::IsNullOrWhiteSpace([string]$needle)) { continue }
            if ($hay.IndexOf([string]$needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true }
            if ($normHay.IndexOf((([string]$needle) -replace '\\', '/'), [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $true }
        }
    }
    $pairs = @([string]$Profile.lab, [string]$Profile.cwd)
    foreach ($runPath in @([string]$Facts.workDir)) {
        if ([string]::IsNullOrWhiteSpace($runPath)) { continue }
        $right = (($runPath -replace '\\', '/').Trim().TrimEnd('/')).ToLowerInvariant()
        foreach ($pair in @($pairs)) {
            if ([string]::IsNullOrWhiteSpace($pair)) { continue }
            $left = (($pair -replace '\\', '/').Trim().TrimEnd('/')).ToLowerInvariant()
            if ($left -eq $right) { return $true }
        }
    }
    try {
        $bridge = [IO.Path]::GetDirectoryName([string]$Dir)
        if (-not [string]::IsNullOrWhiteSpace($bridge) -and [IO.Path]::GetFileName($bridge) -ieq 'agent-bridge') {
            $artifactsDir = [IO.Path]::GetDirectoryName($bridge)
            $derivedLab = [IO.Path]::GetDirectoryName($artifactsDir)
            $left = (($derivedLab -replace '\\', '/').Trim().TrimEnd('/')).ToLowerInvariant()
            foreach ($pair in @($pairs)) {
                if ([string]::IsNullOrWhiteSpace($pair)) { continue }
                $right = (($pair -replace '\\', '/').Trim().TrimEnd('/')).ToLowerInvariant()
                if ($left -eq $right) { return $true }
            }
        }
    } catch { }
    return $false
}
