# OrchRecipePaths.ps1 - strict lab roots, run directories and FBX input identity.
# Windows PowerShell 5.1. No caller ever supplies an output file destination.

function Get-OrchRecipeUtcNow {
    return [DateTime]::UtcNow
}

function Format-OrchRecipeUtc {
    param([DateTime] $Value)
    return $Value.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function Test-OrchRecipeControlChars {
    param([string] $Value)
    if ($null -eq $Value) { return $false }
    return [regex]::IsMatch($Value, '[\x00-\x1F\x7F]')
}

function Test-OrchRecipeUnder {
    param([string] $Path, [string] $Root)
    $p = ([IO.Path]::GetFullPath($Path)).TrimEnd('\')
    $r = ([IO.Path]::GetFullPath($Root)).TrimEnd('\')
    if ($p.Equals($r, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    return $p.StartsWith($r + '\', [StringComparison]::OrdinalIgnoreCase)
}

function ConvertTo-OrchRecipeAbsolutePath {
    param([string] $Value, [string] $Name)
    if ([string]::IsNullOrWhiteSpace($Value)) { throw "$Name is required" }
    if (Test-OrchRecipeControlChars $Value) { throw "$Name contains control characters" }
    if ($Value -match '(^|[\\/])\.\.([\\/]|$)') { throw "$Name must not contain a traversal segment" }
    if ($Value -notmatch '^[A-Za-z]:[\\/]') { throw "$Name must be an absolute drive path" }
    $full = [IO.Path]::GetFullPath($Value)
    if (Test-OrchRecipeControlChars $full) { throw "$Name resolves to a path with control characters" }
    return $full.TrimEnd('\')
}

# Checks every existing component from the drive root down. A missing tail is checked by
# the caller again after it is created (postcheck), so a junction cannot be inserted later.
function Assert-OrchRecipeNoReparse {
    param([string] $Path)
    $current = [IO.Path]::GetFullPath($Path)
    for ($i = 0; $i -lt 128; $i++) {
        $exists = [IO.Directory]::Exists($current) -or [IO.File]::Exists($current)
        if ($exists) {
            $item = Get-Item -LiteralPath $current -Force -ErrorAction Stop
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "reparse point is not allowed on the path: $current"
            }
        }
        $parent = [IO.Path]::GetDirectoryName($current)
        if ([string]::IsNullOrEmpty($parent) -or $parent -eq $current) { break }
        $current = $parent
    }
}

function Resolve-OrchRecipeLabRoot {
    param([string] $LabRoot)
    $full = ConvertTo-OrchRecipeAbsolutePath $LabRoot 'LabRoot'
    $allowed = 'A:\ZomberaTemp'
    if (-not (Test-OrchRecipeUnder $full $allowed) -or $full.Equals($allowed, [StringComparison]::OrdinalIgnoreCase)) {
        throw "LabRoot must be a strict child of $allowed"
    }
    if (-not [IO.Directory]::Exists($full)) { throw "LabRoot does not exist: $full" }
    if ([IO.File]::Exists($full)) { throw "LabRoot is a file: $full" }
    if ($full.Length -gt 200) { throw 'LabRoot is too long for safe artifact paths' }
    Assert-OrchRecipeNoReparse $full
    return $full
}

function New-OrchRecipeDirectory {
    param([string] $Path, [string] $LabRoot)
    if ([IO.File]::Exists($Path)) { throw "artifact path is a file: $Path" }
    if ([IO.Directory]::Exists($Path)) {
        Assert-OrchRecipeNoReparse $Path
        if (-not (Test-OrchRecipeUnder $Path $LabRoot)) { throw "artifact path leaves the lab: $Path" }
        return $Path
    }
    $parent = [IO.Path]::GetDirectoryName($Path)
    Assert-OrchRecipeNoReparse $parent
    [void][IO.Directory]::CreateDirectory($Path)
    if (-not [IO.Directory]::Exists($Path)) { throw "artifact directory was not created: $Path" }
    Assert-OrchRecipeNoReparse $Path
    if (-not (Test-OrchRecipeUnder $Path $LabRoot)) { throw "artifact path leaves the lab after creation: $Path" }
    return $Path
}

function New-OrchRecipeRunDirectory {
    param([string] $LabRoot)
    $lab = Resolve-OrchRecipeLabRoot $LabRoot
    $artifactRoot = New-OrchRecipeDirectory (Join-Path $lab 'artifacts') $lab
    $artifactRoot = New-OrchRecipeDirectory (Join-Path $artifactRoot 'orch-recipes') $lab
    $runId = [guid]::NewGuid().ToString()
    $runDir = Join-Path $artifactRoot $runId
    $runDir = New-OrchRecipeDirectory $runDir $lab
    if (([IO.DirectoryInfo]$runDir).Parent.FullName -ne $artifactRoot) {
        throw 'run directory is not a direct child of the recipe artifact root'
    }
    return [pscustomobject]@{
        RunId = $runId
        ArtifactRoot = $artifactRoot
        RunDir = $runDir
        LabRoot = $lab
    }
}

function Assert-OrchRecipeArtifactPath {
    param([string] $Path, [string] $RunDir)
    $full = ConvertTo-OrchRecipeAbsolutePath $Path 'artifact path'
    if (-not (Test-OrchRecipeUnder $full $RunDir) -or $full.Equals($RunDir, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'artifact path must be a file inside the private run directory'
    }
    Assert-OrchRecipeNoReparse ([IO.Path]::GetDirectoryName($full))
    return $full
}

function Get-OrchRecipeFbxIdentity {
    param([string] $Dir)
    $files = @(Get-ChildItem -LiteralPath $Dir -Filter '*_Retopo.fbx' -File -Force -ErrorAction Stop |
        Sort-Object Name)
    $rows = New-Object System.Collections.ArrayList
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $files) {
        if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "linked input is not allowed: $($file.Name)"
        }
        if (-not $seen.Add($file.Name)) { throw "duplicate input name: $($file.Name)" }
        if ($file.Length -le 0) { throw "input is empty: $($file.Name)" }
        [void]$rows.Add([pscustomobject]@{
            Name = [string]$file.Name
            Length = [long]$file.Length
            LastWriteUtc = $file.LastWriteTimeUtc.ToString('o', [Globalization.CultureInfo]::InvariantCulture)
        })
    }
    return @($rows)
}

function Resolve-OrchRecipeFbxInput {
    param([string] $InputDir, [string] $LabRoot, [int] $MaxFiles = 200)
    $full = ConvertTo-OrchRecipeAbsolutePath $InputDir 'InputDir'
    if (-not (Test-OrchRecipeUnder $full $LabRoot)) { throw 'InputDir must be inside the declared LabRoot' }
    if (-not [IO.Directory]::Exists($full)) { throw "InputDir does not exist: $full" }
    Assert-OrchRecipeNoReparse $full
    $entries = @(Get-ChildItem -LiteralPath $full -Force -ErrorAction Stop)
    foreach ($entry in $entries) {
        if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "linked input is not allowed in InputDir: $($entry.Name)"
        }
    }
    $identity = @(Get-OrchRecipeFbxIdentity $full)
    if ($identity.Count -eq 0) { throw 'InputDir has no *_Retopo.fbx files' }
    if ($identity.Count -gt $MaxFiles) { throw "InputDir has more than $MaxFiles files" }
    return [pscustomobject]@{
        Dir = $full
        Count = [int]$identity.Count
        Files = @($identity)
    }
}

function Compare-OrchRecipeFbxIdentity {
    param([object[]] $Before, [object[]] $After)
    $a = @($Before); $b = @($After)
    if ($a.Count -ne $b.Count) { return [pscustomobject]@{ Ok = $false; Reason = 'count-changed' } }
    for ($i = 0; $i -lt $a.Count; $i++) {
        if ([string]$a[$i].Name -cne [string]$b[$i].Name) { return [pscustomobject]@{ Ok = $false; Reason = 'name-changed' } }
        if ([long]$a[$i].Length -ne [long]$b[$i].Length) { return [pscustomobject]@{ Ok = $false; Reason = 'size-changed' } }
        if ([string]$a[$i].LastWriteUtc -cne [string]$b[$i].LastWriteUtc) { return [pscustomobject]@{ Ok = $false; Reason = 'mtime-changed' } }
    }
    return [pscustomobject]@{ Ok = $true; Reason = '' }
}

function Resolve-OrchRecipeProjectArtifactRoot {
    param([string] $TestRoot, [string] $StateRoot)
    if ([string]::IsNullOrWhiteSpace($TestRoot)) { return 'A:\Zombera' }
    if (-not (Test-OrchUnderTestState $StateRoot)) { throw 'project artifact override is allowed only with an ownlab test-state root' }
    $full = ConvertTo-OrchRecipeAbsolutePath $TestRoot 'TestProjectArtifactRoot'
    if (-not (Test-OrchRecipeUnder $full (Get-OrchRecipeTestStateRoot))) { throw 'project artifact override must be under the lab test-state' }
    if (-not [IO.Directory]::Exists($full)) { throw "project artifact override does not exist: $full" }
    Assert-OrchRecipeNoReparse $full
    return $full
}

# The only project output this layer knows about is SelfCheck's selfcheck.txt. The source
# path is fixed by the catalog; no command line supplies it. The snapshot is copied with an
# exclusive create so it cannot overwrite anything.
function Resolve-OrchRecipeProjectOutput {
    param($Recipe, [string] $ProjectRoot, [DateTime] $RunStartUtc, [bool] $RequireFresh = $true)
    $outputs = @($Recipe.projectOutputs)
    if ($outputs.Count -eq 0) { return $null }
    if ([string]::IsNullOrWhiteSpace($ProjectRoot)) { throw 'project artifact root is required' }
    if ($outputs.Count -ne 1) { throw 'recipe declares more than one project output' }
    $declared = [string]$outputs[0].path
    $relative = 'artifacts\playtest\selfcheck.txt'
    if ($ProjectRoot.Equals('A:\Zombera', [StringComparison]::OrdinalIgnoreCase)) {
        if ($declared -cne 'A:\Zombera\artifacts\playtest\selfcheck.txt') { throw 'selfcheck project output path is not the known path' }
        $path = $declared
    } else {
        $path = Join-Path $ProjectRoot $relative
    }
    $path = [IO.Path]::GetFullPath($path)
    if (-not (Test-OrchRecipeUnder $path $ProjectRoot)) { throw 'selfcheck project output leaves the project root' }
    Assert-OrchRecipeNoReparse ([IO.Path]::GetDirectoryName($path))
    if (-not [IO.File]::Exists($path)) {
        return [pscustomobject]@{ Path = $path; Exists = $false; Fresh = $false; Size = 0; LastWriteUtc = $null }
    }
    $item = Get-Item -LiteralPath $path -Force
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'selfcheck project output is a link' }
    if ($item.Length -le 0 -or $item.Length -gt 1048576) { throw 'selfcheck project output size is unsafe' }
    $fresh = ($item.LastWriteTimeUtc -ge $RunStartUtc)
    if ($RequireFresh -and -not $fresh) { throw 'selfcheck project output is stale' }
    return [pscustomobject]@{ Path = $path; Exists = $true; Fresh = $fresh; Size = [long]$item.Length; LastWriteUtc = $item.LastWriteTimeUtc }
}

function Copy-OrchRecipeProjectOutputSnapshot {
    param([string] $Source, [string] $RunDir, [string] $Name = 'selfcheck-snapshot.txt')
    if ($Name -notin @('selfcheck-snapshot.txt', 'selfcheck-prior.txt')) { throw 'unknown project snapshot name' }
    $destination = Join-Path $RunDir $Name
    if ([IO.File]::Exists($destination)) { throw 'project snapshot already exists' }
    $bytes = [IO.File]::ReadAllBytes($Source)
    $fs = New-Object IO.FileStream($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $fs.Write($bytes, 0, $bytes.Length); $fs.Flush($true) }
    finally { $fs.Dispose() }
    return $destination
}
