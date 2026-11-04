#Requires -Version 5.1
<#
    RoofTrialGates.ps1 - file gates around the building-gen-lab roof slot (Windows PowerShell 5.1).

    Before : hash the real prefab and proxy trees, back up the house-plan ledgers and the five gitignored
             save-victims, hash the three frozen foreign files, record `git status`, and prove the scratch
             folder is absent.
    After  : FIRST check the three frozen foreign files (a change is STOP known-foreign-written and they are
             never restored), then re-hash the two trees (report only - NEVER restore them), restore changed
             ledgers and delete new ones, restore changed victims, diff `git status` while ignoring the
             applied roof patch, and prove the scratch folder and its .meta are gone.

    Read-only on Assets except the ledger/victim restores listed under After.
    Exit: Before 0 ok / 3 scratch folder present / 2 harness failure; After 0 pass / 1 fail.
#>
[CmdletBinding()]
param(
    [ValidateSet('Before', 'After')]
    [string]$Phase
)

$ErrorActionPreference = 'Stop'
$root = 'A:\Zombera'
$artifacts = Join-Path $root 'artifacts'
$gates = Join-Path $artifacts 'building-gen-lab\roof-slot\gates'
$ledgerBackup = Join-Path $gates 'ledger-backup'
$victimBackup = Join-Path $gates 'victim-backup'
$scratch = Join-Path $root 'Assets\ZZ_RoofTrialScratch'
$scratchMeta = $scratch + '.meta'
$prefabsRoot = Join-Path $root 'Assets\02_Shared\Prefabs\Building\Buildings_Modular_Complete'
$proxiesRoot = Join-Path $root 'Assets\02_Shared\Proxies\Buildings_Complete'

$victimNames = @(
    'IconCaptureRT.renderTexture'
    'Default Enviro Configuration 3_3_2.asset'
    'ZombieBB_Body_URP.mat'
    'AssetIndexer.asset'
    'RT_CharacterPreview.renderTexture'
)

# Already dirty in the editor's memory before the slot. Their hashes must not move; they are never restored.
$knownForeignNames = @(
    'Drawer27.fbx.meta'
    'AssetIndexer.asset'
    'Horse_Placeholder.fbx.meta'
)

# The applied roof patch. Its edits (and the new RoofPitch file plus .meta) are expected at After.
$ignoredGitPaths = @(
    'artifacts/building-gen-lab/roof-slot/'
    'Assets/Editor/ModularSingleLevelHouseGeneratorTool.Roofs.cs'
    'Assets/Editor/ModularSingleLevelHouseGeneratorTool.Generation.cs'
    'Assets/Editor/RoofTypeConfig.cs'
    'Assets/Editor/ModularSingleLevelHouseGeneratorTool.RoofPitch.cs'
)

function Get-RelativePath([string]$fullPath) {
    return $fullPath.Substring($root.Length + 1).Replace('\', '/')
}

function Get-HashList([string]$basePath) {
    $list = New-Object System.Collections.Generic.List[string]
    if (-not (Test-Path -LiteralPath $basePath -PathType Container)) { return $list.ToArray() }
    foreach ($file in (Get-ChildItem -LiteralPath $basePath -Recurse -File | Sort-Object FullName)) {
        $relative = Get-RelativePath $file.FullName
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $list.Add($hash + ' ' + $relative)
    }
    return $list.ToArray()
}

function Read-HashMap([string]$filePath) {
    $map = @{}
    if (-not (Test-Path -LiteralPath $filePath)) { return $map }
    foreach ($line in (Get-Content -LiteralPath $filePath)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $parts = $line -split ' ', 2
        if ($parts.Length -eq 2) { $map[$parts[1]] = $parts[0] }
    }
    return $map
}

function Get-OneHash([string]$filePath) {
    return (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Write-Lines([string]$filePath, [string[]]$lines) {
    if ($null -eq $lines -or $lines.Count -eq 0) {
        Set-Content -LiteralPath $filePath -Value '' -Encoding ASCII
        return
    }
    Set-Content -LiteralPath $filePath -Value $lines -Encoding ASCII
}

function Remove-GateFolder([string]$target) {
    $resolved = [System.IO.Path]::GetFullPath($target)
    $guard = [System.IO.Path]::GetFullPath($gates) + [System.IO.Path]::DirectorySeparatorChar
    if (-not $resolved.StartsWith($guard, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing to delete outside the gates folder: $resolved"
    }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}

function Compare-HashFiles([string]$label, [string]$basePath) {
    $beforeFile = Join-Path $gates ($label + '-before.txt')
    $afterFile = Join-Path $gates ($label + '-after.txt')
    $after = @(Get-HashList $basePath)
    Write-Lines $afterFile $after
    $beforeMap = Read-HashMap $beforeFile
    $afterMap = Read-HashMap $afterFile
    $changed = New-Object System.Collections.Generic.List[string]
    foreach ($path in $afterMap.Keys) {
        if (-not $beforeMap.ContainsKey($path) -or $beforeMap[$path] -ne $afterMap[$path]) { $changed.Add($path) }
    }
    foreach ($path in $beforeMap.Keys) {
        if (-not $afterMap.ContainsKey($path)) { $changed.Add($path) }
    }
    if ($changed.Count -eq 0) {
        Write-Host ("ok " + $label)
        return $null
    }
    Write-Host ("FAIL " + $label)
    foreach ($path in ($changed | Sort-Object -Unique)) { Write-Host ("  " + $path) }
    return "FAIL $label"
}

function Test-KnownForeignWritten {
    $beforeMap = Read-HashMap (Join-Path $gates 'known-foreign-before.txt')
    $afterMap = @{}
    foreach ($name in $knownForeignNames) {
        $hits = @(Get-ChildItem -LiteralPath (Join-Path $root 'Assets') -Recurse -File -Filter $name -ErrorAction SilentlyContinue)
        foreach ($hit in $hits) {
            $relative = Get-RelativePath $hit.FullName
            $afterMap[$relative] = Get-OneHash $hit.FullName
        }
    }
    $written = New-Object System.Collections.Generic.List[string]
    foreach ($path in $afterMap.Keys) {
        if (-not $beforeMap.ContainsKey($path) -or $beforeMap[$path] -ne $afterMap[$path]) { $written.Add($path) }
    }
    foreach ($path in $beforeMap.Keys) {
        if (-not $afterMap.ContainsKey($path)) { $written.Add($path) }
    }
    if ($written.Count -eq 0) {
        Write-Host 'ok known-foreign'
        return $false
    }
    foreach ($path in ($written | Sort-Object -Unique)) {
        Write-Host ("STOP known-foreign-written " + $path)
    }
    return $true
}

function Test-IgnoredGitLine([string]$line) {
    foreach ($ignored in $ignoredGitPaths) {
        if ($line.Contains($ignored)) { return $true }
    }
    return $false
}

function Invoke-Before {
    try { Write-VolumeCache A } catch { Write-Host ("volume cache skipped: " + $_.Exception.Message) }

    New-Item -ItemType Directory -Force -Path $gates | Out-Null
    Remove-GateFolder $ledgerBackup
    Remove-GateFolder $victimBackup
    New-Item -ItemType Directory -Force -Path $ledgerBackup | Out-Null
    New-Item -ItemType Directory -Force -Path $victimBackup | Out-Null

    # (a) real prefab tree
    $prefabs = @(Get-HashList $prefabsRoot)
    Write-Lines (Join-Path $gates 'prefabs-before.txt') $prefabs
    if (-not (Test-Path -LiteralPath $prefabsRoot -PathType Container)) {
        Write-Host ("WARN missing " + $prefabsRoot)
    }
    $prefabFiles = @(Get-ChildItem -LiteralPath $prefabsRoot -Recurse -File -Filter '*.prefab' -ErrorAction SilentlyContinue)
    Write-Host ("prefabs files={0} prefabFiles={1}" -f $prefabs.Count, $prefabFiles.Count)

    # (b) proxy tree
    $proxies = @(Get-HashList $proxiesRoot)
    Write-Lines (Join-Path $gates 'proxies-before.txt') $proxies
    if (-not (Test-Path -LiteralPath $proxiesRoot -PathType Container)) {
        Write-Host ("WARN missing " + $proxiesRoot)
    }
    $proxyFiles = @(Get-ChildItem -LiteralPath $proxiesRoot -Recurse -File -Filter '*.prefab' -ErrorAction SilentlyContinue)
    Write-Host ("proxies files={0} prefabFiles={1}" -f $proxies.Count, $proxyFiles.Count)

    # (c) plan ledgers
    $ledgers = @(Get-ChildItem -LiteralPath $artifacts -Filter 'house-plan-*.txt' -File -ErrorAction SilentlyContinue)
    $ledgerLines = New-Object System.Collections.Generic.List[string]
    foreach ($file in $ledgers) {
        Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $ledgerBackup $file.Name) -Force
        $ledgerLines.Add((Get-OneHash $file.FullName) + ' ' + $file.Name)
    }
    Write-Lines (Join-Path $gates 'ledgers-before.txt') $ledgerLines.ToArray()
    Write-Host ("ledgers files=" + $ledgers.Count)

    # (d) gitignored save-victims
    $victimLines = New-Object System.Collections.Generic.List[string]
    foreach ($name in $victimNames) {
        $hits = @(Get-ChildItem -LiteralPath (Join-Path $root 'Assets') -Recurse -File -Filter $name -ErrorAction SilentlyContinue)
        foreach ($hit in $hits) {
            $relative = Get-RelativePath $hit.FullName
            $target = Join-Path $victimBackup $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
            Copy-Item -LiteralPath $hit.FullName -Destination $target -Force
            $victimLines.Add((Get-OneHash $hit.FullName) + ' ' + $relative)
        }
        Write-Host ("victim " + $name + " hits=" + $hits.Count)
    }
    Write-Lines (Join-Path $gates 'victims-before.txt') $victimLines.ToArray()

    # (e) frozen foreign files: hash only, never backed up or restored.
    $foreignLines = New-Object System.Collections.Generic.List[string]
    foreach ($name in $knownForeignNames) {
        $hits = @(Get-ChildItem -LiteralPath (Join-Path $root 'Assets') -Recurse -File -Filter $name -ErrorAction SilentlyContinue)
        foreach ($hit in $hits) {
            $foreignLines.Add((Get-OneHash $hit.FullName) + ' ' + (Get-RelativePath $hit.FullName))
        }
        Write-Host ("known-foreign " + $name + " hits=" + $hits.Count)
    }
    Write-Lines (Join-Path $gates 'known-foreign-before.txt') $foreignLines.ToArray()

    # (f) git status
    $status = @(& git -C $root status --porcelain -uall)
    if ($LASTEXITCODE -ne 0) { throw "git status failed with exit code $LASTEXITCODE" }
    Write-Lines (Join-Path $gates 'git-before.txt') $status
    Write-Host ("git lines=" + $status.Count)

    # (g) the scratch folder must not exist before the slot
    if (Test-Path -LiteralPath $scratch) {
        Write-Host ("SCRATCH PRESENT " + $scratch)
        exit 3
    }
    if (Test-Path -LiteralPath $scratchMeta) {
        Write-Host ("SCRATCH META PRESENT " + $scratchMeta)
        exit 3
    }
    Write-Host "scratch=absent"
    exit 0
}

function Invoke-After {
    try { Write-VolumeCache A } catch { Write-Host ("volume cache skipped: " + $_.Exception.Message) }

    if (-not (Test-Path -LiteralPath $gates -PathType Container)) { throw "gates folder missing; run -Phase Before first" }
    foreach ($required in @('prefabs-before.txt', 'proxies-before.txt', 'ledgers-before.txt', 'victims-before.txt', 'known-foreign-before.txt', 'git-before.txt')) {
        if (-not (Test-Path -LiteralPath (Join-Path $gates $required))) {
            throw "missing $required; run -Phase Before first"
        }
    }
    $reasons = New-Object System.Collections.Generic.List[string]

    # (a) frozen foreign files: check FIRST, before any restore, and never restore them.
    if (Test-KnownForeignWritten) { $reasons.Add('STOP known-foreign-written') }

    # (b) + (c) report only - never restore the real prefab or proxy trees.
    $reason = Compare-HashFiles 'prefabs' $prefabsRoot
    if ($reason) { $reasons.Add($reason) }
    $reason = Compare-HashFiles 'proxies' $proxiesRoot
    if ($reason) { $reasons.Add($reason) }

    # (d) ledgers: restore changed, delete new, never leave a backed-up ledger missing.
    $ledgerBefore = Read-HashMap (Join-Path $gates 'ledgers-before.txt')
    $ledgerNow = @(Get-ChildItem -LiteralPath $artifacts -Filter 'house-plan-*.txt' -File -ErrorAction SilentlyContinue)
    $seenLedgers = @{}
    $ledgerFails = 0
    foreach ($file in $ledgerNow) {
        $seenLedgers[$file.Name] = $true
        $hash = Get-OneHash $file.FullName
        if (-not $ledgerBefore.ContainsKey($file.Name)) {
            Remove-Item -LiteralPath $file.FullName -Force
            Write-Host ("removed new ledger " + $file.Name)
            continue
        }
        if ($ledgerBefore[$file.Name] -eq $hash) { continue }
        $backup = Join-Path $ledgerBackup $file.Name
        if (-not (Test-Path -LiteralPath $backup)) {
            Write-Host ("FAIL ledger-backup-missing " + $file.Name)
            $reasons.Add("FAIL ledger-backup-missing")
            $ledgerFails++
            continue
        }
        Copy-Item -LiteralPath $backup -Destination $file.FullName -Force
        Write-Host ("restored ledger " + $file.Name)
    }
    foreach ($name in $ledgerBefore.Keys) {
        if ($seenLedgers.ContainsKey($name)) { continue }
        Write-Host ("FAIL ledger-missing " + $name)
        $reasons.Add("FAIL ledger-missing")
        $ledgerFails++
    }
    if ($ledgerFails -eq 0) { Write-Host "ok ledgers" }

    # (e) victims: any change (including a delete) is repaired from the backup.
    $victimBefore = Read-HashMap (Join-Path $gates 'victims-before.txt')
    $victimFails = 0
    foreach ($relative in $victimBefore.Keys) {
        $backup = Join-Path $victimBackup $relative
        if (-not (Test-Path -LiteralPath $backup)) {
            Write-Host ("FAIL victim-backup-missing " + $relative)
            $reasons.Add("FAIL victim-backup-missing")
            $victimFails++
            continue
        }
        $live = Join-Path $root $relative
        $changed = $true
        if (Test-Path -LiteralPath $live) {
            $liveHash = Get-OneHash $live
            $changed = $liveHash -ne $victimBefore[$relative]
        }
        if (-not $changed) { continue }
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $live) | Out-Null
        Copy-Item -LiteralPath $backup -Destination $live -Force
        Write-Host ("restored victim " + $relative)
    }
    if ($victimFails -eq 0) { Write-Host "ok victims" }

    # (f) git status: print every added/removed line that is not part of the applied roof patch.
    $status = @(& git -C $root status --porcelain -uall)
    if ($LASTEXITCODE -ne 0) { throw "git status failed with exit code $LASTEXITCODE" }
    Write-Lines (Join-Path $gates 'git-after.txt') $status
    $before = @(Get-Content -LiteralPath (Join-Path $gates 'git-before.txt'))
    $beforeSet = New-Object System.Collections.Generic.HashSet[string]
    $afterSet = New-Object System.Collections.Generic.HashSet[string]
    foreach ($line in $before) { if (-not [string]::IsNullOrWhiteSpace($line)) { [void]$beforeSet.Add($line) } }
    foreach ($line in $status) { if (-not [string]::IsNullOrWhiteSpace($line)) { [void]$afterSet.Add($line) } }
    $gitDiff = 0
    foreach ($line in $status) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        if ($beforeSet.Contains($line)) { continue }
        if (Test-IgnoredGitLine $line) { continue }
        Write-Host ("GITDIFF + " + $line)
        $gitDiff++
    }
    foreach ($line in $before) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        if ($afterSet.Contains($line)) { continue }
        if (Test-IgnoredGitLine $line) { continue }
        Write-Host ("GITDIFF - " + $line)
        $gitDiff++
    }
    if ($gitDiff -eq 0) { Write-Host "ok git-status" } else { $reasons.Add("FAIL git-status") }

    # (g) scratch folder and its .meta must be gone.
    $scratchFails = 0
    if (Test-Path -LiteralPath $scratch) {
        Write-Host ("FAIL scratch-folder " + $scratch)
        $reasons.Add("FAIL scratch-folder")
        $scratchFails++
    }
    if (Test-Path -LiteralPath $scratchMeta) {
        Write-Host ("FAIL scratch-meta " + $scratchMeta)
        $reasons.Add("FAIL scratch-meta")
        $scratchFails++
    }
    if ($scratchFails -eq 0) { Write-Host "ok scratch=absent" }

    if ($reasons.Count -eq 0) {
        Write-Host 'GATES PASS'
        exit 0
    }
    Write-Host ("GATES FAIL " + ($reasons -join '; '))
    exit 1
}

if ($Phase -eq 'Before') {
    try { Invoke-Before }
    catch {
        Write-Host ("GATES HARNESS FAILURE: " + $_.Exception.Message)
        exit 2
    }
}
elseif ($Phase -eq 'After') {
    try { Invoke-After }
    catch {
        Write-Host ("GATES FAIL " + $_.Exception.Message)
        exit 1
    }
}
else {
    Write-Host "Phase must be Before or After."
    exit 2
}
