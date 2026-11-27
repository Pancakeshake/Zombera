if (-not (Test-Path function:Get-OrchJobsRootPath) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchPreflight.ps1 - `orch preflight`: read-only GO checks for the editor slot.
# Windows PowerShell 5.1 only. Read-only except baseline-saves, which writes only
# under the state root. Every check is a small function so the file stays traceable.
. (Join-Path $PSScriptRoot 'OrchPreflightEditor.ps1')
. (Join-Path $PSScriptRoot 'OrchPreflightSigmap.ps1')
. (Join-Path $PSScriptRoot 'OrchPreflightAgentsSize.ps1')


function Test-OrchPreflightFlag {
    param($Parsed, [string] $Name)
    return ((Get-OrchOpt $Parsed $Name) -eq 'true')
}

function Get-OrchPreflightNumber {
    param($Parsed, [string] $Name, [double] $Default, [double] $Min, [double] $Max)
    $raw = Get-OrchOpt $Parsed $Name
    if ([string]::IsNullOrWhiteSpace($raw)) { return $Default }
    $value = 0.0
    if (-not [double]::TryParse($raw, [ref]$value)) { Throw-Orch 3 "usage: -$Name must be a number" }
    if ($value -lt $Min -or $value -gt $Max) { Throw-Orch 3 "usage: -$Name must be between $Min and $Max" }
    return $value
}

function Get-OrchPreflightNames {
    param([string] $Raw, [string] $Default)
    if ([string]::IsNullOrWhiteSpace($Raw)) { $Raw = $Default }
    return @($Raw -split '[,;]' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

function Get-OrchPreflightDefaultSaves {
    return 'C:\Users\codyc\AppData\LocalLow\DefaultCompany\Zombera\Saves'
}

function New-OrchPreflightOptions {
    param($Parsed)
    $repo = Get-OrchOpt $Parsed 'repo'
    if ([string]::IsNullOrWhiteSpace($repo)) { $repo = Get-OrchLiveRepoRoot }
    $saves = Get-OrchOpt $Parsed 'savesdir'
    if ([string]::IsNullOrWhiteSpace($saves)) { $saves = Get-OrchPreflightDefaultSaves }
    $jobs = Get-OrchOpt $Parsed 'jobsdir'
    if ([string]::IsNullOrWhiteSpace($jobs)) { $jobs = Get-OrchJobsRootPath }
    return [pscustomobject]@{
        Slot = Get-OrchOpt $Parsed 'slot'
        Repo = $repo
        StatusBaseline = Get-OrchOpt $Parsed 'statusbaseline'
        SavesDir = $saves
        JobsDir = $jobs
        BlenderNames = Get-OrchPreflightNames (Get-OrchOpt $Parsed 'blendernames') 'blender'
        PlayerNames = Get-OrchPreflightNames (Get-OrchOpt $Parsed 'playernames') 'Zombera'
        UnityExe = Get-OrchOpt $Parsed 'unityexe'
        CpuMax = Get-OrchPreflightNumber $Parsed 'cpumax' 85 0 100
        CpuSample = Get-OrchPreflightNumber $Parsed 'cpusample' -1 0 100
        MinFreeGB = Get-OrchPreflightNumber $Parsed 'minfreegb' 20 0 1000000
        Offline = Test-OrchPreflightFlag $Parsed 'offline'
        NoDirtyAssets = Test-OrchPreflightFlag $Parsed 'nodirtyassets'
    }
}

# Root guard for the two test-only switches below. A stray environment variable
# outside the lab can never weaken a real preflight.
function Test-OrchPreflightTestRoot {
    param([string] $Root)
    return (Test-OrchUnderTestState $Root)
}

# Deliberately broken comparison, for the must-detect control only: under a lab
# root the Saves check compares nothing and therefore passes a changed file.
function Test-OrchPreflightSavesSkip {
    param([string] $Root)
    if ($env:ORCH_TEST_SAVES_SKIP -ne '1') { return $false }
    return (Test-OrchPreflightTestRoot $Root)
}

function Format-OrchPreflightList {
    param($Items, [int] $Max = 12)
    $all = @($Items)
    if ($all.Count -eq 0) { return '' }
    $shown = @($all | Select-Object -First $Max)
    $text = ($shown -join ',')
    if ($all.Count -gt $Max) { $text += ",+$($all.Count - $Max) more" }
    return $text
}

function Add-OrchPreflightCheck {
    param($Checks, [string] $Name, [string] $Status, [string] $Detail)
    $clean = ([string]$Detail) -replace "`r?`n", ' '
    if ([string]::IsNullOrWhiteSpace($clean)) { $clean = 'ok' }
    $Checks.Add([pscustomobject]@{ name = $Name; status = $Status; detail = $clean })
}

# C: is pinned because the real Saves folder lives there. The flush is advisory:
# a refused or missing cmdlet records INFO and hashing still runs.
function Add-OrchPreflightFlush {
    param($Checks)
    $cmd = Get-Command Write-VolumeCache -ErrorAction SilentlyContinue
    if ($null -eq $cmd) {
        Add-OrchPreflightCheck $Checks 'flush' 'INFO' 'unavailable (cmdlet missing)'
        return
    }
    try {
        Write-VolumeCache -DriveLetter C -ErrorAction Stop
        Add-OrchPreflightCheck $Checks 'flush' 'INFO' 'ok'
    } catch {
        $msg = ([string]$_.Exception.Message) -replace "`r?`n", ' '
        Add-OrchPreflightCheck $Checks 'flush' 'INFO' "unavailable ($msg)"
    }
}

function Get-OrchPreflightSha256 {
    param([string] $Path)
    $hash = Get-FileHash -LiteralPath $Path -Algorithm SHA256 -ErrorAction Stop
    return ([string]$hash.Hash).ToLowerInvariant()
}

function Get-OrchPreflightSavesFiles {
    param([string] $Dir)
    $root = [IO.Path]::GetFullPath($Dir).TrimEnd('\')
    if (-not [IO.Directory]::Exists($root)) { Throw-Orch 3 "saves dir not found: $root" }
    $files = @()
    foreach ($full in [IO.Directory]::EnumerateFiles($root, '*', [IO.SearchOption]::AllDirectories)) {
        $info = New-Object IO.FileInfo($full)
        $rel = $full.Substring($root.Length).TrimStart('\').Replace('\', '/')
        $files += [pscustomobject]@{ path = $rel; size = [long]$info.Length; sha256 = (Get-OrchPreflightSha256 $full) }
    }
    return @($files | Sort-Object path)
}

function Get-OrchPreflightManifestPath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'baselines') 'saves.json')
}

function Add-OrchPreflightSavesCheck {
    param($Checks, [string] $SavesDir, [string] $ManifestPath, [string] $Root)
    if (Test-OrchPreflightSavesSkip $Root) {
        Add-OrchPreflightCheck $Checks 'saves-baseline' 'PASS' 'control: comparison skipped'
        return
    }
    if (-not [IO.File]::Exists($ManifestPath)) {
        Add-OrchPreflightCheck $Checks 'saves-baseline' 'INFO' "no manifest ($ManifestPath)"
        return
    }
    Add-OrchPreflightFlush $Checks
    $manifest = $null
    try { $manifest = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($ManifestPath, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { Add-OrchPreflightCheck $Checks 'saves-baseline' 'FAIL' "manifest unreadable: $($_.Exception.Message)"; return }
    $actual = @()
    try { $actual = @(Get-OrchPreflightSavesFiles $SavesDir) }
    catch { Add-OrchPreflightCheck $Checks 'saves-baseline' 'FAIL' "saves unreadable: $($_.Exception.Message)"; return }
    $expected = @{}
    foreach ($f in @($manifest.files)) {
        if ($null -ne $f -and (Test-OrchProp $f 'path')) { $expected[[string]$f.path] = $f }
    }
    $actualMap = @{}
    foreach ($f in $actual) { $actualMap[[string]$f.path] = $f }
    $added = @(); $removed = @(); $changed = @()
    foreach ($f in $actual) {
        $key = [string]$f.path
        if (-not $expected.ContainsKey($key)) { $added += $key; continue }
        $e = $expected[$key]
        $same = ([long]$e.size -eq [long]$f.size) -and ([string]$e.sha256 -ieq [string]$f.sha256)
        if (-not $same) { $changed += $key }
    }
    foreach ($key in $expected.Keys) { if (-not $actualMap.ContainsKey([string]$key)) { $removed += [string]$key } }
    $detail = "files=$($actual.Count) added=$($added.Count) removed=$($removed.Count) changed=$($changed.Count)"
    if ($added.Count -gt 0) { $detail += " added:[$(Format-OrchPreflightList $added)]" }
    if ($removed.Count -gt 0) { $detail += " removed:[$(Format-OrchPreflightList $removed)]" }
    if ($changed.Count -gt 0) { $detail += " changed:[$(Format-OrchPreflightList $changed)]" }
    $status = 'PASS'
    if ($added.Count -gt 0 -or $removed.Count -gt 0 -or $changed.Count -gt 0) { $status = 'FAIL' }
    Add-OrchPreflightCheck $Checks 'saves-baseline' $status $detail
}

function Invoke-OrchPreflightGit {
    param([string] $Repo, [string[]] $GitArgs)
    $out = @(& git -C $Repo @GitArgs 2>$null)
    return [pscustomobject]@{ Code = [int]$LASTEXITCODE; Lines = @($out | ForEach-Object { [string]$_ }) }
}

function ConvertTo-OrchPreflightText {
    param([string] $Text)
    if ($null -eq $Text) { return '' }
    return (($Text -replace "`r`n", "`n").TrimEnd("`n"))
}

function Add-OrchPreflightGitChecks {
    param($Checks, [string] $Repo, [string] $StatusBaseline)
    if ($null -eq (Get-Command git -ErrorAction SilentlyContinue)) {
        Add-OrchPreflightCheck $Checks 'git-index-empty' 'FAIL' 'git not found'
        Add-OrchPreflightCheck $Checks 'git-status-baseline' 'FAIL' 'git not found'
        return
    }
    $index = Invoke-OrchPreflightGit $Repo @('diff', '--cached', '--name-only')
    if ($index.Code -ne 0) {
        Add-OrchPreflightCheck $Checks 'git-index-empty' 'FAIL' "git diff exited $($index.Code) for $Repo"
    } else {
        $staged = @($index.Lines | Where-Object { $_.Trim() })
        if ($staged.Count -gt 0) {
            Add-OrchPreflightCheck $Checks 'git-index-empty' 'FAIL' "staged=$($staged.Count) [$(Format-OrchPreflightList $staged)]"
        } else {
            Add-OrchPreflightCheck $Checks 'git-index-empty' 'PASS' 'no staged files'
        }
    }
    if ([string]::IsNullOrWhiteSpace($StatusBaseline)) {
        Add-OrchPreflightCheck $Checks 'git-status-baseline' 'INFO' 'no baseline given'
        return
    }
    if (-not [IO.File]::Exists($StatusBaseline)) {
        Add-OrchPreflightCheck $Checks 'git-status-baseline' 'FAIL' "baseline missing: $StatusBaseline"
        return
    }
    $status = Invoke-OrchPreflightGit $Repo @('status', '--porcelain=v1', '-uall')
    if ($status.Code -ne 0) {
        Add-OrchPreflightCheck $Checks 'git-status-baseline' 'FAIL' "git status exited $($status.Code) for $Repo"
        return
    }
    $expected = ConvertTo-OrchPreflightText ([IO.File]::ReadAllText($StatusBaseline, [Text.Encoding]::UTF8))
    $actual = ConvertTo-OrchPreflightText ($status.Lines -join "`n")
    if ($expected -ceq $actual) {
        Add-OrchPreflightCheck $Checks 'git-status-baseline' 'PASS' "matches baseline ($(@($expected -split "`n" | Where-Object { $_ }).Count) lines)"
    } else {
        $ec = @($expected -split "`n" | Where-Object { $_ }).Count
        $ac = @($actual -split "`n" | Where-Object { $_ }).Count
        Add-OrchPreflightCheck $Checks 'git-status-baseline' 'FAIL' "differs baseline=$ec actual=$ac lines"
    }
}

function Add-OrchPreflightProcessCheck {
    param($Checks, [string] $Name, [string[]] $ProcessNames, [string] $Label)
    $hits = @()
    foreach ($processName in @($ProcessNames)) {
        if ([string]::IsNullOrWhiteSpace($processName)) { continue }
        foreach ($p in @(Get-Process -Name $processName -ErrorAction SilentlyContinue)) {
            $hits += "$($p.ProcessName):$($p.Id)"
        }
    }
    if ($hits.Count -gt 0) {
        Add-OrchPreflightCheck $Checks $Name 'FAIL' "$Label running [$(Format-OrchPreflightList $hits)]"
    } else {
        Add-OrchPreflightCheck $Checks $Name 'PASS' "no $Label process"
    }
}

function Format-OrchPreflightNumber {
    param([double] $Value, [string] $Format = '0.0')
    return $Value.ToString($Format, [Globalization.CultureInfo]::InvariantCulture)
}

function Add-OrchPreflightCpuCheck {
    param($Checks, [double] $Max, [double] $Canned)
    $average = 0.0
    $source = 'avg'
    if ($Canned -ge 0) {
        $average = $Canned
        $source = 'sample'
    } else {
        $values = @()
        for ($i = 0; $i -lt 3; $i++) {
            $row = $null
            try {
                $row = @(Get-CimInstance -ClassName Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'" -ErrorAction Stop)[0]
            } catch {
                Add-OrchPreflightCheck $Checks 'cpu' 'FAIL' "measurement unavailable: $($_.Exception.Message)"
                return
            }
            if ($null -eq $row) {
                Add-OrchPreflightCheck $Checks 'cpu' 'FAIL' 'measurement unavailable: no _Total row'
                return
            }
            $values += [double]$row.PercentProcessorTime
            if ($i -lt 2) { Start-Sleep -Seconds 1 }
        }
        $average = ($values | Measure-Object -Average).Average
    }
    $maxText = Format-OrchPreflightNumber $Max '0.#'
    $detail = "$source=$((Format-OrchPreflightNumber $average))% max=$maxText"
    if ($average -lt $Max) {
        Add-OrchPreflightCheck $Checks 'cpu' 'PASS' $detail
    } else {
        Add-OrchPreflightCheck $Checks 'cpu' 'FAIL' $detail
    }
}

function Add-OrchPreflightDiskCheck {
    param($Checks, [string] $Letter, [double] $MinFreeGB)
    $drive = Get-PSDrive -Name $Letter -ErrorAction SilentlyContinue
    if ($null -eq $drive -or $null -eq $drive.Free) {
        Add-OrchPreflightCheck $Checks "disk-$($Letter.ToLowerInvariant())" 'FAIL' "drive $Letter not found"
        return
    }
    $freeGB = [double]$drive.Free / 1GB
    $detail = "free=$((Format-OrchPreflightNumber $freeGB))GB min=$((Format-OrchPreflightNumber $MinFreeGB 0))GB"
    if ($freeGB -ge $MinFreeGB) {
        Add-OrchPreflightCheck $Checks "disk-$($Letter.ToLowerInvariant())" 'PASS' $detail
    } else {
        Add-OrchPreflightCheck $Checks "disk-$($Letter.ToLowerInvariant())" 'FAIL' $detail
    }
}

function Add-OrchPreflightJobCheck {
    param($Checks, [string] $JobsDir)
    $file = Join-Path $JobsDir 'last-job.txt'
    if (-not [IO.File]::Exists($file)) {
        Add-OrchPreflightCheck $Checks 'job-queue-idle' 'INFO' "no last-job.txt in $JobsDir"
        return
    }
    $text = [IO.File]::ReadAllText($file, [Text.Encoding]::UTF8)
    $runningMatches = [regex]::Matches($text, '(?im)^\s*running\s*=\s*(true|false)\s*$')
    if ($runningMatches.Count -eq 0) {
        Add-OrchPreflightCheck $Checks 'job-queue-idle' 'FAIL' 'last-job.txt has no running= line'
        return
    }
    $running = ([string]$runningMatches[$runningMatches.Count - 1].Groups[1].Value).ToLowerInvariant()
    if ($running -eq 'true') {
        Add-OrchPreflightCheck $Checks 'job-queue-idle' 'FAIL' 'running=true'
    } else {
        Add-OrchPreflightCheck $Checks 'job-queue-idle' 'PASS' 'running=false'
    }
}

function Write-OrchPreflightEvent {
    param([string] $Root, [string] $Actor, [string] $Slot, [bool] $Ok, [object[]] $Failed)
    if (-not [IO.File]::Exists((Join-Path $Root 'events.jsonl'))) { return }
    $names = @($Failed | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })
    try {
        $null = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
            param($state, $eventList)
            # The preflight event is the record the GO decision is audited from.
            return [ordered]@{ cmd = 'preflight'; slot = $Slot; ok = $Ok; failed = $names }
        }
    } catch { }
}

function Invoke-OrchPreflight {
    param($Parsed, [string] $Root, [string] $Actor)
    $opts = New-OrchPreflightOptions $Parsed
    if ([string]::IsNullOrWhiteSpace($Actor)) { $Actor = 'preflight' }
    $gate = Get-OrchGate -StateRoot $Root
    # Fail closed before any check: an unhealthy store cannot be trusted or appended to.
    # -Offline still runs the read-only checks, but never writes the preflight event below.
    if (-not $opts.Offline -and $gate.present -and $gate.health -ne 'ok') {
        Throw-Orch 6 "held: store (store=$($gate.health))"
    }
    if (-not $opts.Offline -and $gate.present -and $gate.health -eq 'ok' -and $gate.holds.ContainsKey('editor')) {
        $reason = [string]$gate.holds['editor']
        Write-OrchPreflightEvent -Root $Root -Actor $Actor -Slot $opts.Slot -Ok $false -Failed @('editor')
        Throw-Orch 6 "held: editor ($reason)"
    }
    $checks = New-Object 'System.Collections.Generic.List[object]'
    Add-OrchPreflightGitChecks $checks $opts.Repo $opts.StatusBaseline
    Add-OrchPreflightSavesCheck $checks $opts.SavesDir (Get-OrchPreflightManifestPath $Root) $Root
    Add-OrchPreflightProcessCheck $checks 'no-blender' $opts.BlenderNames 'blender'
    Add-OrchPreflightProcessCheck $checks 'no-player' $opts.PlayerNames 'player'
    Add-OrchPreflightCpuCheck $checks $opts.CpuMax $opts.CpuSample
    Add-OrchPreflightDiskCheck $checks 'C' $opts.MinFreeGB
    Add-OrchPreflightDiskCheck $checks 'A' $opts.MinFreeGB
    Add-OrchPreflightJobCheck $checks $opts.JobsDir
    Add-OrchPreflightSigmapChecks $checks $opts.Repo
    Add-OrchPreflightAgentsSizeCheck $checks $opts.Repo
    if ($opts.Offline) {
        Add-OrchPreflightCheck $checks 'editor' 'INFO' 'skipped'
    } else {
        $exe = $opts.UnityExe
        if ([string]::IsNullOrWhiteSpace($exe)) {
            if (Test-OrchPreflightTestRoot $Root) { Throw-Orch 3 'test state root needs -UnityExe' }
            $exe = 'unity'
        }
        if ($null -eq (Get-Command $exe -ErrorAction SilentlyContinue) -and -not (Test-Path -LiteralPath $exe)) {
            Throw-Orch 3 "unity CLI not found: $exe"
        }
        $editorData = Get-OrchPreflightEditorData -Exe $exe -Repo $opts.Repo
        if (-not $editorData.Ok) {
            foreach ($name in @('editor-not-playing', 'editor-not-compiling', 'boot-open-clean', 'world-unloaded', 'no-tilde-roots', 'no-hidden-roots', 'dirty-assets')) {
                Add-OrchPreflightCheck $checks $name 'FAIL' ([string]$editorData.Error)
            }
        } else {
            Add-OrchPreflightEditorChecks $checks $editorData.Data $opts.NoDirtyAssets
        }
    }
    $failed = @($checks | Where-Object { $_.status -eq 'FAIL' } | ForEach-Object { $_.name })
    $ok = ($failed.Count -eq 0)
    if ($gate.health -eq 'ok') {
        Write-OrchPreflightEvent -Root $Root -Actor $Actor -Slot $opts.Slot -Ok $ok -Failed $failed
    }
    $script:OrchResultExit = 0
    if (-not $ok) { $script:OrchResultExit = 2 }
    $checkArray = $checks.ToArray()
    $lines = @($checkArray | ForEach-Object { "$($_.status) $($_.name) $($_.detail)" })
    return (New-OrchOutput $lines ([ordered]@{
        ok = $ok; slot = $opts.Slot; offline = $opts.Offline; checks = $checkArray
    }))
}

function Invoke-OrchPreflightBaselineSaves {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $saves = Get-OrchOpt $Parsed 'savesdir'
    if ([string]::IsNullOrWhiteSpace($saves)) { $saves = Get-OrchPreflightDefaultSaves }
    $saves = [IO.Path]::GetFullPath($saves)
    $flush = New-Object 'System.Collections.Generic.List[object]'
    Add-OrchPreflightFlush $flush
    $files = @()
    try { $files = @(Get-OrchPreflightSavesFiles $saves) }
    catch { Throw-Orch 3 $_.Exception.Message }
    $baseDir = Join-Path $Root 'baselines'
    $null = [IO.Directory]::CreateDirectory($baseDir)
    $path = Join-Path $baseDir 'saves.json'
    $manifest = [ordered]@{ version = 1; savesDir = $saves; createdUtc = (Get-OrchUtc); files = @($files) }
    $json = ConvertTo-Json -InputObject $manifest -Depth 6
    Write-OrchTextAtomic -Path $path -Text ($json + "`n")
    if ([IO.File]::Exists((Join-Path $Root 'events.jsonl'))) {
        try {
            $null = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
                param($state, $eventList)
                return [ordered]@{ cmd = 'preflight.baseline'; saves = $saves; files = [int]$files.Count; manifest = $path }
            }
        } catch { }
    }
    $flushText = [string]$flush[0].detail
    return (New-OrchOutput "wrote $path files=$($files.Count) flush=$flushText" ([ordered]@{
        manifest = $path; saves = $saves; files = [int]$files.Count; flush = $flushText
    }))
}

function Invoke-PreflightCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root, [string] $Actor)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        '' { return (Invoke-OrchPreflight $parsed $Root $Actor) }
        'baseline-saves' { return (Invoke-OrchPreflightBaselineSaves $parsed $Root $Actor) }
        default { Throw-Orch 3 "usage: unknown preflight command '$Verb'" }
    }
}
