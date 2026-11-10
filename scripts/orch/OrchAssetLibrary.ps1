# OrchAssetLibrary.ps1 - asset library config, health, items, protected trees, source map and ready marker.
# Function definitions only: dot-sourcing it loads no other file and touches no disk.

function Get-OrchAssetLibraryConfigPath {
    $override = [Environment]::GetEnvironmentVariable('CONDRAN_ASSETS_LIBRARY_CONFIG', 'Process')
    if (-not [string]::IsNullOrWhiteSpace($override)) { return [IO.Path]::GetFullPath($override) }
    return (Join-Path $PSScriptRoot 'recipes\asset-library.json')
}

function ConvertTo-OrchAssetLibraryPath {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    return ([IO.Path]::GetFullPath($Path.Replace('/', '\'))).TrimEnd('\')
}

function Resolve-OrchAssetLibraryChild {
    param([string] $Root, [string] $Child)
    $value = ([string]$Child).Replace('/', '\')
    if ([IO.Path]::IsPathRooted($value)) { return (ConvertTo-OrchAssetLibraryPath $value) }
    return (ConvertTo-OrchAssetLibraryPath (Join-Path $Root $value))
}

function Read-OrchAssetLibraryFile {
    $path = Get-OrchAssetLibraryConfigPath
    if (-not [IO.File]::Exists($path)) { Throw-Orch 1 "asset library config not found: $path" }
    try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop }
    catch { Throw-Orch 1 "asset library config is invalid JSON: $path" }
    if ([string]$raw.schema -cne 'orch.asset.library/1') { Throw-Orch 1 "asset library config is not orch.asset.library/1: $path" }
    foreach ($name in @('root', 'itemTrees', 'build', 'sourceMap', 'mapColumns', 'protectedTrees')) {
        if ($null -eq $raw.PSObject.Properties[$name]) { Throw-Orch 1 "asset library config has no $name`: $path" }
    }
    foreach ($name in @('build', 'sourceMap')) {
        if ([string]::IsNullOrWhiteSpace([string]$raw.$name)) { Throw-Orch 1 "asset library config has an empty $name`: $path" }
    }
    if (@($raw.itemTrees | Where-Object { $_ }).Count -eq 0) { Throw-Orch 1 "asset library config has no itemTrees: $path" }
    foreach ($role in @('library', 'unity', 'guid', 'sha256', 'status')) {
        if ([string]::IsNullOrWhiteSpace([string]$raw.mapColumns.$role)) { Throw-Orch 1 "asset library mapColumns has no $role`: $path" }
    }
    return [pscustomobject]@{ Path = $path; Raw = $raw }
}

function Get-OrchAssetLibraryRoot {
    param($Raw)
    $override = [Environment]::GetEnvironmentVariable('CONDRAN_ASSETS_ROOT', 'Process')
    $value = if (-not [string]::IsNullOrWhiteSpace($override)) { $override } else { [string]$Raw.root }
    if ([string]::IsNullOrWhiteSpace($value)) {
        Throw-Orch 3 'asset library root not set (asset-library.json root or CONDRAN_ASSETS_ROOT)'
    }
    $root = ConvertTo-OrchAssetLibraryPath $value
    if (-not [IO.Directory]::Exists($root)) { Throw-Orch 1 "asset library root unreachable: $root" }
    try { $null = @(Get-ChildItem -LiteralPath $root -Force -ErrorAction Stop | Select-Object -First 1) }
    catch { Throw-Orch 1 "asset library root unreachable: $root" }
    return $root
}

function Get-OrchAssetLibraryProtectedTree {
    param($Config, [string] $Path)
    $full = ConvertTo-OrchAssetLibraryPath $Path
    foreach ($tree in @($Config.ProtectedTrees)) {
        if (Test-OrchRecipeUnder $full $tree) { return [string]$tree }
    }
    return ''
}

function Assert-OrchAssetLibraryNotProtected {
    param($Config, [string] $Path, [string] $What)
    $tree = Get-OrchAssetLibraryProtectedTree $Config $Path
    if ($tree) { Throw-Orch 3 "$What is inside protected tree $tree" }
}

function Assert-OrchAssetLibraryConfigPaths {
    param($Config)
    foreach ($tree in @($Config.ItemTrees)) {
        Assert-OrchAssetLibraryNotProtected $Config $tree.Path "itemTrees entry '$($tree.Name)'"
        if (Test-OrchRecipeUnder $tree.Path $Config.Build) {
            Throw-Orch 3 "itemTrees entry '$($tree.Name)' is inside the build folder $($Config.Build)"
        }
    }
    foreach ($tree in @($Config.ExportOnlyTrees)) {
        Assert-OrchAssetLibraryNotProtected $Config $tree.Path "exportOnlyTrees entry '$($tree.Name)'"
        if (Test-OrchRecipeUnder $tree.Path $Config.Build) {
            Throw-Orch 3 "exportOnlyTrees entry '$($tree.Name)' is inside the build folder $($Config.Build)"
        }
        foreach ($itemTree in @($Config.ItemTrees)) {
            if ((Test-OrchRecipeUnder $tree.Path $itemTree.Path) -or (Test-OrchRecipeUnder $itemTree.Path $tree.Path)) {
                Throw-Orch 3 "exportOnlyTrees entry '$($tree.Name)' overlaps itemTrees entry '$($itemTree.Name)'"
            }
        }
    }
    Assert-OrchAssetLibraryNotProtected $Config $Config.Build 'build'
}

function Get-OrchAssetLibraryConfig {
    $file = Read-OrchAssetLibraryFile
    $root = Get-OrchAssetLibraryRoot $file.Raw
    $protected = @()
    foreach ($pattern in @($file.Raw.protectedTrees)) {
        if ([string]::IsNullOrWhiteSpace([string]$pattern)) { continue }
        $protected += ConvertTo-OrchAssetLibraryPath (([string]$pattern).Replace('{root}', $root))
    }
    $itemTrees = @()
    foreach ($tree in @($file.Raw.itemTrees)) {
        if ([string]::IsNullOrWhiteSpace([string]$tree)) { Throw-Orch 1 "asset library itemTrees has an empty entry: $($file.Path)" }
        $name = ([string]$tree).Replace('/', '\').Trim('\')
        if ([IO.Path]::IsPathRooted($name) -or $name.Contains(':') -or
            @($name -split '\\' | Where-Object { $_ -eq '..' }).Count -gt 0) {
            Throw-Orch 1 "asset library itemTrees entry must be relative to root: $tree"
        }
        $path = ConvertTo-OrchAssetLibraryPath (Join-Path $root $name)
        if (-not (Test-OrchRecipeUnder $path $root)) {
            Throw-Orch 1 "asset library itemTrees entry leaves the root: $tree"
        }
        $itemTrees += [pscustomobject]@{ Name = $name; Path = $path }
    }
    $exportOnlyTrees = @()
    $exportOnlyRaw = @()
    if ($null -ne $file.Raw.PSObject.Properties['exportOnlyTrees']) {
        $exportOnlyRaw = @($file.Raw.exportOnlyTrees | Where-Object { $null -ne $_ })
    }
    foreach ($tree in $exportOnlyRaw) {
        if ([string]::IsNullOrWhiteSpace([string]$tree)) { Throw-Orch 1 "asset library exportOnlyTrees has an empty entry: $($file.Path)" }
        $name = ([string]$tree).Replace('/', '\').Trim('\')
        if ([IO.Path]::IsPathRooted($name) -or $name.Contains(':') -or
            @($name -split '\\' | Where-Object { $_ -eq '..' }).Count -gt 0) {
            Throw-Orch 1 "asset library exportOnlyTrees entry must be relative to root: $tree"
        }
        $path = ConvertTo-OrchAssetLibraryPath (Join-Path $root $name)
        if (-not (Test-OrchRecipeUnder $path $root)) {
            Throw-Orch 1 "asset library exportOnlyTrees entry leaves the root: $tree"
        }
        $exportOnlyTrees += [pscustomobject]@{ Name = $name; Path = $path }
    }
    $ignore = @('ready.json')
    if ($null -ne $file.Raw.PSObject.Properties['exportIgnore']) {
        $ignore = @($file.Raw.exportIgnore | ForEach-Object { [string]$_ } | Where-Object { $_ })
        if ($ignore.Count -eq 0) { $ignore = @('ready.json') }
    }
    $linkLog = ''
    if ($null -ne $file.Raw.PSObject.Properties['linkLog']) { $linkLog = [string]$file.Raw.linkLog }
    $config = [pscustomobject]@{
        Path = $file.Path; Root = $root; ItemTrees = @($itemTrees); ExportOnlyTrees = @($exportOnlyTrees)
        Build = (Resolve-OrchAssetLibraryChild $root ([string]$file.Raw.build))
        SourceMap = (Resolve-OrchAssetLibraryChild $root ([string]$file.Raw.sourceMap))
        LinkLog = $(if ($linkLog) { Resolve-OrchAssetLibraryChild $root $linkLog } else { '' })
        LinkIndex = @{}
        MapColumns = $file.Raw.mapColumns
        ProtectedTrees = @($protected)
        ExportIgnore = @($ignore)
    }
    $config.LinkIndex = (Read-OrchAssetLinkLog $config).Index
    Assert-OrchAssetLibraryConfigPaths $config
    return $config
}

function Test-OrchAssetRelativePath {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    if ([IO.Path]::IsPathRooted($Path) -or $Path.Contains(':')) { return $false }
    return (@($Path.Replace('/', '\') -split '\\' | Where-Object { $_ -eq '..' }).Count -eq 0)
}

function Read-OrchAssetLinkLog {
    param($Config)
    $index = [hashtable]::new([StringComparer]::OrdinalIgnoreCase)
    $path = [string]$Config.LinkLog
    if ([string]::IsNullOrWhiteSpace($path) -or -not [IO.File]::Exists($path)) {
        return [pscustomobject]@{ Path = $path; Index = $index }
    }
    $lines = @([IO.File]::ReadAllLines($path))
    if ($lines.Count -eq 0) { return [pscustomobject]@{ Path = $path; Index = $index } }
    $header = @($lines[0] -split "`t")
    $linkAt = [array]::IndexOf($header, 'link_path')
    $sourceAt = [array]::IndexOf($header, 'source_path')
    if ($linkAt -lt 0 -or $sourceAt -lt 0) { return [pscustomobject]@{ Path = $path; Index = $index } }
    $needed = [Math]::Max($linkAt, $sourceAt)
    for ($i = 1; $i -lt $lines.Count; $i++) {
        if ([string]::IsNullOrWhiteSpace($lines[$i])) { continue }
        $fields = @($lines[$i] -split "`t")
        if ($fields.Count -le $needed) { continue }
        $link = [string]$fields[$linkAt]
        $source = [string]$fields[$sourceAt]
        if (-not (Test-OrchAssetRelativePath $link) -or -not (Test-OrchAssetRelativePath $source)) { continue }
        $key = ConvertTo-OrchAssetLibraryPath (Join-Path $Config.Root $link)
        $sourceKey = ConvertTo-OrchAssetLibraryPath (Join-Path $Config.Root $source)
        if ($index.ContainsKey($key)) {
            if ([string]$index[$key].Source -ine $sourceKey) { $index[$key].Ambiguous = $true }
            continue
        }
        $index[$key] = [pscustomobject]@{
            Link = $key; LinkRelative = $link; Source = $sourceKey; SourceRelative = $source; Ambiguous = $false
        }
    }
    return [pscustomobject]@{ Path = $path; Index = $index }
}

function Get-OrchAssetLinkEntry {
    param($Config, [string] $Path)
    if ($null -eq $Config.LinkIndex -or $Config.LinkIndex.Count -eq 0) { return $null }
    $key = ConvertTo-OrchAssetLibraryPath $Path
    if ($Config.LinkIndex.ContainsKey($key)) { return $Config.LinkIndex[$key] }
    return $null
}

function Get-OrchAssetLinkCount {
    param([string] $Path)
    if (-not ('OrchAssetFileLinkNative' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
public static class OrchAssetFileLinkNative {
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public uint Low; public uint High; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION {
        public uint FileAttributes; public FILETIME CreationTime; public FILETIME LastAccessTime;
        public FILETIME LastWriteTime; public uint VolumeSerialNumber; public uint FileSizeHigh;
        public uint FileSizeLow; public uint NumberOfLinks; public uint FileIndexHigh; public uint FileIndexLow;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(IntPtr hFile, out BY_HANDLE_FILE_INFORMATION info);
    public static int GetLinkCount(string path) {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
            BY_HANDLE_FILE_INFORMATION info;
            if (!GetFileInformationByHandle(stream.SafeFileHandle.DangerousGetHandle(), out info)) {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            return (int)info.NumberOfLinks;
        }
    }
}
'@
    }
    if (-not [IO.File]::Exists($Path)) { return 1 }
    try { return [int][OrchAssetFileLinkNative]::GetLinkCount($Path) }
    catch {
        if (-not [IO.File]::Exists($Path)) { return 1 }
        throw ("link count unknown: {0}: {1}" -f $Path, $_.Exception.Message)
    }
}

function Break-OrchAssetFolderLinks {
    param([string] $Folder)
    $broken = New-Object System.Collections.ArrayList
    if (-not [IO.Directory]::Exists($Folder)) { return @() }
    foreach ($file in @(Get-ChildItem -LiteralPath $Folder -Recurse -File -Force -ErrorAction Stop)) {
        if ((Get-OrchAssetLinkCount $file.FullName) -le 1) { continue }
        $temp = Join-Path $file.DirectoryName ('.orch-unlink-' + [guid]::NewGuid().ToString('N') + '.tmp')
        $backup = $temp + '.bak'
        Copy-Item -LiteralPath $file.FullName -Destination $temp -Force -ErrorAction Stop
        try {
            [IO.File]::Replace($temp, $file.FullName, $backup)
            if ([IO.File]::Exists($backup)) { Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue }
        } catch {
            if ([IO.File]::Exists($temp)) { Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue }
            throw
        }
        $relative = $file.FullName.Substring($Folder.Length).TrimStart('\').Replace('\', '/')
        [void]$broken.Add($relative)
    }
    return @($broken.ToArray())
}

function Resolve-OrchAssetLibraryItem {
    param($Config, [string] $Item)
    if ([string]::IsNullOrWhiteSpace($Item)) { Throw-Orch 3 'asset library item is empty' }
    if (Test-OrchRecipeControlChars $Item) { Throw-Orch 3 'asset library item contains control characters' }
    if ([IO.Path]::IsPathRooted($Item)) { Throw-Orch 3 "asset library item must be relative: $Item" }
    if ($Item.Contains(':')) { Throw-Orch 3 "asset library item must not contain ':': $Item" }
    $segments = @($Item.Replace('/', '\') -split '\\')
    foreach ($segment in $segments) {
        if ($segment -eq '..') { Throw-Orch 3 "asset library item must not contain ..: $Item" }
    }
    $name = (@($segments | Where-Object { $_ -and $_ -ne '.' }) -join '\')
    if ([string]::IsNullOrWhiteSpace($name)) { Throw-Orch 3 'asset library item is empty' }
    $first = @($name -split '\\')[0]
    $tree = @($Config.ItemTrees | Where-Object { $_.Name -ieq $first } | Select-Object -First 1)
    $exportOnly = $false
    if ($tree.Count -eq 0) {
        $tree = @($Config.ExportOnlyTrees | Where-Object { $_.Name -ieq $first } | Select-Object -First 1)
        $exportOnly = $tree.Count -gt 0
    }
    if ($tree.Count -eq 0) {
        $allowed = (@(@($Config.ItemTrees) + @($Config.ExportOnlyTrees) | ForEach-Object { $_.Name }) -join ', ')
        Throw-Orch 3 "asset library item must start with one of: $allowed"
    }
    $folder = ConvertTo-OrchAssetLibraryPath (Join-Path $Config.Root $name)
    if (-not (Test-OrchRecipeUnder $folder $Config.Root)) {
        Throw-Orch 3 "asset library item leaves the root: $Item"
    }
    Assert-OrchAssetLibraryNotProtected $Config $folder "asset library item '$Item'"
    return [pscustomobject]@{ Name = $name.Replace('\', '/'); Folder = $folder; ExportOnly = $exportOnly }
}

function Test-OrchAssetLibraryPathInTrees {
    param([string] $Path, $Trees)
    foreach ($tree in @($Trees)) {
        if (Test-OrchRecipeUnder $Path $tree.Path) { return $true }
    }
    return $false
}

function Get-OrchAssetFileSha256 {
    param([string] $Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $stream = [IO.File]::OpenRead($Path)
        try { return ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant() }
        finally { $stream.Dispose() }
    } finally { $sha.Dispose() }
}

function Test-OrchAssetExportIgnored {
    param([string] $RelativePath, [string[]] $Patterns)
    $leaf = Split-Path ([string]$RelativePath) -Leaf
    foreach ($pattern in @($Patterns)) {
        if ([string]::IsNullOrWhiteSpace($pattern)) { continue }
        if ($leaf -like $pattern) { return $true }
    }
    return $false
}

function Get-OrchAssetLibraryItemFiles {
    param([string] $Folder, [string[]] $Ignore = @(), [bool] $ExcludeReady = $true)
    $files = New-Object System.Collections.ArrayList
    foreach ($file in @(Get-ChildItem -LiteralPath $Folder -Recurse -File -Force -ErrorAction Stop | Sort-Object FullName)) {
        $relative = $file.FullName.Substring($Folder.Length).TrimStart('\')
        if ($ExcludeReady -and $relative -ieq 'ready.json') { continue }
        if (Test-OrchAssetExportIgnored $relative $Ignore) { continue }
        [void]$files.Add([pscustomobject]@{ Path = $file.FullName; Relative = $relative.Replace('\', '/') })
    }
    return @($files.ToArray())
}

function Get-OrchAssetReadyState {
    param([string] $Folder, [string[]] $Ignore = @())
    $marker = Join-Path $Folder 'ready.json'
    if (-not [IO.File]::Exists($marker)) {
        return [pscustomobject]@{ State = 'missing'; Marker = $marker; Declared = @{}; Reason = 'no ready.json' }
    }
    try { $parsed = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($marker)) -ErrorAction Stop }
    catch { return [pscustomobject]@{ State = 'stale'; Marker = $marker; Declared = @{}; Reason = 'ready.json is invalid JSON' } }
    if ([string]$parsed.schema -cne 'orch.asset.ready/1' -or -not [bool]$parsed.ready -or
        $null -eq $parsed.PSObject.Properties['files']) {
        return [pscustomobject]@{ State = 'stale'; Marker = $marker; Declared = @{}; Reason = 'ready.json is not orch.asset.ready/1' }
    }
    $declared = @{}
    foreach ($property in @($parsed.files.PSObject.Properties)) { $declared[[string]$property.Name] = [string]$property.Value }
    $current = @{}
    foreach ($file in @(Get-OrchAssetLibraryItemFiles $Folder $Ignore $true)) {
        $current[$file.Relative] = Get-OrchAssetFileSha256 $file.Path
    }
    $reason = ''
    if ($current.Count -ne $declared.Count) { $reason = 'file set changed' }
    if (-not $reason) {
        foreach ($name in $current.Keys) {
            if (-not $declared.ContainsKey($name)) { $reason = "file set changed: $name"; break }
            if ([string]$declared[$name] -cne [string]$current[$name]) { $reason = "hash changed: $name"; break }
        }
    }
    if (-not $reason) {
        foreach ($name in $declared.Keys) { if (-not $current.ContainsKey($name)) { $reason = "file set changed: $name"; break } }
    }
    $state = if ($reason) { 'stale' } else { 'ready' }
    return [pscustomobject]@{ State = $state; Marker = $marker; Declared = $declared; Reason = $reason }
}

function New-OrchAssetReadyMarker {
    param($Config, [string] $Item, [string] $By, [bool] $Clear)
    $resolved = Resolve-OrchAssetLibraryItem $Config $Item
    if (-not [IO.Directory]::Exists($resolved.Folder)) { Throw-Orch 3 "asset library item does not exist: $Item" }
    $marker = Join-Path $resolved.Folder 'ready.json'
    if ($By -notmatch '^[A-Za-z0-9_. -]{1,64}$') {
        Throw-Orch 3 'ready -By is required and must match ^[A-Za-z0-9_. -]{1,64}$'
    }
    if ($Clear) {
        if ([IO.File]::Exists($marker)) { Remove-Item -LiteralPath $marker -Force }
        return [pscustomobject]@{ Item = $resolved.Name; Folder = $resolved.Folder; Marker = $marker; Cleared = $true; Files = 0 }
    }
    $files = [ordered]@{}
    foreach ($file in @(Get-OrchAssetLibraryItemFiles $resolved.Folder $Config.ExportIgnore $true)) {
        $files[$file.Relative] = Get-OrchAssetFileSha256 $file.Path
    }
    if ($files.Count -eq 0) { Throw-Orch 3 "asset library item has no files: $Item" }
    $record = [ordered]@{
        schema = 'orch.asset.ready/1'; ready = $true; by = $By
        at = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow)); files = $files
    }
    $temp = Join-Path $resolved.Folder ('.ready-' + [guid]::NewGuid().ToString('N') + '.tmp')
    [IO.File]::WriteAllText($temp, ($record | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    try {
        if ([IO.File]::Exists($marker)) {
            $backup = $temp + '.bak'
            [IO.File]::Replace($temp, $marker, $backup)
            if ([IO.File]::Exists($backup)) { Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue }
        } else { [IO.File]::Move($temp, $marker) }
    } catch {
        if ([IO.File]::Exists($temp)) { Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue }
        throw
    }
    return [pscustomobject]@{ Item = $resolved.Name; Folder = $resolved.Folder; Marker = $marker; Cleared = $false; Files = $files.Count }
}

function New-OrchAssetSourceMapRow {
    param($Config, [string] $Line, [int] $LineIndex, [hashtable] $Columns)
    $fields = @($Line -split "`t")
    $row = [pscustomobject]@{
        Library = ''; LibraryKey = ''; Unity = ''; Guid = ''; Sha256 = ''; Status = ''
        Valid = $false; Issue = ''; Line = ($LineIndex + 1)
    }
    $needed = 0
    foreach ($role in @('library', 'unity', 'guid', 'sha256', 'status')) {
        if ($Columns[$role] -gt $needed) { $needed = $Columns[$role] }
    }
    if ($fields.Count -le $needed) { $row.Issue = 'row has too few columns'; return $row }
    $row.Library = [string]$fields[$Columns['library']]
    $row.Unity = ([string]$fields[$Columns['unity']]).Replace('\', '/')
    $row.Guid = [string]$fields[$Columns['guid']]
    $row.Sha256 = [string]$fields[$Columns['sha256']]
    $row.Status = ([string]$fields[$Columns['status']]).ToLowerInvariant()
    if ([string]::IsNullOrWhiteSpace($row.Library)) { $row.Issue = 'library path is empty'; return $row }
    if ([IO.Path]::IsPathRooted($row.Library) -or $row.Library.Contains(':') -or
        @($row.Library.Replace('/', '\') -split '\\' | Where-Object { $_ -eq '..' }).Count -gt 0) {
        $row.Issue = 'library path must be relative to root'; return $row
    }
    try { $row.LibraryKey = ConvertTo-OrchAssetLibraryPath (Join-Path $Config.Root $row.Library) }
    catch { $row.Issue = 'library path is invalid'; return $row }
    if (-not $row.Unity.StartsWith('Assets/', [StringComparison]::OrdinalIgnoreCase)) {
        $row.Issue = 'unity path must start Assets/'; return $row
    }
    if (@($row.Unity -split '/' | Where-Object { $_ -eq '..' }).Count -gt 0) { $row.Issue = 'unity path contains ..'; return $row }
    if ($row.Unity -match '(?i)\.meta$') { $row.Issue = 'unity path is a .meta'; return $row }
    if ($row.Guid -cnotmatch '^[0-9a-f]{32}$') { $row.Issue = 'guid is not 32 lowercase hex'; return $row }
    if ($row.Status -notin @('copied', 'existing')) { $row.Issue = 'status is not copied or existing'; return $row }
    $row.Valid = $true
    return $row
}

function Read-OrchAssetSourceMap {
    param($Config)
    $path = $Config.SourceMap
    if (-not [IO.File]::Exists($path)) { Throw-Orch 1 "asset source map not found: $path" }
    $lines = @([IO.File]::ReadAllLines($path))
    if ($lines.Count -eq 0) { Throw-Orch 1 "asset source map is empty: $path" }
    $header = @($lines[0] -split "`t")
    $columns = @{}
    foreach ($role in @('library', 'unity', 'guid', 'sha256', 'status')) {
        $name = [string]$Config.MapColumns.$role
        $at = [array]::IndexOf($header, $name)
        if ($at -lt 0) { Throw-Orch 1 "asset source map has no '$name' column: $path" }
        $columns[$role] = $at
    }
    $rows = New-Object System.Collections.ArrayList
    $index = @{}
    for ($i = 1; $i -lt $lines.Count; $i++) {
        if ([string]::IsNullOrWhiteSpace($lines[$i])) { continue }
        $row = New-OrchAssetSourceMapRow $Config $lines[$i] $i $columns
        if ([string]::IsNullOrWhiteSpace($row.LibraryKey)) {
            [void]$rows.Add($row)
            continue
        }
        if ($index.ContainsKey($row.LibraryKey)) { $row.Valid = $false; $row.Issue = 'duplicate library row' }
        $index[$row.LibraryKey] = $row
        [void]$rows.Add($row)
    }
    return [pscustomobject]@{ Path = $path; Rows = @($rows.ToArray()); Index = $index }
}

function Get-OrchAssetSourceMapRow {
    param($Map, [string] $LibraryPath)
    $key = ConvertTo-OrchAssetLibraryPath $LibraryPath
    if ($Map.Index.ContainsKey($key)) { return $Map.Index[$key] }
    return $null
}

function Get-OrchAssetMetaGuid {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return '' }
    foreach ($line in @([IO.File]::ReadAllLines($Path))) {
        $match = [regex]::Match($line, '^\s*guid:\s*([0-9a-fA-F]{32})\s*$')
        if ($match.Success) { return $match.Groups[1].Value.ToLowerInvariant() }
    }
    return ''
}

function Test-OrchAssetLibraryEntry {
    param($Entry)
    foreach ($name in @($Entry.params.PSObject.Properties.Name | Where-Object { $_ })) {
        if ([string]$Entry.params.$name.type -eq 'libraryItem') { return $true }
    }
    foreach ($token in @($Entry.run)) {
        $texts = if ($token -is [string]) { @([string]$token) } else { @($token.args) }
        foreach ($text in $texts) { if ([string]$text -match '\{(library|item)\}') { return $true } }
    }
    foreach ($check in @($Entry.check)) { if ([string]$check.file -match '\{(library|item)\}') { return $true } }
    return $false
}
