# OrchAssetExport.ps1 - library ready/export plan, run and report.
# Function definitions only: dot-sourcing it loads no other file and touches no disk.

function Invoke-OrchAssetLibraryCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    if ($Verb -eq 'ready') { return (Invoke-OrchAssetReadyCommand $Tokens) }
    return (Invoke-OrchAssetExportCommand $Tokens $Root)
}

function Invoke-OrchAssetReadyCommand {
    param([string[]] $Tokens)
    $item = ''; $by = ''; $clear = $false
    $i = 0
    while ($i -lt @($Tokens).Count) {
        $token = [string]$Tokens[$i]
        if ($token -ieq '-By') {
            if ($i + 1 -ge @($Tokens).Count) { Throw-Orch 3 'option needs a value: -By' }
            $by = [string]$Tokens[$i + 1]; $i += 2; continue
        }
        if ($token -ieq '-Clear') { $clear = $true; $i++; continue }
        if ($token -ieq '-Json') { $i++; continue }
        if ($token.StartsWith('-')) { Throw-Orch 3 "unknown option: $token" }
        if ($item) { Throw-Orch 3 'usage: orch asset ready <item> -By <name> [-Clear]' }
        $item = $token; $i++
    }
    if ([string]::IsNullOrWhiteSpace($item)) { Throw-Orch 3 'usage: orch asset ready <item> -By <name> [-Clear]' }
    $config = Get-OrchAssetLibraryConfig
    $result = New-OrchAssetReadyMarker $config $item $by $clear
    $script:OrchResultExit = 0
    $lines = if ($result.Cleared) {
        @("item=$($result.Item)", 'cleared=true', "marker=$($result.Marker)")
    } else {
        @("item=$($result.Item)", "ready=true by=$by files=$($result.Files)", "marker=$($result.Marker)")
    }
    $data = [ordered]@{
        schema = 'orch.asset.ready.result/1'; item = $result.Item; ready = (-not $result.Cleared)
        cleared = [bool]$result.Cleared; by = $by; files = [int]$result.Files; marker = $result.Marker; exit = 0
    }
    return (New-OrchOutput $lines $data)
}

function New-OrchAssetExportRefusal {
    param([string] $Scope, [string] $Library, [string] $Unity, [string] $Status, [string] $Detail)
    return [ordered]@{ scope = $Scope; library = $Library; unity = $Unity; status = $Status; detail = $Detail }
}

function Set-OrchAssetExportRecordFromRow {
    param($Record, $Row, [string] $RepoRoot, [bool] $Linked = $false, [string] $Source = '')
    if (-not [bool]$Row.Valid) { $Record.Status = 'bad-map-row'; $Record.Detail = [string]$Row.Issue; return $Record }
    $Record.Unity = [string]$Row.Unity
    $Record.UnityFullPath = Join-Path $RepoRoot ($Record.Unity -replace '/', '\')
    $problem = Get-OwnedOutputPathProblem $Record.Unity
    if ($problem) { $Record.Status = 'owned-output'; $Record.Detail = $problem; return $Record }
    $meta = $Record.UnityFullPath + '.meta'
    if (-not [IO.File]::Exists($meta)) { $Record.Status = 'meta-missing'; $Record.Detail = $meta; return $Record }
    if ((Get-OrchAssetMetaGuid $meta) -cne [string]$Row.Guid) {
        $Record.Status = 'guid-mismatch'; $Record.Detail = "meta guid is not $($Row.Guid)"; return $Record
    }
    $exists = [IO.File]::Exists($Record.UnityFullPath)
    try { $linkCount = Get-OrchAssetLinkCount $Record.UnityFullPath }
    catch { $Record.Status = 'link-unknown'; $Record.Detail = [string]$_.Exception.Message; return $Record }
    if ($exists -and $linkCount -gt 1) {
        $Record.Status = 'linked-target'; $Record.Detail = 'Unity target is a hard link'; return $Record
    }
    $same = $exists -and ((Get-OrchAssetFileSha256 $Record.UnityFullPath) -ceq $Record.Sha256)
    if ($Linked) {
        $Record.Detail = "shared source $Source"
        if ($same) { $Record.Status = 'same' } else { $Record.Status = 'shared-changed' }
        return $Record
    }
    $Record.Status = $(if ($same) { 'same' } else { 'copy' })
    return $Record
}

function Test-OrchAssetLinkSource {
    param($Link, [string] $Sha256)
    if (-not [IO.File]::Exists([string]$Link.Source)) { return $false }
    return ((Get-OrchAssetFileSha256 ([string]$Link.Source)) -ceq $Sha256)
}

function Get-OrchAssetExportFileRecord {
    param($Map, $Config, [string] $RepoRoot, $File)
    $record = [pscustomobject]@{
        Library = $File.Relative; LibraryFullPath = $File.Path; Unity = ''; UnityFullPath = ''
        Status = ''; Detail = ''; Sha256 = ''
    }
    $record.Sha256 = Get-OrchAssetFileSha256 $File.Path
    $row = Get-OrchAssetSourceMapRow $Map $File.Path
    if ($null -ne $row) { return (Set-OrchAssetExportRecordFromRow $record $row $RepoRoot) }
    $link = Get-OrchAssetLinkEntry $Config $File.Path
    if ($null -eq $link) { $record.Status = 'no-map-row'; $record.Detail = 'no source-map row'; return $record }
    if ($link.Ambiguous) { $record.Status = 'link-ambiguous'; $record.Detail = 'link log has conflicting sources'; return $record }
    if (-not (Test-OrchAssetLinkSource $link $record.Sha256)) {
        $record.Status = 'link-sha-mismatch'; $record.Detail = "sha does not match link source $($link.SourceRelative)"; return $record
    }
    $row = Get-OrchAssetSourceMapRow $Map ([string]$link.Source)
    if ($null -eq $row) { $record.Status = 'no-map-row'; $record.Detail = "via link: $($link.SourceRelative)"; return $record }
    return (Set-OrchAssetExportRecordFromRow $record $row $RepoRoot $true ([string]$link.SourceRelative))
}

function Get-OrchAssetExportPlan {
    param($Config, $Map, [string] $RepoRoot, [string] $Item)
    $resolved = Resolve-OrchAssetLibraryItem $Config $Item
    if (-not [IO.Directory]::Exists($resolved.Folder)) { Throw-Orch 3 "asset library item does not exist: $Item" }
    $ready = Get-OrchAssetReadyState $resolved.Folder $Config.ExportIgnore
    $refusals = New-Object System.Collections.ArrayList
    if ($ready.State -eq 'missing') {
        [void]$refusals.Add((New-OrchAssetExportRefusal 'item' '' '' 'no-ready-marker' $ready.Reason))
    } elseif ($ready.State -eq 'stale') {
        [void]$refusals.Add((New-OrchAssetExportRefusal 'item' '' '' 'stale-ready-marker' $ready.Reason))
    }
    $files = New-Object System.Collections.ArrayList
    foreach ($file in @(Get-OrchAssetLibraryItemFiles $resolved.Folder $Config.ExportIgnore $true)) {
        $record = Get-OrchAssetExportFileRecord $Map $Config $RepoRoot $file
        [void]$files.Add($record)
        if ($record.Status -notin @('copy', 'same')) {
            [void]$refusals.Add((New-OrchAssetExportRefusal 'file' $record.Library $record.Unity $record.Status $record.Detail))
        }
    }
    $copy = @($files | Where-Object { $_.Status -eq 'copy' }).Count
    $same = @($files | Where-Object { $_.Status -eq 'same' }).Count
    return [pscustomobject]@{
        Schema = 'orch.asset.export.plan/1'; Item = $resolved.Name; Folder = $resolved.Folder
        ReadyState = $ready.State; Refused = ($refusals.Count -gt 0); Refusals = @($refusals.ToArray())
        Files = @($files.ToArray()); CopyCount = $copy; SameCount = $same; RefusedCount = $refusals.Count
    }
}

function Get-OrchAssetExportPlanText {
    param($Plan)
    $lines = @("item=$($Plan.Item)", "folder=$($Plan.Folder)", "marker=$($Plan.ReadyState)",
        "copy=$($Plan.CopyCount) same=$($Plan.SameCount) refused=$($Plan.RefusedCount)")
    foreach ($file in @($Plan.Files)) {
        if ($file.Status -eq 'copy') { $lines += "copy $($file.Library) -> $($file.Unity)" }
        elseif ($file.Status -eq 'same') {
            $detail = if ($file.Detail) { " ($($file.Detail))" } else { '' }
            $lines += "same $($file.Library) -> $($file.Unity)$detail"
        }
    }
    foreach ($refusal in @($Plan.Refusals)) {
        $what = if ($refusal.library) { $refusal.library } else { $Plan.Item }
        $lines += "refused $($refusal.status) $what $($refusal.detail)".Trim()
    }
    $lines += ('result=' + $(if ($Plan.Refused) { 'refused' } else { 'ok' }))
    return $lines
}

function Invoke-OrchAssetExportList {
    param($Config, $Map, [string] $RepoRoot)
    $items = New-Object System.Collections.ArrayList
    $lines = @()
    foreach ($tree in @(@($Config.ItemTrees) + @($Config.ExportOnlyTrees))) {
        if (-not [IO.Directory]::Exists($tree.Path)) { continue }
        $dirs = @(Get-ChildItem -LiteralPath $tree.Path -Recurse -Directory -Depth 4 -Force -ErrorAction SilentlyContinue | Sort-Object FullName)
        foreach ($dir in $dirs) {
            if (-not [IO.File]::Exists((Join-Path $dir.FullName 'ready.json'))) { continue }
            $relative = $dir.FullName.Substring($Config.Root.Length).TrimStart('\').Replace('\', '/')
            $plan = Get-OrchAssetExportPlan $Config $Map $RepoRoot $relative
            [void]$items.Add([ordered]@{
                item = $relative; marker = $plan.ReadyState; files = $plan.Files.Count
                copy = $plan.CopyCount; same = $plan.SameCount; refused = $plan.RefusedCount
            })
            $lines += "item=$relative marker=$($plan.ReadyState) files=$($plan.Files.Count) copy=$($plan.CopyCount) same=$($plan.SameCount) refused=$($plan.RefusedCount)"
        }
    }
    if ($items.Count -eq 0) { $lines += 'items=0' }
    $script:OrchResultExit = 0
    return (New-OrchOutput $lines ([ordered]@{ schema = 'orch.asset.export.list/1'; items = @($items.ToArray()) }))
}

function Invoke-OrchAssetExportCommand {
    param([string[]] $Tokens, [string] $Root)
    if (@($Tokens).Count -eq 0) { Throw-Orch 3 'usage: orch asset export <list|plan|run> [<item>] [-Slot <id>] [-Execute]' }
    $action = ([string]$Tokens[0]).ToLowerInvariant()
    $rest = @()
    if (@($Tokens).Count -gt 1) { $rest = @($Tokens[1..(@($Tokens).Count - 1)]) }
    if ($action -eq 'list') {
        $parsed = ConvertTo-OrchAssetParsed $rest
        if ($parsed.Execute) { Throw-Orch 3 'export list does not take -Execute' }
        $repo = Get-OrchAssetRepoRoot $Root $parsed.TestRepoRoot
        $config = Get-OrchAssetLibraryConfig
        $map = Read-OrchAssetSourceMap $config
        return (Invoke-OrchAssetExportList $config $map $repo)
    }
    if ($action -notin @('plan', 'run')) { Throw-Orch 3 "usage: unknown export verb '$action'" }
    $item = ''
    if ($rest.Count -gt 0 -and -not ([string]$rest[0]).StartsWith('-')) {
        $item = [string]$rest[0]
        if ($rest.Count -gt 1) { $rest = @($rest[1..($rest.Count - 1)]) } else { $rest = @() }
    }
    if ([string]::IsNullOrWhiteSpace($item)) { Throw-Orch 3 "usage: orch asset export $action <item>" }
    $parsed = ConvertTo-OrchAssetParsed $rest
    if ($action -eq 'plan' -and $parsed.Execute) { Throw-Orch 3 'export plan does not take -Execute' }
    $repo = Get-OrchAssetRepoRoot $Root $parsed.TestRepoRoot
    $config = Get-OrchAssetLibraryConfig
    $map = Read-OrchAssetSourceMap $config
    $plan = Get-OrchAssetExportPlan $config $map $repo $item
    if ($action -eq 'plan' -or -not $parsed.Execute) {
        $script:OrchResultExit = if ($plan.Refused) { 1 } else { 0 }
        $data = [ordered]@{
            schema = 'orch.asset.export.plan/1'; ok = (-not $plan.Refused); item = $plan.Item
            copy = $plan.CopyCount; same = $plan.SameCount; refused = $plan.RefusedCount; refusals = $plan.Refusals
        }
        return (New-OrchOutput (Get-OrchAssetExportPlanText $plan) $data)
    }
    return (Invoke-OrchAssetExportRun $repo $Root $parsed $plan)
}

function New-OrchAssetExportRunDirectory {
    param([string] $RepoRoot, [string] $Slug)
    $root = Join-Path $RepoRoot 'artifacts\asset-export\runs'
    if (-not [IO.Directory]::Exists($root)) { $null = [IO.Directory]::CreateDirectory($root) }
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ', [Globalization.CultureInfo]::InvariantCulture)
    $runDir = Join-Path $root "$stamp-$Slug"
    if ([IO.Directory]::Exists($runDir)) { $runDir = $runDir + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8) }
    $null = [IO.Directory]::CreateDirectory($runDir)
    return $runDir
}

function ConvertTo-OrchAssetItemSlug {
    param([string] $Item)
    return (([string]$Item).Replace('\', '__').Replace('/', '__'))
}

function Invoke-OrchAssetExportEval {
    param([string] $RepoRoot, [string] $StateRoot, [string] $Slot, [string] $EvalFile,
        [string] $TestExecutorPath, [string] $TestUnityJobPath, [int] $TimeoutSeconds)
    $runner = Resolve-OrchAssetUnityJobPath $StateRoot $TestUnityJobPath
    $argv = @('powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runner,
        '-EvalFile', "scripts/orch/recipes/asset-evals/$EvalFile", '-Slot', $Slot)
    $exe = ''
    if (-not [string]::IsNullOrWhiteSpace($TestExecutorPath)) {
        $exe = Resolve-OrchAssetTestPath $StateRoot $TestExecutorPath 'TestExecutorPath' $false
    } elseif (Test-OrchAssetTestState $StateRoot) {
        Throw-Orch 3 'test-state root requires an explicit -TestExecutorPath inside the lab test-state'
    } else {
        $exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    }
    return (Invoke-OrchRecipeProcess -Exe $exe -Arguments @($argv[1..($argv.Count - 1)]) -WorkingDirectory $RepoRoot `
        -TimeoutSeconds $TimeoutSeconds -MaxStdoutBytes 1048576 -MaxStderrBytes 1048576)
}

function Test-OrchAssetExportDirty {
    param($Process)
    if (-not $Process.Started -or $Process.TimedOut) {
        return [pscustomobject]@{ Ok = $false; Text = ''; Reason = 'dirty-before did not run' }
    }
    $text = ([string]$Process.Stdout).Trim()
    $match = [regex]::Match($text, '(?im)^\s*dirtyAssets\s*=\s*(\d+)\s+dirtyScenes\s*=\s*(\d+)\s*$')
    if (-not $match.Success) {
        return [pscustomobject]@{ Ok = $false; Text = $text; Reason = 'dirty-before output is not parseable' }
    }
    $assets = [int]$match.Groups[1].Value
    $scenes = [int]$match.Groups[2].Value
    if ($assets -ne 0 -or $scenes -ne 0) {
        return [pscustomobject]@{ Ok = $false; Text = $text; Reason = "dirty before export: dirtyAssets=$assets dirtyScenes=$scenes" }
    }
    return [pscustomobject]@{ Ok = $true; Text = $text; Reason = '' }
}

function Test-OrchAssetExportRefresh {
    param($Process)
    if (-not $Process.Started -or $Process.TimedOut) {
        return [pscustomobject]@{ Ok = $false; Text = ''; Reason = 'refresh did not run' }
    }
    $text = ([string]$Process.Stdout).Trim()
    if ($text -notmatch '(?i)refreshed\s*=\s*true') {
        return [pscustomobject]@{ Ok = $false; Text = $text; Reason = 'refresh output is not refreshed=true' }
    }
    return [pscustomobject]@{ Ok = $true; Text = $text; Reason = '' }
}

function Get-OrchAssetExportTargetDirs {
    param($Plan)
    $dirs = @()
    foreach ($file in @($Plan.Files)) {
        if ([string]::IsNullOrWhiteSpace([string]$file.UnityFullPath)) { continue }
        $dir = Split-Path $file.UnityFullPath -Parent
        if ($dirs -notcontains $dir) { $dirs += $dir }
    }
    return $dirs
}

function Copy-OrchAssetExportFile {
    param($File, [string] $BackupRoot)
    $destination = [string]$File.UnityFullPath
    if ([IO.File]::Exists($destination) -and (Get-OrchAssetLinkCount $destination) -gt 1) {
        throw "linked-target: $($File.Unity)"
    }
    if ([IO.File]::Exists($destination)) {
        $backup = Join-Path $BackupRoot ([string]$File.Unity -replace '/', '\')
        $backupParent = Split-Path $backup -Parent
        if (-not [IO.Directory]::Exists($backupParent)) { $null = [IO.Directory]::CreateDirectory($backupParent) }
        Copy-Item -LiteralPath $destination -Destination $backup -Force
    }
    $parent = Split-Path $destination -Parent
    if (-not [IO.Directory]::Exists($parent)) { $null = [IO.Directory]::CreateDirectory($parent) }
    Copy-Item -LiteralPath ([string]$File.LibraryFullPath) -Destination $destination -Force
    return (Get-OrchAssetFileSha256 $destination)
}

function Copy-OrchAssetExportFiles {
    param($Plan, [string] $BackupRoot)
    $copied = New-Object System.Collections.ArrayList
    foreach ($file in @($Plan.Files)) {
        if ($file.Status -ne 'copy') { continue }
        try { $hash = Copy-OrchAssetExportFile $file $BackupRoot }
        catch { return [pscustomobject]@{ Ok = $false; Copied = @($copied.ToArray()); Reason = "copy failed: $($_.Exception.Message)" } }
        if ($hash -cne $file.Sha256) {
            return [pscustomobject]@{ Ok = $false; Copied = @($copied.ToArray()); Reason = "hash mismatch after copy: $($file.Unity)" }
        }
        [void]$copied.Add([ordered]@{ library = $file.Library; unity = $file.Unity; sha256 = $hash })
    }
    return [pscustomobject]@{ Ok = $true; Copied = @($copied.ToArray()); Reason = '' }
}

function Get-OrchAssetExportMetaSnapshot {
    param([string] $RepoRoot, [string[]] $Dirs)
    $snapshot = @{}
    foreach ($dir in @($Dirs)) {
        if ([string]::IsNullOrWhiteSpace($dir) -or -not [IO.Directory]::Exists($dir)) { continue }
        foreach ($meta in @(Get-ChildItem -LiteralPath $dir -Filter '*.meta' -File -Force -ErrorAction SilentlyContinue)) {
            $relative = $meta.FullName.Substring($RepoRoot.Length).TrimStart('\').Replace('\', '/')
            $snapshot[$relative] = [pscustomobject]@{
                Sha256 = (Get-OrchAssetFileSha256 $meta.FullName); Guid = (Get-OrchAssetMetaGuid $meta.FullName)
            }
        }
    }
    return $snapshot
}

function Compare-OrchAssetExportMeta {
    param($Before, $After)
    $changes = @()
    foreach ($key in @($Before.Keys)) {
        if (-not $After.ContainsKey($key)) { $changes += "removed $key"; continue }
        if ($Before[$key].Sha256 -cne $After[$key].Sha256 -or $Before[$key].Guid -cne $After[$key].Guid) {
            $changes += "changed $key"
        }
    }
    foreach ($key in @($After.Keys)) { if (-not $Before.ContainsKey($key)) { $changes += "new $key" } }
    return $changes
}

function Write-OrchAssetExportReport {
    param([string] $RepoRoot, [string] $RunDir, [string] $Slug, $Report)
    $text = $Report | ConvertTo-Json -Depth 8
    $root = Join-Path $RepoRoot 'artifacts\asset-export'
    if (-not [IO.Directory]::Exists($root)) { $null = [IO.Directory]::CreateDirectory($root) }
    Write-OrchAssetTextFile (Join-Path $root "$Slug.json") $text
    Write-OrchAssetTextFile (Join-Path $RunDir 'report.json') $text
    return (Join-Path $root "$Slug.json")
}

function Save-OrchAssetExportFailure {
    param([string] $RepoRoot, [string] $RunDir, [string] $Slug, $Report, [string] $Reason)
    $Report['ok'] = $false
    $reportPath = Write-OrchAssetExportReport $RepoRoot $RunDir $Slug $Report
    $script:OrchResultExit = 1
    return (New-OrchOutput @("asset export failed: $Reason", "runDir: $RunDir", "report: $reportPath") $Report)
}

function Invoke-OrchAssetExportRun {
    param([string] $RepoRoot, [string] $StateRoot, $Parsed, $Plan)
    if ($Plan.Refused) {
        $script:OrchResultExit = 1
        return (New-OrchOutput (Get-OrchAssetExportPlanText $Plan) ([ordered]@{
            schema = 'orch.asset.export.plan/1'; ok = $false; item = $Plan.Item; refusals = $Plan.Refusals
        }))
    }
    if ([string]::IsNullOrWhiteSpace([string]$Parsed.Slot)) {
        $script:OrchResultExit = 2
        return (New-OrchOutput @('needs-slot: export run needs a booked editor slot', 'result=refused') ([ordered]@{
            schema = 'orch.asset.export/1'; ok = $false; item = $Plan.Item; reason = 'needs-slot'
        }))
    }
    $gate = Get-OrchRecipeGateDecision -Recipe ([pscustomobject]@{ kind = 'unity' }) -StateRoot $StateRoot -Slot ([string]$Parsed.Slot)
    if (-not $gate.Ok) {
        $script:OrchResultExit = 6
        return (New-OrchOutput @("blocked: $($gate.Rule) $($gate.Reason)", 'result=refused') ([ordered]@{
            schema = 'orch.asset.export/1'; ok = $false; item = $Plan.Item; reason = [string]$gate.Rule
        }))
    }
    $slug = ConvertTo-OrchAssetItemSlug $Plan.Item
    $runDir = New-OrchAssetExportRunDirectory $RepoRoot $slug
    $backupDir = Join-Path $runDir 'backup'
    $report = [ordered]@{
        schema = 'orch.asset.export/1'; item = $Plan.Item; at = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow))
        ok = $false; slot = [string]$Parsed.Slot; copied = @(); same = 0
        dirtyBefore = ''; refresh = ''; metaChanges = @(); backup = $backupDir
    }
    $timeout = if ([int]$Parsed.TestTimeoutSeconds -gt 0) { [int]$Parsed.TestTimeoutSeconds } else { 1800 }
    $dirtyProcess = Invoke-OrchAssetExportEval $RepoRoot $StateRoot ([string]$Parsed.Slot) 'export-dirty-before.cs' `
        $Parsed.TestExecutorPath $Parsed.TestUnityJobPath $timeout
    Write-OrchAssetTextFile (Join-Path $runDir 'dirty-before.txt') ([string]$dirtyProcess.Stdout)
    $dirty = Test-OrchAssetExportDirty $dirtyProcess
    $report['dirtyBefore'] = [string]$dirty.Text
    if (-not $dirty.Ok) { return (Save-OrchAssetExportFailure $RepoRoot $runDir $slug $report $dirty.Reason) }
    $dirs = @(Get-OrchAssetExportTargetDirs $Plan)
    $before = Get-OrchAssetExportMetaSnapshot $RepoRoot $dirs
    $copy = Copy-OrchAssetExportFiles $Plan $backupDir
    $report['copied'] = @($copy.Copied)
    if (-not $copy.Ok) { return (Save-OrchAssetExportFailure $RepoRoot $runDir $slug $report $copy.Reason) }
    $refreshProcess = Invoke-OrchAssetExportEval $RepoRoot $StateRoot ([string]$Parsed.Slot) 'export-refresh.cs' `
        $Parsed.TestExecutorPath $Parsed.TestUnityJobPath $timeout
    Write-OrchAssetTextFile (Join-Path $runDir 'refresh.txt') ([string]$refreshProcess.Stdout)
    $refresh = Test-OrchAssetExportRefresh $refreshProcess
    $report['refresh'] = [string]$refresh.Text
    if (-not $refresh.Ok) { return (Save-OrchAssetExportFailure $RepoRoot $runDir $slug $report $refresh.Reason) }
    $after = Get-OrchAssetExportMetaSnapshot $RepoRoot $dirs
    $changes = @(Compare-OrchAssetExportMeta $before $after)
    $report['metaChanges'] = @($changes)
    if ($changes.Count -gt 0) {
        return (Save-OrchAssetExportFailure $RepoRoot $runDir $slug $report ('meta files changed: ' + ($changes -join '; ')))
    }
    $report['same'] = [int]$Plan.SameCount
    $report['ok'] = $true
    $reportPath = Write-OrchAssetExportReport $RepoRoot $runDir $slug $report
    $script:OrchResultExit = 0
    $lines = @("item=$($Plan.Item)", "ok=true copied=$(@($copy.Copied).Count) same=$($Plan.SameCount)",
        "runDir: $runDir", "report: $reportPath")
    return (New-OrchOutput $lines $report)
}
