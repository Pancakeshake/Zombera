# OrchSlotCheck.ps1 - slot.json parsing and the offline checks shared by check, run and queue go.
# Windows PowerShell 5.1. Read-only: this file never writes the repo or the orch store.

function ConvertTo-OrchSlotPathKey {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    $p = $Path.Trim() -replace '\\', '/'
    while ($p.StartsWith('./')) { $p = $p.Substring(2) }
    return $p.TrimStart('/')
}

function Get-OrchSlotSha256 {
    param([string] $Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [IO.File]::ReadAllBytes($Path)
        return ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
    } finally { $sha.Dispose() }
}

function ConvertFrom-OrchSlotGitPath {
    param([string] $Path)
    $p = [string]$Path
    if ($p.StartsWith('"') -and $p.EndsWith('"') -and $p.Length -ge 2) {
        $p = $p.Substring(1, $p.Length - 2).Replace('\"', '"').Replace('\\', '\')
    }
    return (ConvertTo-OrchSlotPathKey $p)
}

# Parse only; a broken file yields ParseError and empty fields instead of throwing.
function Read-OrchSlotBookingData {
    param([string] $Path)
    $data = [pscustomobject]@{
        path = ''; dir = ''; id = ''; actor = ''; expectedHead = ''; patch = ''; patchPath = ''
        patchSha256 = ''; testFilter = ''; testFilterType = ''; hook = ''; hookPath = ''
        hookTimeoutSec = 1800; hookTimeoutValid = $true; reloadWaitSeconds = 0
        labRoot = ''; parseError = ''
    }
    if ([string]::IsNullOrWhiteSpace($Path)) { $data.parseError = 'slot path is required'; return $data }
    try { $data.path = [IO.Path]::GetFullPath($Path) } catch { $data.parseError = 'slot path is invalid'; return $data }
    if (-not [IO.File]::Exists($data.path)) { $data.parseError = "slot file not found: $Path"; return $data }
    $data.dir = [IO.Path]::GetDirectoryName($data.path)
    try { $doc = [IO.File]::ReadAllText($data.path, [Text.Encoding]::UTF8) | ConvertFrom-Json -ErrorAction Stop }
    catch { $data.parseError = 'slot.json is not valid JSON'; return $data }
    if ($null -eq $doc -or $doc -isnot [pscustomobject]) { $data.parseError = 'slot.json must be a JSON object'; return $data }
    foreach ($name in @('id', 'actor', 'expectedHead', 'patch', 'patchSha256', 'testFilter', 'testFilterType', 'hook')) {
        if ($null -ne $doc.PSObject.Properties[$name]) { $data.$name = [string]$doc.$name }
    }
    if ($null -ne $doc.PSObject.Properties['hookTimeoutSec']) {
        $seconds = 0
        if ([int]::TryParse([string]$doc.hookTimeoutSec, [ref]$seconds) -and $seconds -gt 0 -and $seconds -le 86400) {
            $data.hookTimeoutSec = $seconds
        } else { $data.hookTimeoutValid = $false }
    }
    if ($null -ne $doc.PSObject.Properties['reloadWaitSeconds']) {
        $wait = 0
        if ([int]::TryParse([string]$doc.reloadWaitSeconds, [ref]$wait) -and $wait -gt 0 -and $wait -le 3600) {
            $data.reloadWaitSeconds = $wait
        }
    }
    if ($data.patch) {
        try {
            $data.patchPath = if ([IO.Path]::IsPathRooted($data.patch)) { [IO.Path]::GetFullPath($data.patch) }
                else { [IO.Path]::GetFullPath((Join-Path $data.dir $data.patch)) }
        } catch { $data.patchPath = '' }
    }
    if ($data.hook) {
        try {
            $data.hookPath = if ([IO.Path]::IsPathRooted($data.hook)) { [IO.Path]::GetFullPath($data.hook) }
                else { [IO.Path]::GetFullPath((Join-Path $data.dir $data.hook)) }
        } catch { $data.hookPath = '' }
    }
    try { $data.labRoot = Resolve-OrchRecipeLabRoot $data.dir }
    catch { $data.labRoot = '' }
    return $data
}

function Get-OrchSlotPatchFacts {
    param([string] $Path, [string] $RepoRoot)
    $facts = [pscustomobject]@{
        Paths = @(); New = @(); Deleted = @(); Renames = @(); Code = $false
        AddedLines = @{}; Text = ''
    }
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $facts }
    try { $facts.Text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) } catch { return $facts }
    $paths = New-Object 'System.Collections.Generic.List[string]'
    $new = New-Object 'System.Collections.Generic.List[string]'
    $deleted = New-Object 'System.Collections.Generic.List[string]'
    $renames = New-Object 'System.Collections.Generic.List[object]'
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $summary = Invoke-OrchGitText $RepoRoot @('apply', '--summary', $Path)
    if ($summary.exit -eq 0) {
        foreach ($line in @($summary.lines)) {
            $line = ([string]$line).Trim()
            $m = [regex]::Match($line, '^create mode \d+ (.+)$')
            if ($m.Success) {
                $p = ConvertFrom-OrchSlotGitPath $m.Groups[1].Value
                if ($p) { [void]$new.Add($p); if ($seen.Add($p)) { [void]$paths.Add($p) } }
                continue
            }
            $m = [regex]::Match($line, '^delete mode \d+ (.+)$')
            if ($m.Success) {
                $p = ConvertFrom-OrchSlotGitPath $m.Groups[1].Value
                if ($p) { [void]$deleted.Add($p); if ($seen.Add($p)) { [void]$paths.Add($p) } }
                continue
            }
            $m = [regex]::Match($line, '^rename (.+?) => (.+?) (\([0-9]+%\))?$')
            if ($m.Success) {
                $old = ConvertFrom-OrchSlotGitPath $m.Groups[1].Value
                $to = ConvertFrom-OrchSlotGitPath $m.Groups[2].Value
                if ($old -and $to) {
                    [void]$renames.Add([pscustomobject]@{ old = $old; new = $to })
                    [void]$new.Add($to); [void]$deleted.Add($old)
                    if ($seen.Add($old)) { [void]$paths.Add($old) }
                    if ($seen.Add($to)) { [void]$paths.Add($to) }
                }
            }
        }
    }
    $numstat = Invoke-OrchGitText $RepoRoot @('apply', '--numstat', $Path)
    if ($numstat.exit -eq 0) {
        foreach ($line in @($numstat.lines)) {
            $line = ([string]$line).Trim()
            $m = [regex]::Match($line, '^(?:\d+|-)\t(?:\d+|-)\t(.+)$')
            if (-not $m.Success) { continue }
            $raw = $m.Groups[1].Value.Trim()
            if ($raw.Contains('=>')) { continue }
            $p = ConvertFrom-OrchSlotGitPath $raw
            if ($p -and $seen.Add($p)) { [void]$paths.Add($p) }
        }
    }
    $added = @{}
    $current = ''
    foreach ($line in @($facts.Text -split "`r?`n")) {
        if ($line -match '^\+\+\+ b/(.+)$') { $current = ConvertFrom-OrchSlotGitPath $Matches[1]; continue }
        if ($line -match '^\+\+\+ /dev/null\s*$') { $current = ''; continue }
        if ($current -and $line.StartsWith('+') -and -not $line.StartsWith('+++')) {
            if ($current -match '(?i)\.cs$') {
                if (-not $added.ContainsKey($current)) { $added[$current] = @() }
                $added[$current] += $line.Substring(1)
            }
        }
    }
    $code = $false
    foreach ($p in $paths) {
        if ($p -match '(?i)\.(cs|asmdef|asmref|rsp)$') { $code = $true; break }
    }
    return [pscustomobject]@{
        Paths = @($paths.ToArray()); New = @($new.ToArray()); Deleted = @($deleted.ToArray())
        Renames = @($renames.ToArray()); Code = $code; AddedLines = $added; Text = $facts.Text
    }
}

function Get-OrchSlotGrepPaths {
    param([string] $RepoRoot, [string] $Needle)
    $set = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    if ([string]::IsNullOrWhiteSpace($Needle)) { return ,$set }
    $r = Invoke-OrchGitText $RepoRoot @('grep', '-l', '-F', '-e', $Needle, '--', '*.cs')
    if ($r.exit -eq 0) {
        foreach ($line in @($r.lines)) {
            $p = ConvertFrom-OrchSlotGitPath $line
            if ($p) { [void]$set.Add($p) }
        }
    }
    return ,$set
}

function Test-OrchSlotFilterMatch {
    param([string] $RepoRoot, [string] $Filter, [string] $FilterType, $Facts)
    if ([string]::IsNullOrWhiteSpace($Filter)) { return $false }
    $type = [string]$FilterType
    if ([string]::IsNullOrWhiteSpace($type)) { $type = 'testName' }
    $needleSets = @()
    $needleGroups = @()
    if ($type -eq 'testName') {
        $parts = @($Filter.Split('.'))
        if ($parts.Count -lt 3) { return $false }
        $method = [string]$parts[$parts.Count - 1]
        $class = [string]$parts[$parts.Count - 2]
        $namespace = (@($parts[0..($parts.Count - 3)]) -join '.')
        foreach ($needle in @(('namespace ' + $namespace), ('class ' + $class), ($method + '('))) {
            $needleSets += ,(Get-OrchSlotGrepPaths $RepoRoot $needle)
            $needleGroups += ,@($needle)
        }
    } elseif ($type -eq 'namespace') {
        $union = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        $group = @(('namespace ' + $Filter), ('namespace ' + $Filter + '.'))
        foreach ($needle in $group) {
            foreach ($p in (Get-OrchSlotGrepPaths $RepoRoot $needle)) { [void]$union.Add($p) }
        }
        $needleSets += ,$union
        $needleGroups += ,$group
    } else {
        $last = @($Filter.Split('.'))[-1]
        $needleSets += ,(Get-OrchSlotGrepPaths $RepoRoot $last)
        $needleGroups += ,@($last)
    }
    for ($i = 0; $i -lt $needleSets.Count; $i++) {
        foreach ($key in @($Facts.AddedLines.Keys)) {
            foreach ($line in @($Facts.AddedLines[$key])) {
                foreach ($needle in @($needleGroups[$i])) {
                    if ($line.IndexOf($needle, [StringComparison]::Ordinal) -ge 0) { [void]$needleSets[$i].Add($key) }
                }
            }
        }
    }
    $first = $needleSets[0]
    foreach ($p in @($first)) {
        $inAll = $true
        for ($i = 1; $i -lt $needleSets.Count; $i++) {
            if (-not $needleSets[$i].Contains($p)) { $inAll = $false; break }
        }
        if ($inAll) { return $true }
    }
    return $false
}

function Test-OrchSlotBookingData {
    param([string] $Path, [string] $RepoRoot, [string[]] $Gates = @())
    $data = Read-OrchSlotBookingData $Path
    $reasons = New-Object 'System.Collections.Generic.List[string]'
    if ($data.parseError) { [void]$reasons.Add($data.parseError) }
    if (-not $data.labRoot -and $data.dir) {
        [void]$reasons.Add("slot folder must be under A:\ZomberaTemp: $($data.dir)")
    }
    foreach ($name in @('id', 'actor', 'expectedHead', 'patch', 'patchSha256')) {
        if ([string]::IsNullOrWhiteSpace([string]$data.$name)) { [void]$reasons.Add("missing required field: $name") }
    }
    if ($data.expectedHead -and $data.expectedHead -notmatch '^[0-9a-fA-F]{40}$') {
        [void]$reasons.Add('expectedHead must be 40 hex characters')
    }
    if ($data.patchSha256 -and $data.patchSha256 -notmatch '^[0-9a-fA-F]{64}$') {
        [void]$reasons.Add('patchSha256 must be 64 hex characters')
    }
    if (-not $data.hookTimeoutValid) { [void]$reasons.Add('hookTimeoutSec must be a positive integer') }
    $repo = [string]$RepoRoot
    if ([string]::IsNullOrWhiteSpace($repo)) { $repo = Get-OrchLiveRepoRoot }
    if (-not [IO.Directory]::Exists($repo)) {
        [void]$reasons.Add("repo root does not exist: $repo")
    }
    if ($data.expectedHead -match '^[0-9a-fA-F]{40}$' -and [IO.Directory]::Exists($repo)) {
        $head = Invoke-OrchGitText $repo @('rev-parse', 'HEAD')
        if ($head.exit -ne 0) { [void]$reasons.Add('cannot read HEAD: ' + (Get-OrchSlotFirstLine $head.out)) }
        elseif ($head.out.Trim() -ine $data.expectedHead) {
            [void]$reasons.Add("HEAD $(($head.out.Trim()).ToLowerInvariant()) does not equal expectedHead $($data.expectedHead.ToLowerInvariant())")
        }
    }
    $patchOk = $false
    if ($data.patch -and -not $data.patchPath) { [void]$reasons.Add('patch path is invalid') }
    elseif ($data.patchPath) {
        if (-not [IO.File]::Exists($data.patchPath)) { [void]$reasons.Add("patch file not found: $($data.patch)") }
        else {
            $patchOk = $true
            if ($data.patchSha256 -match '^[0-9a-fA-F]{64}$') {
                $actual = Get-OrchSlotSha256 $data.patchPath
                if ($actual -ine $data.patchSha256.ToLowerInvariant()) { [void]$reasons.Add('patchSha256 does not match the patch bytes') }
            }
        }
    }
    $facts = $null
    if ($patchOk -and [IO.Directory]::Exists($repo)) {
        $check = Invoke-OrchGitText $repo @('apply', '--check', $data.patchPath)
        if ($check.exit -ne 0) { [void]$reasons.Add('git apply --check failed: ' + (Get-OrchSlotFirstLine $check.out)) }
        try { $facts = Get-OrchSlotPatchFacts -Path $data.patchPath -RepoRoot $repo } catch { $facts = $null }
        if ($null -ne $facts) {
            $paths = @($facts.Paths)
            if ($paths.Count -gt 0) {
                $status = Invoke-OrchGitText $repo (@('status', '--porcelain', '--') + $paths)
                if ($status.exit -ne 0) { [void]$reasons.Add('git status failed: ' + (Get-OrchSlotFirstLine $status.out)) }
                else {
                    foreach ($line in @($status.lines)) {
                        if ([string]::IsNullOrWhiteSpace($line)) { continue }
                        $detail = if ($line.Length -gt 3) { $line.Substring(3).Trim() } else { $line }
                        [void]$reasons.Add("touched path is dirty: $detail")
                    }
                }
            }
            foreach ($p in @($facts.New)) {
                $full = Join-Path $repo ($p -replace '/', '\')
                if ([IO.File]::Exists($full) -or [IO.Directory]::Exists($full)) { [void]$reasons.Add("new path already exists: $p") }
            }
            # Unity writes a .meta for each new asset and folder; one the patch does not ship is dirt after rollback.
            $added = @(@($facts.New) | ForEach-Object { [string]$_ -replace '\\', '/' })
            $needMeta = @()
            foreach ($p in $added) {
                if ($p -notmatch '^Assets/' -or $p -match '\.meta$') { continue }
                $needMeta += "$p.meta"
                $dir = $p.Substring(0, $p.LastIndexOf('/'))
                while ($dir -ne 'Assets' -and -not [IO.Directory]::Exists((Join-Path $repo ($dir -replace '/', '\')))) {
                    $needMeta += "$dir.meta"; $dir = $dir.Substring(0, $dir.LastIndexOf('/'))
                }
            }
            $missingMeta = @($needMeta | Where-Object { $added -notcontains $_ })
            if ($missingMeta.Count -gt 0) { [void]$reasons.Add("new Assets path has no .meta in the patch: $($missingMeta[0])") }
        }
    }
    if ($data.hook) {
        if (-not $data.hookPath -or -not [IO.File]::Exists($data.hookPath)) { [void]$reasons.Add("hook file not found: $($data.hook)") }
    }
    if (@($Gates) -contains 'tests-pass' -and [string]::IsNullOrWhiteSpace($data.testFilter)) {
        [void]$reasons.Add('tests-pass gate requires testFilter')
    }
    if (-not [string]::IsNullOrWhiteSpace($data.testFilter)) {
        if ($null -eq $facts) { $facts = Get-OrchSlotPatchFacts -Path $data.patchPath -RepoRoot $repo }
        if (-not (Test-OrchSlotFilterMatch -RepoRoot $repo -Filter $data.testFilter -FilterType $data.testFilterType -Facts $facts)) {
            [void]$reasons.Add("testFilter matched no tests: $($data.testFilter) ($($data.testFilterType))")
        }
    }
    return [pscustomobject]@{ ok = ($reasons.Count -eq 0); reasons = @($reasons.ToArray()); data = $data }
}

function Get-OrchSlotFirstLine {
    param([string] $Text)
    foreach ($line in @(([string]$Text) -split "`r?`n")) {
        if (-not [string]::IsNullOrWhiteSpace($line)) {
            $t = $line.Trim()
            if ($t.Length -gt 160) { return $t.Substring(0, 160) }
            return $t
        }
    }
    return ''
}
