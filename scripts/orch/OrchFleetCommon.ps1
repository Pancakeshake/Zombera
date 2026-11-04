# OrchFleetCommon.ps1 - path safety, git object reads, globs and fleet config.
# Windows PowerShell 5.1 only. Git here is read-only except inside a lab we own.

function Test-OrchFleetArea {
    param([string] $Area)
    if ([string]::IsNullOrWhiteSpace($Area)) { return $false }
    return ($Area -cmatch '^[a-z0-9-]{1,40}$')
}

function Assert-OrchFleetArea {
    param([string] $Area)
    if (-not (Test-OrchFleetArea $Area)) { Throw-Orch 3 "fleet: area must be [a-z0-9-]{1,40}: $Area" }
    return $Area
}

function Get-OrchFleetRoot {
    param([string] $FleetRoot)
    $root = $FleetRoot
    if ([string]::IsNullOrWhiteSpace($root)) { $root = $env:ORCH_FLEET_ROOT }
    if ([string]::IsNullOrWhiteSpace($root)) { $root = 'A:\ZomberaTemp\fleet' }
    return [IO.Path]::GetFullPath($root).TrimEnd('\')
}

function Test-OrchPathWithin {
    param([string] $Parent, [string] $Child)
    if ([string]::IsNullOrWhiteSpace($Parent) -or [string]::IsNullOrWhiteSpace($Child)) { return $false }
    $p = [IO.Path]::GetFullPath($Parent).TrimEnd('\')
    $c = [IO.Path]::GetFullPath($Child).TrimEnd('\')
    if ($p -eq $c) { return $false }
    return $c.StartsWith($p + '\', [StringComparison]::OrdinalIgnoreCase)
}

function Test-OrchReparse {
    param([string] $Path)
    try {
        $attr = [IO.File]::GetAttributes($Path)
        return (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0)
    } catch { return $false }
}

# Every component from the drive to the path, so a junction above the target is seen too.
function Test-OrchReparseAncestors {
    param([string] $Path)
    $full = [IO.Path]::GetFullPath($Path)
    $parts = @($full.TrimEnd('\') -split '\\')
    $at = ''
    foreach ($part in $parts) {
        if ([string]::IsNullOrWhiteSpace($part)) { continue }
        if ($at -eq '') { $at = $part + '\' } else { $at = Join-Path $at $part }
        if (Test-OrchReparse $at) { return $at }
    }
    return ''
}

function Test-OrchNoReparsePath {
    param([string] $Path)
    return [string]::IsNullOrWhiteSpace((Test-OrchReparseAncestors $Path))
}

# A read-only walk that stops at a reparse point instead of following it.
function Get-OrchSafeTreeSummary {
    param([string] $Path)
    $result = [ordered]@{ files = 0; bytes = [long]0; reparse = @(); error = '' }
    if (-not [IO.Directory]::Exists($Path)) { $result.error = 'missing'; return $result }
    $stack = New-Object System.Collections.Stack
    $stack.Push($Path)
    while ($stack.Count -gt 0) {
        $dir = [string]$stack.Pop()
        try { $items = @([IO.Directory]::EnumerateFileSystemEntries($dir)) } catch { $result.error = $_.Exception.Message; continue }
        foreach ($item in $items) {
            try { $attr = [IO.File]::GetAttributes($item) } catch { continue }
            if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { $result.reparse += $item; continue }
            if (($attr -band [IO.FileAttributes]::Directory) -ne 0) { $stack.Push($item) }
            else {
                $result.files++
                try { $result.bytes += ([IO.FileInfo]$item).Length } catch { }
            }
        }
    }
    $result.reparse = @($result.reparse)
    return $result
}

function Assert-OrchNoReparseTree {
    param([string] $Path)
    $summary = Get-OrchSafeTreeSummary $Path
    if (@($summary.reparse).Count -gt 0) {
        Throw-Orch 2 ("refusing: reparse point inside {0}: {1}" -f $Path, (@($summary.reparse) -join ', '))
    }
}

function ConvertTo-OrchProcessArg {
    param([string] $Value)
    if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }
    return $Value
}

function Invoke-OrchGitText {
    param([string] $Repo, [string[]] $GitArgs)
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $raw = @(& git -C $Repo @GitArgs 2>&1) } finally { $ErrorActionPreference = $old }
    $code = $LASTEXITCODE
    $lines = @($raw | ForEach-Object { [string]$_ })
    return [pscustomobject]@{ exit = $code; lines = $lines; out = ($lines -join "`n") }
}

function Get-OrchGitHead {
    param([string] $Repo)
    $r = Invoke-OrchGitText $Repo @('rev-parse', 'HEAD')
    if ($r.exit -ne 0) { Throw-Orch 2 "git: cannot read HEAD of $Repo :: $($r.out)" }
    return $r.out.Trim()
}

# Read a tree object through cat-file only, so a source is never addressed by any
# write-capable command. Returns path -> @{ mode; type; sha }.
function Get-OrchGitTree {
    param([string] $Repo, [string] $Commit)
    $r = Invoke-OrchGitText $Repo @('rev-parse', ($Commit + '^{tree}'))
    if ($r.exit -ne 0) { Throw-Orch 2 "git: cannot read tree of $Commit in ${Repo} :: $($r.out)" }
    $rootSha = $r.out.Trim()
    $map = @{}
    $stack = New-Object System.Collections.Stack
    $stack.Push([pscustomobject]@{ Prefix = ''; Sha = $rootSha })
    while ($stack.Count -gt 0) {
        $node = $stack.Pop()
        $tree = Invoke-OrchGitText $Repo @('cat-file', '-p', [string]$node.Sha)
        if ($tree.exit -ne 0) { Throw-Orch 2 "git: cannot read tree $($node.Sha) :: $($tree.out)" }
        foreach ($line in @($tree.lines)) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            $m = [regex]::Match($line, '^(?<mode>[0-9]+) (?<type>[a-z]+) (?<sha>[0-9a-f]+)\t(?<name>.+)$')
            if (-not $m.Success) { continue }
            $mode = [string]$m.Groups['mode'].Value
            $type = [string]$m.Groups['type'].Value
            $sha = [string]$m.Groups['sha'].Value
            $name = [string]$m.Groups['name'].Value
            $path = if ($node.Prefix) { $node.Prefix + '/' + $name } else { $name }
            if ($mode -eq '120000') { Throw-Orch 2 "git: source contains a symbolic link, refusing: $path" }
            if ($type -eq 'commit' -or $mode -eq '160000') { Throw-Orch 2 "git: source contains a submodule, refusing: $path" }
            if ($type -eq 'tree') { $stack.Push([pscustomobject]@{ Prefix = $path; Sha = $sha }) }
            elseif ($type -eq 'blob') { $map[$path] = [pscustomobject]@{ mode = $mode; type = $type; sha = $sha } }
        }
    }
    return $map
}

# Binary-safe blob to a file. The caller has already checked the destination.
function Save-OrchGitBlob {
    param([string] $Repo, [string] $Sha, [string] $Path)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.Arguments = (@('-C', $Repo, 'cat-file', 'blob', $Sha) | ForEach-Object { ConvertTo-OrchProcessArg ([string]$_) }) -join ' '
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $fs = [IO.File]::Create($Path)
    try { $p.StandardOutput.BaseStream.CopyTo($fs) }
    finally { $fs.Dispose() }
    $err = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) { Throw-Orch 2 "git: cannot read blob $Sha :: $err" }
}

# Git's pathspecs accept commas in a list; this is our own splitter, not git's.
function Split-OrchFleetList {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return @() }
    return @($Text -split '[,;\r\n]+' | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
}

function ConvertTo-OrchPathKey {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    $p = $Path.Trim() -replace '\\', '/'
    while ($p.StartsWith('./')) { $p = $p.Substring(2) }
    return $p.TrimStart('/')
}

function ConvertTo-OrchGlobRegex {
    param([string] $Glob)
    $g = ConvertTo-OrchPathKey $Glob
    if ($g.EndsWith('/')) { $g += '**' }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('^')
    $i = 0
    while ($i -lt $g.Length) {
        $c = $g[$i]
        if ($c -eq '*') {
            if (($i + 1) -lt $g.Length -and $g[$i + 1] -eq '*') {
                $i++
                if (($i + 1) -lt $g.Length -and $g[$i + 1] -eq '/') { $i++; [void]$sb.Append('(?:.*/)?') }
                else { [void]$sb.Append('.*') }
            } else { [void]$sb.Append('[^/]*') }
        } elseif ($c -eq '?') { [void]$sb.Append('[^/]') }
        else { [void]$sb.Append([regex]::Escape([string]$c)) }
        $i++
    }
    [void]$sb.Append('$')
    return $sb.ToString()
}

function Test-OrchGlobMatch {
    param([string] $Glob, [string] $Path)
    $key = ConvertTo-OrchPathKey $Path
    if ([string]::IsNullOrWhiteSpace($key)) { return $false }
    try { return ($key -match (ConvertTo-OrchGlobRegex $Glob)) } catch { return $false }
}

function Get-OrchGlobStaticPrefix {
    param([string] $Glob)
    $g = ConvertTo-OrchPathKey $Glob
    $star = $g.IndexOf('*')
    if ($star -lt 0) { return $g }
    $p = $g.Substring(0, $star)
    $slash = $p.LastIndexOf('/')
    if ($slash -lt 0) { return '' }
    return $p.Substring(0, $slash + 1)
}

function Test-OrchGlobOverlap {
    param([string] $A, [string] $B)
    $a = ConvertTo-OrchPathKey $A
    $b = ConvertTo-OrchPathKey $B
    if ($a -eq $b) { return $true }
    $pa = Get-OrchGlobStaticPrefix $a
    $pb = Get-OrchGlobStaticPrefix $b
    if ($pa -eq '' -or $pb -eq '') { return $true }
    return ($pa.StartsWith($pb, [StringComparison]::OrdinalIgnoreCase) -or $pb.StartsWith($pa, [StringComparison]::OrdinalIgnoreCase))
}

function Read-OrchFleetConfig {
    param([string] $Root)
    $config = [ordered]@{
        maxWorkers = 10; maxHeavy = 3; minFreeGB = 8; maxCpuPct = 85
    }
    $candidates = @((Join-Path $Root 'fleet\config.json'), (Join-Path $Root 'fleet.json'), (Join-Path $Root 'config.json'))
    $path = ''
    foreach ($c in $candidates) { if ([IO.File]::Exists($c)) { $path = $c; break } }
    if (-not [string]::IsNullOrWhiteSpace($path)) {
        try {
            $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop
            foreach ($name in @('maxWorkers', 'maxHeavy', 'minFreeGB', 'maxCpuPct')) {
                if ($null -ne $raw.PSObject.Properties[$name]) { $config[$name] = $raw.$name }
            }
        } catch { Throw-Orch 5 "fleet: config is invalid: $($_.Exception.Message)" }
    }
    foreach ($pair in @(
        @('ORCH_FLEET_MAX_WORKERS', 'maxWorkers'), @('ORCH_FLEET_MAX_HEAVY', 'maxHeavy'),
        @('ORCH_FLEET_MIN_FREE_GB', 'minFreeGB'), @('ORCH_FLEET_MAX_CPU_PCT', 'maxCpuPct')
    )) {
        $value = [Environment]::GetEnvironmentVariable($pair[0])
        if (-not [string]::IsNullOrWhiteSpace($value)) { $config[$pair[1]] = $value }
    }
    return [pscustomobject]$config
}

function Get-OrchFleetResourceSample {
    param([string] $Root, $Config)
    $free = $null
    $cpu = $null
    $testFree = $env:ORCH_TEST_FLEET_FREE_GB
    if ([string]::IsNullOrWhiteSpace($testFree)) { $testFree = $env:ORCH_TEST_FLEET_FREE_RAM_GB }
    $testCpu = $env:ORCH_TEST_FLEET_CPU_PCT
    if ([string]::IsNullOrWhiteSpace($testCpu)) { $testCpu = $env:ORCH_TEST_FLEET_CPU }
    if ((Test-OrchUnderTestState $Root) -and $null -ne $Config) {
        if ($null -eq $testFree -and $null -ne $Config.PSObject.Properties['testFreeRamGB']) { $testFree = [string]$Config.testFreeRamGB }
        if ($null -eq $testCpu -and $null -ne $Config.PSObject.Properties['testCpuPct']) { $testCpu = [string]$Config.testCpuPct }
    }
    if ((Test-OrchUnderTestState $Root) -and -not [string]::IsNullOrWhiteSpace($testFree)) {
        $v = 0.0; if ([double]::TryParse($testFree, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$v)) { $free = $v }
    }
    if ((Test-OrchUnderTestState $Root) -and -not [string]::IsNullOrWhiteSpace($testCpu)) {
        $v = 0.0; if ([double]::TryParse($testCpu, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$v)) { $cpu = $v }
    }
    if ($null -eq $free) {
        try {
            $os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
            if ($null -ne $os) { $free = [math]::Round([double]$os.FreePhysicalMemory / 1048576.0, 1) }
        } catch { }
    }
    if ($null -eq $cpu) {
        try {
            $row = Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'" -ErrorAction SilentlyContinue
            if ($null -ne $row) { $cpu = [double]$row.PercentProcessorTime }
        } catch { }
    }
    return [pscustomobject]@{ freeRamGB = $free; cpuPct = $cpu }
}

function Test-OrchBlenderAlive {
    return [bool](Get-Process -Name blender -ErrorAction SilentlyContinue)
}
