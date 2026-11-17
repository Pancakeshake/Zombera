# OrchSlotSteps.ps1 - state writing, backup/restore, apply checks and the hook process.
# Windows PowerShell 5.1. One state writer; a step entry is appended once and never edited.

function Get-OrchSlotUtc {
    if (Test-Path function:Get-OrchUtc) { return (Get-OrchUtc) }
    return [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-OrchSlotSafeName {
    param([string] $Value)
    $name = ([string]$Value) -replace '[^A-Za-z0-9._-]', '_'
    if ($name.Length -gt 80) { $name = $name.Substring(0, 80) }
    if ([string]::IsNullOrWhiteSpace($name)) { $name = 'slot' }
    return $name
}

function New-OrchSlotRunDirectory {
    param([string] $LabRoot, [string] $Id)
    $out = Join-Path $LabRoot 'out'
    if (-not [IO.Directory]::Exists($out)) { $null = [IO.Directory]::CreateDirectory($out) }
    $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture)
    $dir = Join-Path $out ((Get-OrchSlotSafeName $Id) + '-' + $stamp)
    if ([IO.Directory]::Exists($dir)) { $dir = $dir + '-' + $PID }
    $null = [IO.Directory]::CreateDirectory($dir)
    return $dir
}

function New-OrchSlotState {
    param([string] $Id, [string] $Actor, [string] $Booking, [string] $RunDir, [string] $LabRoot,
        [string] $RepoRoot, [string] $StateRoot, [string] $Patch, [string] $PatchSha256,
        [string] $TestFilter, [string] $TestFilterType, [string] $Hook, [int] $HookTimeoutSec,
        [bool] $Code, [int] $ReloadWaitSeconds)
    return [ordered]@{
        schema = 'orch.slot.state/1'
        id = $Id; actor = $Actor; booking = $Booking; runDir = $RunDir; labRoot = $LabRoot
        repoRoot = $RepoRoot; stateRoot = $StateRoot; patch = $Patch; patchSha256 = $PatchSha256
        testFilter = $TestFilter; testFilterType = $TestFilterType; hook = $Hook
        hookTimeoutSec = $HookTimeoutSec; code = [bool]$Code; reloadWaitSeconds = [int]$ReloadWaitSeconds
        startedUtc = (Get-OrchSlotUtc); result = 'running'; applyStarted = $false; patchApplied = $false
        rollback = 'not-needed'; dirtyOpenScenesBefore = $null; dirtyOpenScenesAfter = $null
        dirtyScenesChanged = $false; manifestPath = ''; steps = @()
    }
}

function Set-OrchSlotStateValue {
    param($State, [string] $Name, $Value)
    if ($State -is [System.Collections.IDictionary]) { $State[$Name] = $Value; return }
    if ($null -ne $State.PSObject.Properties[$Name]) { $State.$Name = $Value; return }
    $State | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
}

function Write-OrchSlotState {
    param($State, [string] $RunDir)
    $path = Join-Path $RunDir 'state.json'
    $tmp = Join-Path $RunDir 'state.json.tmp'
    $json = ConvertTo-Json -InputObject $State -Depth 12
    [IO.File]::WriteAllText($tmp, $json, (New-Object Text.UTF8Encoding($false)))
    try {
        if ([IO.File]::Exists($path)) { [IO.File]::Replace($tmp, $path, $null) }
        else { [IO.File]::Move($tmp, $path) }
    } catch {
        Move-Item -LiteralPath $tmp -Destination $path -Force
    }
}

function Add-OrchSlotStep {
    param($State, [string] $Name, [string] $Status, [string] $ErrorCode = '', [string] $Detail = '', [string] $RecipeRunDir = '')
    if ($Detail.Length -gt 2000) { $Detail = $Detail.Substring(0, 2000) }
    $entry = [ordered]@{
        name = $Name; status = $Status; errorCode = $ErrorCode; detail = $Detail
        recipeRunDir = $RecipeRunDir; utc = (Get-OrchSlotUtc)
    }
    $State.steps = @($State.steps) + $entry
    Write-OrchSlotState $State ([string]$State.runDir)
    return $entry
}

function Backup-OrchSlotTouched {
    param([string] $RepoRoot, [string] $RunDir, $Facts)
    $backupRoot = Join-Path $RunDir 'backup'
    if (-not [IO.Directory]::Exists($backupRoot)) { $null = [IO.Directory]::CreateDirectory($backupRoot) }
    $files = @()
    foreach ($rel in @($Facts.Paths)) {
        $source = Join-Path $RepoRoot ($rel -replace '/', '\')
        if (-not [IO.File]::Exists($source)) { continue }
        $dest = Join-Path $backupRoot ($rel -replace '/', '\')
        Backup-OrchLandFile $source $dest
        $files += [ordered]@{ path = $rel; sha256 = (Get-OrchSlotSha256 $dest) }
    }
    # Folders Apply will create; only these may be removed on rollback (Unity writes a .meta for an empty one).
    $newDirs = @()
    foreach ($rel in @($Facts.New)) {
        $dir = Split-Path -Parent ([string]$rel -replace '/', '\')
        while ($dir -and $newDirs -notcontains $dir -and -not [IO.Directory]::Exists((Join-Path $RepoRoot $dir))) {
            $newDirs += $dir; $dir = Split-Path -Parent $dir
        }
    }
    $manifest = [ordered]@{
        schema = 'orch.slot.backup/1'; files = @($files); new = @($Facts.New); deleted = @($Facts.Deleted); newDirs = @($newDirs)
    }
    $path = Join-Path $backupRoot 'manifest.json'
    [IO.File]::WriteAllText($path, (ConvertTo-Json -InputObject $manifest -Depth 8),
        (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]@{ Path = $path; Manifest = $manifest }
}

function Test-OrchSlotAppliedPaths {
    param([string] $RepoRoot, $Facts)
    $errors = @()
    foreach ($p in @($Facts.New)) {
        $full = Join-Path $RepoRoot ($p -replace '/', '\')
        if (-not [IO.File]::Exists($full)) { $errors += "new path is missing after apply: $p" }
    }
    foreach ($p in @($Facts.Deleted)) {
        $full = Join-Path $RepoRoot ($p -replace '/', '\')
        if ([IO.File]::Exists($full) -or [IO.Directory]::Exists($full)) { $errors += "deleted path still exists: $p" }
    }
    $special = @{}
    foreach ($p in @($Facts.New)) { $special[$p] = 'new' }
    foreach ($p in @($Facts.Deleted)) { $special[$p] = 'deleted' }
    foreach ($r in @($Facts.Renames)) {
        $special[[string]$r.old] = 'rename-old'; $special[[string]$r.new] = 'rename-new'
        $old = Join-Path $RepoRoot (([string]$r.old) -replace '/', '\')
        if ([IO.File]::Exists($old)) { $errors += "rename source still exists: $($r.old)" }
        $new = Join-Path $RepoRoot (([string]$r.new) -replace '/', '\')
        if (-not [IO.File]::Exists($new)) { $errors += "rename target is missing: $($r.new)" }
    }
    foreach ($p in @($Facts.Paths)) {
        if ($special.ContainsKey($p)) { continue }
        $full = Join-Path $RepoRoot ($p -replace '/', '\')
        if (-not [IO.File]::Exists($full)) { $errors += "path is missing after apply: $p" }
    }
    return @($errors)
}

function Restore-OrchSlotBackup {
    param([string] $RepoRoot, [string] $RunDir, $Manifest)
    $errors = @()
    foreach ($entry in @($Manifest.files)) {
        $rel = [string]$entry.path
        $target = Join-Path $RepoRoot ($rel -replace '/', '\')
        $source = Join-Path (Join-Path $RunDir 'backup') ($rel -replace '/', '\')
        if (-not [IO.File]::Exists($source)) { $errors += "backup is missing: $rel"; continue }
        $dir = [IO.Path]::GetDirectoryName($target)
        if ($dir -and -not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        try { [IO.File]::Copy($source, $target, $true) }
        catch { $errors += "could not restore: $rel"; continue }
        $actual = ''
        try { $actual = Get-OrchSlotSha256 $target } catch { $actual = '' }
        if ($actual -ine [string]$entry.sha256) { $errors += "restored file hash mismatch: $rel" }
    }
    foreach ($rel in @($Manifest.new)) {
        $target = Join-Path $RepoRoot ($rel -replace '/', '\')
        if (-not [IO.File]::Exists($target)) { continue }
        try { [IO.File]::Delete($target) } catch { $errors += "could not delete new path: $rel" }
    }
    foreach ($rel in @(@($Manifest.newDirs) | Where-Object { $_ } | Sort-Object { ([string]$_).Length } -Descending)) {
        $dir = Join-Path $RepoRoot ([string]$rel)
        if (-not [IO.Directory]::Exists($dir) -or @([IO.Directory]::GetFileSystemEntries($dir)).Count -gt 0) { continue }
        try { [IO.Directory]::Delete($dir) } catch { $errors += "could not delete new folder: $rel" }
    }
    return @($errors)
}

function Invoke-OrchSlotHook {
    param([string] $HookPath, [string] $RunDir, [string] $Id, [string] $Actor, [int] $TimeoutSeconds)
    $psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $argLine = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $HookPath,
            '-RunDir', $RunDir, '-Slot', $Id, '-Actor', $Actor) |
        ForEach-Object { ConvertTo-OrchProcessArg ([string]$_) }) -join ' '
    $out = Join-Path $RunDir 'hook.out.txt'
    $err = Join-Path $RunDir 'hook.err.txt'
    try {
        $p = Start-Process -FilePath $psExe -ArgumentList $argLine -PassThru -NoNewWindow `
            -RedirectStandardOutput $out -RedirectStandardError $err
    } catch {
        return [pscustomobject]@{ Status = 'failed'; ErrorCode = 'hook-exit'; Detail = $_.Exception.Message }
    }
    $null = $p.Handle
    $timedOut = -not $p.WaitForExit([Math]::Max(1, $TimeoutSeconds * 1000))
    if ($timedOut) {
        try { & taskkill.exe /T /F /PID $p.Id 2>&1 | Out-Null } catch { }
        $null = $p.WaitForExit(5000)
        try { $p.Refresh() } catch { }
        return [pscustomobject]@{ Status = 'failed'; ErrorCode = 'hook-timeout'; Detail = "hook timed out after ${TimeoutSeconds}s" }
    }
    try { $p.Refresh(); $code = [int]$p.ExitCode } catch { $code = -1 }
    if ($code -eq 0) { return [pscustomobject]@{ Status = 'passed'; ErrorCode = ''; Detail = 'exit=0' } }
    return [pscustomobject]@{ Status = 'failed'; ErrorCode = 'hook-exit'; Detail = "exit=$code" }
}

function Get-OrchSlotCheckDetail {
    param($Result, [string] $Name)
    foreach ($check in @($Result.checks)) {
        if ([string]$check.name -eq $Name) { return [string]$check.detail }
    }
    return ''
}
