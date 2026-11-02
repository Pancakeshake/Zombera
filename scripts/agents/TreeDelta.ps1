<#
.SYNOPSIS
    What a bridge run or batch changed on disk. Dot-sourced by Invoke-DeepSeek.ps1 and Invoke-DeepSeekBatch.ps1.

.DESCRIPTION
    Two tools, both read-only towards the repo they look at:

    Get-TreeSnapshot / Compare-TreeSnapshot
        Every dirty or untracked path of a git work tree, with size, write time and a SHA-1 of the
        content. Comparing two snapshots finds a further edit to an already-dirty file, which a
        diff of `git status` lines cannot see. Uses --no-optional-locks, so it never takes
        index.lock from another chat's git.

    New-LabBaseline / Get-LabChanges
        A private git repo in the run dir whose work tree is the lab. One commit before the run,
        `git add -A` after it, and the exact diff between them. The lab's own .git, if any, is
        never touched, and the bridge's evidence folder is left out.

    Limits: a file over 64 MB is compared by size and write time only. A path that is dirty before
    and after with the same size, write time and hash counts as unchanged. Who made a change is not
    known here; the batch splits by what its tasks' file tools named.
#>

$script:HashLimitBytes = 64MB

function Get-ContentHash([System.IO.FileInfo] $File) {
    if ($File.Length -gt $script:HashLimitBytes) { return $null }
    try {
        $sha = [System.Security.Cryptography.SHA1]::Create()
        $stream = [System.IO.File]::Open($File.FullName, 'Open', 'Read', 'ReadWrite, Delete')
        try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') } finally { $stream.Dispose(); $sha.Dispose() }
    }
    catch { return 'unreadable' }
}

function Get-PathState([string] $Top, [string] $Path, [string] $Status) {
    $full = Join-Path $Top ($Path -replace '/', '\')
    $info = New-Object System.IO.FileInfo($full)
    if (-not $info.Exists) { return @{ status = $Status; exists = $false } }
    return @{ status = $Status; exists = $true; size = $info.Length; time = $info.LastWriteTimeUtc.Ticks; hash = (Get-ContentHash $info) }
}

# @{ ok; reason; top; prefix; paths = @{ 'repo/relative/path' = state } }
function Get-TreeSnapshot([string] $Dir) {
    $ErrorActionPreference = 'Continue'
    $top = (& git -C $Dir rev-parse --show-toplevel 2>$null)
    if ($LASTEXITCODE -ne 0 -or -not $top) { return @{ ok = $false; reason = "not a git work tree: $Dir"; paths = @{} } }
    $top = $top.Trim() -replace '/', '\'
    $prefix = "$(& git -C $Dir rev-parse --show-prefix 2>$null)".Trim()
    # git writes paths as UTF-8; PowerShell 5.1 would read them in the OEM code page.
    $encoding = [Console]::OutputEncoding
    try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
    try { $raw = & git -C $Dir --no-optional-locks status --porcelain=v1 -z --untracked-files=all 2>$null }
    finally { try { [Console]::OutputEncoding = $encoding } catch { } }
    $fields = ("$($raw -join "`n")" -split "`0")
    $paths = @{}
    for ($i = 0; $i -lt $fields.Count; $i++) {
        $f = $fields[$i].TrimStart("`n")
        if ($f.Length -lt 4) { continue }
        $status = $f.Substring(0, 2)
        $paths[$f.Substring(3)] = Get-PathState $top $f.Substring(3) $status
        if ($status -match '[RC]') { $i++ }
    }
    return @{ ok = $true; reason = ''; top = $top; prefix = $prefix; paths = $paths }
}

function Test-SameState($a, $b) {
    if ($a.exists -ne $b.exists) { return $false }
    if (-not $a.exists) { return $true }
    if ($a.size -eq $b.size -and $a.time -eq $b.time) { return $true }
    return $a.size -eq $b.size -and $a.hash -and $a.hash -eq $b.hash
}

# Each change as @{ change = added|modified|deleted|reverted; path }. A path clean in both is not listed.
function Compare-TreeSnapshot($Before, $After) {
    $changes = New-Object System.Collections.ArrayList
    $all = @($Before.paths.Keys) + @($After.paths.Keys) | Sort-Object -Unique
    foreach ($p in $all) {
        $b = $Before.paths[$p]
        $a = $After.paths[$p]
        if ($b -and $a -and (Test-SameState $b $a)) { continue }
        $change = 'modified'
        if (-not $a) { $change = 'reverted' }
        elseif (-not $a.exists) { $change = 'deleted' }
        elseif (($b -and -not $b.exists) -or (-not $b -and $a.status -eq '??')) { $change = 'added' }
        [void]$changes.Add([ordered]@{ change = $change; path = $p })
    }
    return $changes
}

# Splits the changes into those a task's file tool named ('<change> <path>  <- ids') and the rest.
# $Named maps a filesWritten path (relative to the work dir, or absolute) to task ids. Paths under
# $Ignore (the batch's own output and run dirs) are left out of both.
function Split-BatchChanges($Before, $After, $Named, [string[]] $Ignore = @()) {
    if (-not $Before.ok -or -not $After.ok) { return @(), @() }
    $top = $Before.top.TrimEnd('\') + '\'
    $skip = @($Ignore | Where-Object { $_ } | ForEach-Object { $_.TrimEnd('\') + '\' })
    $byPath = @{}
    foreach ($k in $Named.Keys) {
        $p = [string]$k -replace '/', '\'
        if ([System.IO.Path]::IsPathRooted($p)) {
            if (-not $p.StartsWith($top, [System.StringComparison]::OrdinalIgnoreCase)) { continue }
            $p = $p.Substring($top.Length)
        }
        else { $p = $Before.prefix + $p }
        $byPath[($p -replace '\\', '/').ToLowerInvariant()] = @($Named[$k]) -join ','
    }
    $mine = @(); $other = @()
    foreach ($c in (Compare-TreeSnapshot $Before $After)) {
        $full = $top + ($c.path -replace '/', '\')
        if (@($skip | Where-Object { $full.StartsWith($_, [System.StringComparison]::OrdinalIgnoreCase) }).Count) { continue }
        $ids = $byPath[$c.path.ToLowerInvariant()]
        if ($ids) { $mine += ('{0} {1}  <- {2}' -f $c.change, $c.path, $ids) } else { $other += ('{0} {1}' -f $c.change, $c.path) }
    }
    return $mine, $other
}

function Invoke-BaselineGit([string] $GitDir, [string] $Lab, [string[]] $GitArgs) {
    $ErrorActionPreference = 'Continue'
    $out = & git --git-dir=$GitDir --work-tree=$Lab -c core.autocrlf=false -c core.safecrlf=false -c user.name=bridge -c user.email=bridge@localhost @GitArgs 2>&1
    return @{ exit = $LASTEXITCODE; out = ($out | Out-String) }
}

# The bridge's own evidence folder, relative to the lab, is left out of both commits.
function New-LabBaseline([string] $Lab, [string] $RunDir, [string] $EvidenceDir) {
    $t = Get-Date
    $gitDir = Join-Path $RunDir 'lab-baseline.git'
    $exclude = ':(exclude)' + ((Resolve-Path $EvidenceDir).Path.Substring((Resolve-Path $Lab).Path.TrimEnd('\').Length).TrimStart('\') -replace '\\', '/')
    $base = @{ gitDir = $gitDir; lab = $Lab; exclude = $exclude; ok = $false; seconds = 0; error = '' }
    $steps = @(@('init', '-q'), @('add', '-A', '--', '.', $exclude), @('commit', '-q', '--allow-empty', '--no-verify', '-m', 'baseline'))
    foreach ($s in $steps) {
        $r = Invoke-BaselineGit $gitDir $Lab $s
        if ($r.exit -ne 0) { $base.error = "git $($s[0]) failed: $($r.out.Trim())"; break }
    }
    $base.ok = -not $base.error
    $base.seconds = [math]::Round(((Get-Date) - $t).TotalSeconds, 1)
    return $base
}

function Get-LabChanges($Base, [string] $RunDir) {
    if (-not $Base.ok) { return [ordered]@{ ok = $false; error = $Base.error } }
    $t = Get-Date
    $diffFile = Join-Path $RunDir 'lab.diff'
    $null = Invoke-BaselineGit $Base.gitDir $Base.lab @('add', '-A', '--', '.', $Base.exclude)
    $names = Invoke-BaselineGit $Base.gitDir $Base.lab @('diff', '--cached', '--name-status', '--no-renames', 'HEAD')
    $null = Invoke-BaselineGit $Base.gitDir $Base.lab @('diff', '--cached', '--binary', '--no-renames', "--output=$diffFile", 'HEAD')
    $kinds = @{ A = 'added'; M = 'modified'; D = 'deleted'; T = 'modified' }
    $list = @($names.out -split "`r?`n" | Where-Object { $_ -match "^([AMDT])\t(.+)$" } | ForEach-Object { '{0} {1}' -f $kinds[$Matches[1]], $Matches[2] })
    return [ordered]@{
        ok = ($names.exit -eq 0); error = $(if ($names.exit -ne 0) { $names.out.Trim() } else { '' })
        count = $list.Count; changes = @($list | Select-Object -First 200); diff = $diffFile
        baselineSec = $Base.seconds; diffSec = [math]::Round(((Get-Date) - $t).TotalSeconds, 1)
    }
}
