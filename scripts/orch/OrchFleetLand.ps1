# OrchFleetLand.ps1 - `orch fleet land`: land one finished job's lab changes into a target.
# Windows PowerShell 5.1 only. A dry run is the default. Apply never runs git in the target,
# never deletes a target file, and never writes Assets/ (a Unity slot booking) or *.meta.
# The backup is made before any write and every written file is verified afterwards.

if (-not (Test-Path function:Read-OrchFleetState)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Test-Path function:Read-OrchLabInfo)) { . (Join-Path $PSScriptRoot 'OrchLab.ps1') }
if (-not (Test-Path function:Read-OrchStore)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Test-OrchUserSay) -or -not (Test-Path function:Invoke-OrchMutation)) {
    . (Join-Path $PSScriptRoot 'OrchCommands.ps1')
}
$script:OrchFleetLandCommonPath = Join-Path $PSScriptRoot 'tools\OrchLandCommon.ps1'
if (-not (Test-Path function:Test-OrchLandBinary) -and [IO.File]::Exists($script:OrchFleetLandCommonPath)) {
    . $script:OrchFleetLandCommonPath
}

# A UTF-8 blob as text, with a BOM treated as encoding rather than content.
function Get-OrchFleetLandText {
    param($Bytes)
    if ($null -eq $Bytes) { return '' }
    $b = [byte[]]$Bytes
    $offset = 0
    if ($b.Length -ge 3 -and $b[0] -eq 0xEF -and $b[1] -eq 0xBB -and $b[2] -eq 0xBF) { $offset = 3 }
    return [Text.Encoding]::UTF8.GetString($b, $offset, $b.Length - $offset)
}

# Same path document parser as Get-OrchLabChangedPaths, but keeping the status.
function ConvertFrom-OrchFleetLandStatusPath {
    param([string] $Status, [string] $Rest)
    $path = $Rest
    if ($Status -match 'R' -and $Rest -match ' -> ') { $path = ($Rest -split ' -> ')[-1] }
    $path = $path.Trim()
    if ($path.StartsWith('"') -and $path.EndsWith('"') -and $path.Length -ge 2) {
        $path = $path.Substring(1, $path.Length - 2).Replace('\"', '"').Replace('\\', '\')
    }
    return (ConvertTo-OrchPathKey $path)
}

# The lab working-tree changes since the lab HEAD, as path + add|change|deleted.
function Get-OrchFleetLandChanges {
    param([string] $Lab)
    $r = Invoke-OrchGitText $Lab @('status', '--porcelain', '--untracked-files=all')
    if ($r.exit -ne 0) { Throw-Orch 2 "fleet land: git status failed in the lab :: $($r.out)" }
    $list = @()
    foreach ($line in @($r.lines)) {
        if ([string]::IsNullOrWhiteSpace($line) -or $line.Length -lt 4 -or $line[2] -ne ' ') { continue }
        $code = $line.Substring(0, 2)
        $path = ConvertFrom-OrchFleetLandStatusPath $code $line.Substring(3)
        if ([string]::IsNullOrWhiteSpace($path)) { continue }
        if ($path -match '^artifacts/agent-bridge(/|$)') { continue }
        # A status path is relative to the lab; anything that can escape it is refused.
        if ($path -match '(^|/)\.\.(/|$)' -or $path.StartsWith('/') -or $path -match '^[A-Za-z]:') {
            Throw-Orch 2 "fleet land: refusing an unsafe path from git: $path"
        }
        $kind = 'change'
        if ($code -eq '??' -or $code[0] -eq 'A') { $kind = 'add' }
        elseif ($code[0] -eq 'D' -or $code[1] -eq 'D') { $kind = 'deleted' }
        $list += [pscustomobject]@{ path = $path; status = $kind }
    }
    return @($list | Sort-Object path)
}

# Assets/ at any depth and any *.meta need the Unity slot booking, never a file write.
function Test-OrchFleetLandAssetPath {
    param([string] $Rel)
    if ($Rel -imatch '(^|/)Assets(/|$)') { return $true }
    return ($Rel -imatch '\.meta$')
}

# True when an existing target no longer matches the lab HEAD blob for that path.
function Test-OrchFleetLandTargetMoved {
    param([string] $Rel, [string] $TargetPath, $BaseBytes)
    if (-not [IO.File]::Exists($TargetPath)) { return $false }
    if ($null -eq $BaseBytes) { return $true }
    if (Test-OrchLandBinary $Rel $BaseBytes) {
        $targetBytes = [IO.File]::ReadAllBytes($TargetPath)
        return ((Get-OrchLandSha256 $targetBytes) -ne (Get-OrchLandSha256 $BaseBytes))
    }
    $targetText = [IO.File]::ReadAllText($TargetPath, [Text.Encoding]::UTF8)
    return (-not (Test-OrchLandTextEqual $targetText (Get-OrchFleetLandText $BaseBytes)))
}

function Invoke-OrchFleetLand {
    param($Parsed, [string] $Root, [string] $Actor = '')
    $script:OrchResultExit = $null
    if (-not [string]::IsNullOrWhiteSpace($Actor) -and (Test-Path function:Assert-OrchNotAgentActor)) {
        Assert-OrchNotAgentActor $Root $Actor 'land a fleet job'
    }

    # ConvertTo-OrchArgs may not yet know -Apply as a value-less flag; -Apply would then
    # swallow the next option and leave its value as the first positional. Put it back.
    $options = @{}
    if ($null -ne $Parsed -and $null -ne $Parsed.Options) {
        if ($Parsed.Options -is [System.Collections.IDictionary]) {
            foreach ($key in @($Parsed.Options.Keys)) { $options[([string]$key).ToLowerInvariant()] = [string]$Parsed.Options[$key] }
        } else {
            foreach ($prop in @($Parsed.Options.PSObject.Properties)) { $options[([string]$prop.Name).ToLowerInvariant()] = [string]$prop.Value }
        }
    }
    $positionals = @()
    if ($null -ne $Parsed -and $null -ne $Parsed.Positionals) { $positionals = @($Parsed.Positionals | ForEach-Object { [string]$_ }) }
    if ($options.ContainsKey('apply') -and $options['apply'] -match '^-[A-Za-z][A-Za-z0-9]*$') {
        $stranded = $options['apply'].Substring(1).ToLowerInvariant()
        if ($positionals.Count -gt 0) {
            $value = [string]$positionals[0]
            $positionals = @($positionals | Select-Object -Skip 1)
            if (-not $options.ContainsKey($stranded)) { $options[$stranded] = $value }
        }
    }
    $apply = $options.ContainsKey('apply')
    $jobId = ''
    if ($options.ContainsKey('job')) { $jobId = [string]$options['job'] }
    if ([string]::IsNullOrWhiteSpace($jobId)) {
        Throw-Orch 3 'usage: fleet land -Job <id> [-Apply -UserSeq <n>] [-Target <path>]'
    }

    $userSeq = 0
    $hasUserSeq = $false
    if ($options.ContainsKey('userseq')) {
        $rawSeq = [string]$options['userseq']
        if (-not [int]::TryParse($rawSeq, [ref]$userSeq) -or $userSeq -lt 1) {
            Throw-Orch 3 'usage: -UserSeq must be a positive integer'
        }
        $hasUserSeq = $true
    }

    $state = Read-OrchFleetState $Root
    $job = Find-OrchFleetJob $state $jobId
    if ($null -eq $job) { Throw-Orch 2 "fleet land: unknown job '$jobId'" }
    if (-not [bool]$job.offeredForLanding) {
        Throw-Orch 2 "fleet land: job '$jobId' is not offered for landing (offeredForLanding=$([bool]$job.offeredForLanding))"
    }

    # The user.say gate is prechecked before the first write and rechecked inside the
    # mutation that records fleet.land.
    if ($apply) {
        if (-not $hasUserSeq) {
            Throw-Orch 2 'refused: -Apply requires -UserSeq of a recorded user.say event'
        }
        $precheckStore = Read-OrchStore $Root
        if ($precheckStore.Health -ne 'ok') { Throw-Orch 5 "store=$($precheckStore.Health): fleet land writes refused" }
        if (-not (Test-OrchUserSay @($precheckStore.Events) $userSeq)) {
            Throw-Orch 2 "refused: seq $userSeq is not a user.say event"
        }
    }

    $area = [string]$job.area
    $lab = Resolve-OrchFleetLabPath $Root $job
    if ([string]::IsNullOrWhiteSpace($lab) -or -not [IO.Directory]::Exists($lab)) {
        Throw-Orch 2 "fleet land: no lab for job '$jobId' (area $area)"
    }
    $info = Read-OrchLabInfo $lab
    if ($null -eq $info) { Throw-Orch 2 "fleet land: lab has no lab.json: $lab" }
    # Read-only git: the base is the lab's HEAD, never anything in the target.
    $base = Get-OrchGitHead $lab
    $changes = @(Get-OrchFleetLandChanges $lab)
    if ($changes.Count -eq 0) {
        $lines = @("land $jobId area=${area}: no changed files; nothing to land")
        return (New-OrchOutput $lines ([ordered]@{ job = $jobId; area = $area; files = @(); changed = $false; applied = $false }))
    }

    $targetValue = ''
    if ($options.ContainsKey('target')) { $targetValue = [string]$options['target'] }
    if ([string]::IsNullOrWhiteSpace($targetValue)) { $targetValue = [string]$info.source }
    if ([string]::IsNullOrWhiteSpace($targetValue)) {
        Throw-Orch 2 'fleet land: lab.json has no source; pass -Target'
    }
    try { $targetRoot = [IO.Path]::GetFullPath($targetValue).TrimEnd('\') }
    catch { Throw-Orch 3 "fleet land: invalid target: $targetValue" }
    if (-not [IO.Directory]::Exists($targetRoot)) { Throw-Orch 2 "fleet land: target does not exist: $targetRoot" }

    $lines = @("land $jobId area=$area base=$base")
    foreach ($change in $changes) {
        $lines += ('{0,-8}{1}' -f [string]$change.status, [string]$change.path)
    }
    $assets = @($changes | Where-Object { Test-OrchFleetLandAssetPath ([string]$_.path) })
    foreach ($asset in $assets) { $lines += "needs a Unity slot booking: $([string]$asset.path)" }

    # Refuse before writing anything if any existing target moved since the lab HEAD.
    # Line endings are ignored for text and binaries are compared as SHA-256 bytes.
    $refused = @()
    foreach ($change in @($changes | Where-Object { [string]$_.status -ne 'deleted' })) {
        $rel = [string]$change.path
        $targetPath = Join-Path $targetRoot ($rel -replace '/', '\')
        if ([IO.Directory]::Exists($targetPath)) { Throw-Orch 2 "fleet land: target path is a directory: $rel" }
        $baseBytes = Get-OrchLandGitBlobBytes $lab ($base + ':' + $rel)
        if (Test-OrchFleetLandTargetMoved $rel $targetPath $baseBytes) { $refused += $rel }
    }
    if ($refused.Count -gt 0) {
        foreach ($rel in @($refused | Sort-Object -Unique)) {
            $lines += "refused: target changed since ${base}: $rel"
        }
        $script:OrchResultExit = 2
        $data = [ordered]@{
            job = $jobId; area = $area; lab = $lab; base = $base; target = $targetRoot
            files = @($changes | ForEach-Object { [string]$_.path }); refused = @($refused); applied = $false
        }
        return (New-OrchOutput $lines $data)
    }

    $nonAssets = @($changes | Where-Object { -not (Test-OrchFleetLandAssetPath ([string]$_.path)) })
    $writable = @($nonAssets | Where-Object { [string]$_.status -ne 'deleted' })
    $assetsOnly = ($nonAssets.Count -eq 0)
    $filesAsked = @($nonAssets | ForEach-Object { [string]$_.path })
    $deletedAsked = @($nonAssets | Where-Object { [string]$_.status -eq 'deleted' } | ForEach-Object { [string]$_.path })
    $assetsAsked = @($assets | ForEach-Object { [string]$_.path })

    if (-not $apply) {
        $lines += 'dry run: nothing was written (pass -Apply to land).'
        if ($assetsOnly) { $script:OrchResultExit = 5 }
        $data = [ordered]@{
            job = $jobId; area = $area; lab = $lab; base = $base; target = $targetRoot
            files = @($changes | ForEach-Object { [string]$_.path }); assets = @($assetsAsked); deleted = @($deletedAsked)
            dryRun = $true; applied = $false; backup = ''
        }
        return (New-OrchOutput $lines $data)
    }

    if ($assetsOnly) {
        $lines += 'nothing else was asked: no non-Assets files to land.'
        $script:OrchResultExit = 5
        $data = [ordered]@{
            job = $jobId; area = $area; lab = $lab; base = $base; target = $targetRoot
            files = @($changes | ForEach-Object { [string]$_.path }); assets = @($assetsAsked); deleted = @()
            dryRun = $false; applied = $false; backup = ''
        }
        return (New-OrchOutput $lines $data)
    }

    # Backup first: every existing target file this apply will write, copied as bytes.
    $stamp = (Get-Date).ToString('yyyyMMdd-HHmmssfff', [Globalization.CultureInfo]::InvariantCulture)
    $landRoot = Join-Path (Join-Path $Root 'fleet') 'land'
    $backupRoot = Join-Path $landRoot ($jobId + '-' + $stamp)
    $suffix = 1
    while ([IO.Directory]::Exists($backupRoot) -or [IO.File]::Exists($backupRoot)) {
        $backupRoot = Join-Path $landRoot ($jobId + '-' + $stamp + '-' + $suffix)
        $suffix++
    }
    $null = [IO.Directory]::CreateDirectory($backupRoot)

    $backedUp = @()
    foreach ($change in $writable) {
        $rel = [string]$change.path
        $targetPath = Join-Path $targetRoot ($rel -replace '/', '\')
        if (-not [IO.File]::Exists($targetPath)) { continue }
        $backupPath = Join-Path $backupRoot ($rel -replace '/', '\')
        Backup-OrchLandFile $targetPath $backupPath
        $backedUp += $rel
    }
    $manifest = [ordered]@{
        job = $jobId; area = $area; lab = $lab; base = $base; target = $targetRoot
        files = @($writable | ForEach-Object { [string]$_.path }); backedUp = @($backedUp); deleted = @($deletedAsked)
    }
    try {
        [IO.File]::WriteAllText((Join-Path $backupRoot 'manifest.json'),
            ((ConvertTo-Json -InputObject $manifest -Depth 8) + "`n"), (New-Object Text.UTF8Encoding($false)))
    } catch { }

    $written = @()
    foreach ($change in $writable) {
        $rel = [string]$change.path
        $targetPath = Join-Path $targetRoot ($rel -replace '/', '\')
        $sourcePath = Join-Path $lab ($rel -replace '/', '\')
        if (-not [IO.File]::Exists($sourcePath)) { Throw-Orch 2 "fleet land: lab file disappeared before landing: $rel" }
        $bytes = [IO.File]::ReadAllBytes($sourcePath)
        $isBinary = [bool](Test-OrchLandBinary $rel $bytes)
        $expectedText = ''
        if ($isBinary) {
            Write-OrchLandBytes $targetPath $bytes
        } else {
            $text = [IO.File]::ReadAllText($sourcePath, [Text.Encoding]::UTF8)
            $style = 'crlf'
            if ([IO.File]::Exists($targetPath)) { $style = [string](Get-OrchLandEolStyle $targetPath) }
            $expectedText = [string](ConvertTo-OrchLandEol $text $style)
            Write-OrchLandText $targetPath $expectedText
        }
        $written += [pscustomobject]@{
            Path = $rel; TargetPath = $targetPath; Binary = $isBinary; Bytes = $bytes; Text = $expectedText
        }
    }

    $lines += "backup: $backupRoot"
    $bad = @()
    foreach ($item in $written) {
        if (-not (Test-OrchLandWritten $item.TargetPath $item.Bytes $item.Binary $item.Text)) {
            $bad += [string]$item.Path
        }
    }
    if ($bad.Count -gt 0) {
        foreach ($rel in @($bad | Sort-Object -Unique)) { $lines += "verify failed: $rel" }
        $script:OrchResultExit = 4
        $data = [ordered]@{
            job = $jobId; area = $area; lab = $lab; base = $base; target = $targetRoot
            files = @($filesAsked); assets = @($assetsAsked); deleted = @($deletedAsked)
            backup = $backupRoot; applied = $true; verified = $false; failed = @($bad)
        }
        return (New-OrchOutput $lines $data)
    }

    $writtenPaths = @($written | ForEach-Object { [string]$_.Path })
    $mutation = Invoke-OrchMutation -Root $Root -Actor 'fleet' -Build {
        param($state, $events)
        if (-not (Test-OrchUserSay $events $userSeq)) {
            Throw-Orch 2 "refused: seq $userSeq is not a user.say event"
        }
        return [ordered]@{
            cmd = 'fleet.land'; job = $jobId; area = $area; files = @($writtenPaths)
            requested = @($filesAsked); backup = $backupRoot; userSeq = $userSeq
            target = $targetRoot; base = $base; deleted = @($deletedAsked); assets = @($assetsAsked)
        }
    }
    $lines += ("landed seq={0}; files={1} assets={2} deleted={3}" -f [int]$mutation.Event.seq, $written.Count, $assetsAsked.Count, $deletedAsked.Count)
    $data = [ordered]@{
        job = $jobId; area = $area; lab = $lab; base = $base; target = $targetRoot
        files = @($filesAsked); assets = @($assetsAsked); deleted = @($deletedAsked)
        backup = $backupRoot; applied = $true; verified = $true; seq = [int]$mutation.Event.seq
    }
    return (New-OrchOutput $lines $data)
}
