# OrchLab.ps1 - one separate git repo per area, copied from a source HEAD.
# Windows PowerShell 5.1 only. A lab is never a worktree and never links to its source.

function Read-OrchLabInfo {
    param([string] $Lab)
    $path = Join-Path $Lab 'lab.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop) } catch { return $null }
}

function Write-OrchLabInfo {
    param([string] $Lab, $Info)
    $path = Join-Path $Lab 'lab.json'
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $Info -Depth 8) + "`n")
}

function Get-OrchLabRegistryPath {
    param([string] $StateRoot)
    return (Join-Path (Join-Path $StateRoot 'fleet') 'labs.json')
}

function Read-OrchLabRegistry {
    param([string] $StateRoot)
    $map = [ordered]@{}
    $path = Get-OrchLabRegistryPath $StateRoot
    if (-not [IO.File]::Exists($path)) { return $map }
    try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop } catch { return $map }
    if ($null -eq $raw) { return $map }
    foreach ($p in $raw.PSObject.Properties) { $map[[string]$p.Name] = $p.Value }
    return $map
}

function Set-OrchLabRegistry {
    param([string] $StateRoot, [string] $Area, [string] $Lab, [string] $FleetRoot, [string] $SourceHead)
    $dir = Join-Path $StateRoot 'fleet'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $map = Read-OrchLabRegistry $StateRoot
    $map[$Area] = [ordered]@{ area = $Area; lab = $Lab; fleetRoot = $FleetRoot; sourceHead = $SourceHead }
    Write-OrchTextAtomic -Path (Get-OrchLabRegistryPath $StateRoot) -Text ((ConvertTo-Json -InputObject $map -Depth 8) + "`n")
}

function Remove-OrchLabRegistry {
    param([string] $StateRoot, [string] $Area)
    $path = Get-OrchLabRegistryPath $StateRoot
    if (-not [IO.File]::Exists($path)) { return }
    $map = Read-OrchLabRegistry $StateRoot
    if ($map.Contains($Area)) { $map.Remove($Area) }
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $map -Depth 8) + "`n")
}

function Select-OrchGitFiles {
    param($Tree, [string[]] $Paths)
    $all = @($Tree.Keys | Sort-Object)
    if ($null -eq $Paths -or @($Paths).Count -eq 0) { return $all }
    $selected = @()
    foreach ($raw in @($Paths)) {
        $p = (ConvertTo-OrchPathKey $raw).TrimEnd('/')
        if ([string]::IsNullOrWhiteSpace($p) -or $p -match '(^|/)\.\.(/|$)') { Throw-Orch 3 "lab: invalid path '$raw'" }
        if ($p -match '[*?]') { $hit = @($all | Where-Object { Test-OrchGlobMatch $p $_ }) }
        else { $hit = @($all | Where-Object { $_ -eq $p -or $_.StartsWith($p + '/', [StringComparison]::Ordinal) }) }
        if ($hit.Count -eq 0) { Throw-Orch 2 "lab: path '$p' is not in the source HEAD" }
        $selected += $hit
    }
    return @($selected | Sort-Object -Unique)
}

function New-OrchLab {
    param($Parsed, [string] $StateRoot)
    $area = Assert-OrchFleetArea (Require-OrchValue (Require-OrchOpt $Parsed 'area') '-Area')
    $source = Require-OrchValue (Require-OrchOpt $Parsed 'source') '-Source'
    $source = [IO.Path]::GetFullPath($source).TrimEnd('\')
    if (-not [IO.Directory]::Exists($source)) { Throw-Orch 3 "lab: source does not exist: $source" }
    $fleet = Get-OrchFleetRoot (Get-OrchOpt $Parsed 'fleetroot')
    $lab = Join-Path $fleet $area
    if ([IO.Directory]::Exists($lab) -or [IO.File]::Exists($lab)) { Throw-Orch 2 "lab: already exists: $lab" }
    $link = Test-OrchReparseAncestors $fleet
    if ($link) { Throw-Orch 2 "lab: fleet root passes through a reparse point: $link" }
    $head = Get-OrchGitHead $source
    $tree = Get-OrchGitTree $source $head
    $paths = @(Split-OrchFleetList (Get-OrchOpt $Parsed 'paths'))
    foreach ($extra in @($Parsed.Positionals)) { $paths += @(Split-OrchFleetList ([string]$extra)) }
    $files = @(Select-OrchGitFiles $tree $paths)
    if ($files.Count -eq 0) { Throw-Orch 2 'lab: the source HEAD has no files under the requested paths' }
    $null = [IO.Directory]::CreateDirectory($fleet)
    $null = [IO.Directory]::CreateDirectory($lab)
    $init = Invoke-OrchGitText $lab @('init', '-q')
    if ($init.exit -ne 0) { Throw-Orch 2 "lab: git init failed :: $($init.out)" }
    $null = Invoke-OrchGitText $lab @('config', 'user.email', 'orch-lab@example.invalid')
    $null = Invoke-OrchGitText $lab @('config', 'user.name', 'orch lab')
    foreach ($rel in $files) {
        $entry = $tree[$rel]
        Save-OrchGitBlob $source ([string]$entry.sha) (Join-Path $lab ($rel -replace '/', '\'))
    }
    $info = [ordered]@{
        area = $area; source = $source; sourceHead = $head
        paths = @($paths); created = (Get-OrchUtc)
    }
    Write-OrchLabInfo $lab $info
    $null = Invoke-OrchGitText $lab @('add', '-A', '-f')
    $commit = Invoke-OrchGitText $lab @('commit', '-q', '-m', "lab $area at $head")
    if ($commit.exit -ne 0) { Throw-Orch 2 "lab: initial commit failed :: $($commit.out)" }
    Set-OrchLabRegistry $StateRoot $area $lab $fleet $head
    $lines = @(
        "created $area at $lab", "sourceHead=$head", "files=$($files.Count)"
    )
    return (New-OrchOutput $lines ([ordered]@{ area = $area; lab = $lab; sourceHead = $head; paths = @($paths); files = $files.Count }))
}

function Get-OrchLabListData {
    param([string] $FleetRoot)
    $fleet = Get-OrchFleetRoot $FleetRoot
    $labs = @()
    if ([IO.Directory]::Exists($fleet)) {
        foreach ($d in @(Get-ChildItem -LiteralPath $fleet -Directory -ErrorAction SilentlyContinue)) {
            if (Test-OrchReparse $d.FullName) { continue }
            $info = Read-OrchLabInfo $d.FullName
            if ($null -eq $info) { continue }
            $labs += [ordered]@{
                area = [string]$info.area; lab = $d.FullName; source = [string]$info.source
                sourceHead = [string]$info.sourceHead; paths = @($info.paths); created = [string]$info.created
            }
        }
    }
    return @($labs | Sort-Object { [string]$_.area })
}

function Invoke-OrchLabList {
    param($Parsed)
    $data = @(Get-OrchLabListData (Get-OrchOpt $Parsed 'fleetroot'))
    $lines = @()
    if ($data.Count -eq 0) { $lines += '(no labs)' }
    foreach ($l in $data) { $lines += "area=$($l.area) sourceHead=$($l.sourceHead) lab=$($l.lab)" }
    return (New-OrchOutput $lines ([ordered]@{ labs = @($data) }))
}

function Test-OrchLabBusy {
    param([string] $StateRoot, [string] $Lab)
    $statePath = Join-Path $StateRoot 'fleet\state.json'
    if ([IO.File]::Exists($statePath)) {
        try {
            $state = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($statePath)) -ErrorAction Stop
            foreach ($job in @($state.jobs)) {
                if ([string]$job.state -ne 'running') { continue }
                if (-not [string]::IsNullOrWhiteSpace([string]$job.labRoot) -and [IO.Path]::GetFullPath([string]$job.labRoot).TrimEnd('\') -eq $Lab.TrimEnd('\') -and (Test-OrchPidAlive ([int]$job.pid))) { return $true }
            }
        } catch { }
    }
    $mail = Join-Path $StateRoot 'mail'
    if ([IO.Directory]::Exists($mail)) {
        foreach ($active in @(Get-ChildItem -LiteralPath $mail -Recurse -File -Filter 'active.json' -ErrorAction SilentlyContinue)) {
            try {
                $a = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($active.FullName)) -ErrorAction Stop
                $run = [string]$a.runDir
                if (-not [string]::IsNullOrWhiteSpace($run) -and (Test-OrchPathWithin $Lab $run) -and (Test-OrchPidAlive ([int]$a.pid))) { return $true }
            } catch { }
        }
    }
    return $false
}

function Invoke-OrchLabRefreshOne {
    param([string] $Lab, [string] $StateRoot)
    $info = Read-OrchLabInfo $Lab
    if ($null -eq $info) { Throw-Orch 2 "lab: no lab.json in $Lab" }
    $source = [string]$info.source
    if (-not [IO.Directory]::Exists($source)) { Throw-Orch 2 "lab: source missing: $source" }
    $oldHead = [string]$info.sourceHead
    $newHead = Get-OrchGitHead $source
    if ($oldHead -eq $newHead) { return [pscustomobject]@{ Area = [string]$info.area; Updated = 0; Conflicts = @(); Old = $oldHead; New = $newHead } }
    $oldTree = Get-OrchGitTree $source $oldHead
    $newTree = Get-OrchGitTree $source $newHead
    $paths = @(@($oldTree.Keys) + @($newTree.Keys) | Sort-Object -Unique)
    $sparse = @($info.paths | ForEach-Object { (ConvertTo-OrchPathKey ([string]$_)).TrimEnd('/') } | Where-Object { $_ })
    $refreshed = @(); $conflicts = @()
    foreach ($rel in $paths) {
        if ($sparse.Count -gt 0) {
            $selected = $false
            foreach ($p in $sparse) {
                if ($p -match '[*?]') { if (Test-OrchGlobMatch $p $rel) { $selected = $true; break } }
                elseif ($rel -eq $p -or $rel.StartsWith($p + '/', [StringComparison]::Ordinal)) { $selected = $true; break }
            }
            if (-not $selected) { continue }
        }
        $oldEntry = $null; $newEntry = $null
        if ($oldTree.ContainsKey($rel)) { $oldEntry = $oldTree[$rel] }
        if ($newTree.ContainsKey($rel)) { $newEntry = $newTree[$rel] }
        $oldSha = ''; $newSha = ''
        if ($null -ne $oldEntry) { $oldSha = [string]$oldEntry.sha }
        if ($null -ne $newEntry) { $newSha = [string]$newEntry.sha }
        if ($oldSha -eq $newSha) { continue }
        $target = Join-Path $Lab ($rel -replace '/', '\')
        $status = Invoke-OrchGitText $Lab @('status', '--porcelain', '--', $rel)
        $labChanged = (@($status.lines | Where-Object { $_.Length -ge 4 -and $_[2] -eq ' ' }).Count -gt 0)
        if ($labChanged -and $null -ne $newEntry -and [IO.File]::Exists($target)) {
            $hash = Invoke-OrchGitText $Lab @('hash-object', '--', $target)
            if ($hash.exit -eq 0 -and $hash.out.Trim() -eq $newSha) { $labChanged = $false }
        }
        if ($labChanged) { $conflicts += $rel; continue }
        if ($null -ne $newEntry) {
            if (Test-OrchReparseAncestors $target) { Throw-Orch 2 "lab: refusing to write through a reparse point: $target" }
            Save-OrchGitBlob $source $newSha $target
        } elseif ([IO.File]::Exists($target)) { [IO.File]::Delete($target) }
        $refreshed += $rel
    }
    $infoChanged = $false
    if ($conflicts.Count -eq 0) {
        $info.sourceHead = $newHead
        $info | Add-Member -NotePropertyName lastRefresh -NotePropertyValue (Get-OrchUtc) -Force
        Write-OrchLabInfo $Lab $info
        $refreshed += 'lab.json'
        $infoChanged = $true
    }
    if ($refreshed.Count -gt 0) {
        $add = @('add', '-A', '-f', '--') + @($refreshed | Sort-Object -Unique)
        $null = Invoke-OrchGitText $Lab $add
        $commit = Invoke-OrchGitText $Lab (@('commit', '-q', '-m', "refresh $([string]$info.area) to $newHead", '--') + @($refreshed | Sort-Object -Unique))
        if ($commit.exit -ne 0 -and $commit.out -notmatch '(?i)nothing to commit') { Throw-Orch 2 "lab: refresh commit failed :: $($commit.out)" }
    }
    if ($infoChanged) { Set-OrchLabRegistry $StateRoot ([string]$info.area) $Lab (Split-Path $Lab -Parent) ([string]$info.sourceHead) }
    return [pscustomobject]@{ Area = [string]$info.area; Updated = @($refreshed | Where-Object { $_ -ne 'lab.json' }).Count; Conflicts = @($conflicts); Old = $oldHead; New = $newHead; InfoChanged = $infoChanged }
}

function Invoke-OrchLabRefresh {
    param($Parsed, [string] $StateRoot)
    $fleet = Get-OrchFleetRoot (Get-OrchOpt $Parsed 'fleetroot')
    $area = Get-OrchOpt $Parsed 'area'
    $labs = @()
    if (-not [string]::IsNullOrWhiteSpace($area)) {
        $labs = @(Join-Path $fleet (Assert-OrchFleetArea $area))
    } else {
        foreach ($l in @(Get-OrchLabListData $fleet)) { $labs += [string]$l.lab }
    }
    $lines = @(); $data = @()
    foreach ($lab in $labs) {
        if (-not [IO.Directory]::Exists($lab)) { $lines += "missing $lab"; continue }
        try {
            $r = Invoke-OrchLabRefreshOne $lab $StateRoot
            $data += $r
            $lines += "area=$($r.Area) updated=$($r.Updated) conflicts=$(@($r.Conflicts).Count) sourceHead=$($r.New)"
            foreach ($c in @($r.Conflicts)) { $lines += "conflict $c (lab change kept)" }
        } catch { $lines += "error $lab :: $($_.Exception.Message)" }
    }
    return (New-OrchOutput $lines ([ordered]@{ refreshes = @($data) }))
}

function Remove-OrchSafeTree {
    param([string] $Path)
    if (Test-OrchReparse $Path) { Throw-Orch 2 "lab: refusing to delete a reparse point: $Path" }
    foreach ($item in @([IO.Directory]::EnumerateFileSystemEntries($Path))) {
        $attr = [IO.File]::GetAttributes($item)
        if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { Throw-Orch 2 "lab: refusing to delete a reparse point: $item" }
        if (($attr -band [IO.FileAttributes]::Directory) -ne 0) { Remove-OrchSafeTree $item }
        else {
            if (($attr -band [IO.FileAttributes]::ReadOnly) -ne 0) { [IO.File]::SetAttributes($item, ($attr -band (-bnot [IO.FileAttributes]::ReadOnly))) }
            [IO.File]::Delete($item)
        }
    }
    $dirAttr = [IO.File]::GetAttributes($Path)
    if (($dirAttr -band [IO.FileAttributes]::ReadOnly) -ne 0) { [IO.File]::SetAttributes($Path, ($dirAttr -band (-bnot [IO.FileAttributes]::ReadOnly))) }
    [IO.Directory]::Delete($Path, $false)
}

function Invoke-OrchLabRemove {
    param($Parsed, [string] $StateRoot)
    $fleet = Get-OrchFleetRoot (Get-OrchOpt $Parsed 'fleetroot')
    $area = Assert-OrchFleetArea (Require-OrchValue (Require-OrchOpt $Parsed 'area') '-Area')
    $lab = Join-Path $fleet $area
    if (-not (Test-OrchPathWithin $fleet $lab)) { Throw-Orch 2 "lab: refusing to remove outside the fleet root: $lab" }
    if (-not [IO.Directory]::Exists($lab)) { Throw-Orch 2 "lab: not found: $lab" }
    $info = Read-OrchLabInfo $lab
    if ($null -eq $info) { Throw-Orch 2 "lab: refuses to remove a folder without lab.json: $lab" }
    $link = Test-OrchReparseAncestors $lab
    if ($link) { Throw-Orch 2 "lab: refuses to remove through a reparse point: $link" }
    $summary = Get-OrchSafeTreeSummary $lab
    if (@($summary.reparse).Count -gt 0) { Throw-Orch 2 ("lab: refuses to recurse through a reparse point: {0}" -f (@($summary.reparse) -join ', ')) }
    if (Test-OrchLabBusy $StateRoot $lab) { Throw-Orch 2 "lab: a run is alive in $lab; cancel it first" }
    $lines = @(
        "removing $lab", "area=$area", "files=$($summary.files) bytes=$($summary.bytes)"
    )
    Remove-OrchSafeTree $lab
    Remove-OrchLabRegistry $StateRoot $area
    $lines += 'removed'
    return (New-OrchOutput $lines ([ordered]@{ area = $area; lab = $lab; files = $summary.files; bytes = $summary.bytes }))
}

function Invoke-OrchLabCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'new' { return (New-OrchLab $parsed $Root) }
        'list' { return (Invoke-OrchLabList $parsed) }
        'refresh' { return (Invoke-OrchLabRefresh $parsed $Root) }
        'remove' { return (Invoke-OrchLabRemove $parsed $Root) }
        default { Throw-Orch 3 "usage: unknown lab verb '$Verb'" }
    }
}
