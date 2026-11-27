# Test-FleetLand.ps1 - `orch fleet land` safety: UserSeq, dry run, Assets, moved
# targets, backup/event recording and binary-safe landing. Windows PowerShell 5.1 only.
# Every source, lab, target and state root is under the lab test-state. No network,
# no live path, no real DeepSeek/Ollama/mailbox. Exit 0 means all passed.
[CmdletBinding()]
param()

# T19a: run only from a lab. This reads no store and writes nothing.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')

$ErrorActionPreference = 'Stop'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = [IO.Path]::GetFullPath((Join-Path $testBase ('fleet-land-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)))
if (-not $root.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a root outside test-state: $root" }
$null = [IO.Directory]::CreateDirectory($root)
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
$script:baseVars = @{
    ORCH_TEST_DEFAULT_ROOT = (Join-Path $root 'default-store')
    ORCH_FLEET_ROOT = (Join-Path $root 'default-fleet')
    ORCH_ROOT = (Join-Path $root 'default-store')
}

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}
function Invoke-Host([string[]] $HostArgs, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $script:baseVars.Keys) { $psi.EnvironmentVariables[$k] = [string]$script:baseVars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-OwnTree $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}
function Stop-OwnTree([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}
function Invoke-Orch([string] $State, [string[]] $CliArgs) {
    return Invoke-Host (@($orch) + $CliArgs + @('-StateRoot', $State))
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Bytes([string] $Path, [byte[]] $Bytes) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllBytes($Path, $Bytes)
}
function Write-Json([string] $Path, $Object) {
    Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n")
}
function Invoke-Git([string] $Repo, [string[]] $GitArgs) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $text = @(& git -C $Repo @GitArgs 2>&1 | ForEach-Object { [string]$_ }) }
    finally { $ErrorActionPreference = $old }
    return [pscustomobject]@{ exit = $LASTEXITCODE; out = ($text -join "`n"); lines = $text }
}
function Get-ShaBytes([byte[]] $Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Bytes)) } finally { $sha.Dispose() }
}
function Get-RelKey([string] $Path) { return ($Path -replace '\\', '/') }
function Get-TreeHashes([string] $Dir) {
    $map = @{}
    if (-not [IO.Directory]::Exists($Dir)) { return $map }
    foreach ($f in @([IO.Directory]::GetFiles($Dir, '*', [IO.SearchOption]::AllDirectories))) {
        $rel = Get-RelKey $f.Substring($Dir.Length).TrimStart('\')
        $map[$rel] = Get-ShaBytes ([IO.File]::ReadAllBytes($f))
    }
    return $map
}
function Test-TreeSame([string] $Dir, $Before) {
    $after = Get-TreeHashes $Dir
    if ($after.Count -ne $Before.Count) { return $false }
    foreach ($k in $Before.Keys) {
        if (-not $after.ContainsKey($k) -or [string]$after[$k] -ne [string]$Before[$k]) { return $false }
    }
    return $true
}
function Get-TextOf($Result) { return ([string]$Result.out + "`n" + [string]$Result.err) }
function Get-NormText($Result) { return ((Get-TextOf $Result) -replace '\\', '/') }
function Copy-Tree([string] $Source, [string] $Target) {
    $null = [IO.Directory]::CreateDirectory($Target)
    foreach ($f in @([IO.Directory]::GetFiles($Source, '*', [IO.SearchOption]::AllDirectories))) {
        $rel = $f.Substring($Source.Length).TrimStart('\')
        if ($rel -match '(?i)^\.git(\\|$)') { continue }
        $dst = Join-Path $Target $rel
        $dir = [IO.Path]::GetDirectoryName($dst)
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        [IO.File]::Copy($f, $dst, $true)
    }
}
function New-FakeSource {
    $src = Join-Path $root 'source'
    $null = New-Item -ItemType Directory -Path $src -Force
    $null = Invoke-Git $src @('init', '-q')
    $null = Invoke-Git $src @('config', 'user.email', 'fleet-land@example.invalid')
    $null = Invoke-Git $src @('config', 'user.name', 'Fleet Land Test')
    Write-Text (Join-Path $src 'src\a.txt') "a0`n"
    Write-Text (Join-Path $src 'src\b.txt') "b0`n"
    Write-Text (Join-Path $src 'src\nested\c.txt') "c0`n"
    Write-Text (Join-Path $src 'docs\readme.md') "docs0`n"
    Write-Text (Join-Path $src 'Assets\foo.asset') "asset0`n"
    Write-Bytes (Join-Path $src 'art\icon.png') ([byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01))
    $null = Invoke-Git $src @('add', '-A')
    $null = Invoke-Git $src @('commit', '-q', '-m', 'base')
    return $src
}
function New-LabCase([string] $Name, [string] $Source) {
    $dir = Join-Path $root $Name
    $fleet = Join-Path $dir 'fleet'
    $state = Join-Path $dir 'state'
    $target = Join-Path $dir 'target'
    $null = New-Item -ItemType Directory -Path $fleet -Force
    $null = New-Item -ItemType Directory -Path $state -Force
    $area = $Name.ToLowerInvariant()
    $r = Invoke-Orch $state @('lab', 'new', '-Area', $area, '-Source', $Source, '-FleetRoot', $fleet)
    if ($r.exit -ne 0) { throw "lab new failed for ${Name}: exit=$($r.exit) $(Get-TextOf $r)" }
    $lab = Join-Path $fleet $area
    if (-not [IO.File]::Exists((Join-Path $lab 'lab.json'))) { throw "lab new made no lab.json: $lab" }
    Copy-Tree $Source $target
    return [pscustomobject]@{ Name = $Name; Dir = $dir; Fleet = $fleet; State = $state; Target = $target; Area = $area; Lab = $lab }
}
function New-Job([string] $State, [string] $Id, [string] $Area, [string] $Lab, [string] $Fleet, [string[]] $Files) {
    $now = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    $job = [ordered]@{
        id = $Id; area = $Area; taskFile = (Join-Path $root 'task.md'); priority = 0; needs = @()
        kind = 'deepseek'; model = 'test'; promptFile = ''; resultFile = ''; backend = ''
        taskType = 'default'; routeProvider = 'deepseek'; routeReason = 'test'; fallbackFrom = ''
        fallbackError = ''; fallbackTo = ''; firstError = ''; maxQueueMs = 0; fleetRoot = $Fleet
        state = 'finished'; created = $now; pid = 0; labRoot = $Lab; runDir = ''
        headerPath = ''; stdoutPath = ''; stderrPath = ''; startedUtc = $now; finishedUtc = $now
        result = 'pass'; runStatus = 'pass'; exitCode = 0; ownershipFail = $false
        offeredForLanding = $true; timedOut = $false; startHung = $false; emptyRun = $false
        filesChanged = @($Files); signatures = @(); areaFile = ''; digestIds = @(); digestError = ''
        ownershipViolations = @(); lastRefusedReason = ''; refusedUtc = ''; bookingId = ''
        cancelled = $false; startToken = ''; startRequestedUtc = ''
    }
    Write-Json (Join-Path $State 'fleet\state.json') ([ordered]@{ version = 1; nextId = 2; jobs = @($job) })
}
function Get-Events([string] $State) {
    $path = Join-Path $State 'events.jsonl'
    $list = @()
    if (-not [IO.File]::Exists($path)) { return @() }
    foreach ($line in @([IO.File]::ReadLines($path))) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $list += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }
    }
    return @($list)
}
function New-Say([string] $State, [string] $Words = 'land it') {
    $r = Invoke-Orch $State @('user', 'say', '-Words', $Words, '-Chat', 'fleet-land', '-Actor', 'user')
    $seq = 0
    foreach ($e in @(Get-Events $State)) { if ([string]$e.cmd -ceq 'user.say') { $seq = [int]$e.seq } }
    return [pscustomobject]@{ exit = $r.exit; seq = $seq; result = $r }
}
function Get-BackupCandidates([string] $CaseDir, [string] $Lab, [string] $Target, [string] $Source) {
    $hits = @()
    if (-not [IO.Directory]::Exists($CaseDir)) { return @() }
    foreach ($f in @([IO.Directory]::GetFiles($CaseDir, '*', [IO.SearchOption]::AllDirectories))) {
        if ($f.StartsWith($Lab + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
        if ($f.StartsWith($Target + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
        if ($f.StartsWith($Source + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
        if ($f -match '(?i)(\\|/)(backups?)(\\|/)|\.bak$|backup-') { $hits += $f }
    }
    return @($hits)
}
function Get-PropText($Object, [string[]] $Names) {
    foreach ($n in $Names) {
        $p = $Object.PSObject.Properties[$n]
        if ($null -ne $p -and -not [string]::IsNullOrWhiteSpace([string]$p.Value)) { return [string]$p.Value }
    }
    return ''
}
function Resolve-EventPath([string] $Path, [string] $State) {
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    if ([IO.Path]::IsPathRooted($Path)) { return $Path }
    return (Join-Path $State $Path)
}
function Quote-PsLiteral([string] $Text) { return "'" + $Text.Replace("'", "''") + "'" }
# A copy of the real command whose Assets guard always says "not an asset". A small
# harness loads the same dependencies and then the copy, so the must-detect exercises
# the real apply path instead of a stand-in. The real file is never modified.
function New-BrokenAssetsCommand([string] $CaseDir, [string] $State, [string] $Target, [int] $UserSeq) {
    $real = Join-Path $labRoot 'scripts\orch\OrchFleetLand.ps1'
    if (-not [IO.File]::Exists($real)) { return '' }
    $dir = Join-Path $CaseDir 'broken'
    $null = [IO.Directory]::CreateDirectory($dir)
    $copy = Join-Path $dir 'OrchFleetLand.ps1'
    [IO.File]::Copy($real, $copy, $true)
    $override = "`r`n# broken copy: lose the Unity slot booking guard.`r`n" +
        "function Test-OrchFleetLandAssetPath { param([string] `$Rel) return `$false }`r`n"
    [IO.File]::AppendAllText($copy, $override, (New-Object Text.UTF8Encoding($false)))
    $harness = Join-Path $dir 'Run-BrokenFleetLand.ps1'
    $orchDir = Join-Path $labRoot 'scripts\orch'
    $lines = @(
        '# small harness: load the dependencies, then the broken command copy.',
        "`$ErrorActionPreference = 'Stop'",
        ('$orchDir = ' + (Quote-PsLiteral $orchDir)),
        ('$broken = ' + (Quote-PsLiteral $copy)),
        ". (Join-Path `$orchDir 'OrchStore.ps1')",
        ". (Join-Path `$orchDir 'OrchCommands.ps1')",
        ". (Join-Path `$orchDir 'OrchFleetCommon.ps1')",
        ". (Join-Path `$orchDir 'OrchOwners.ps1')",
        ". (Join-Path `$orchDir 'OrchLab.ps1')",
        ". (Join-Path `$orchDir 'OrchFleetStore.ps1')",
        ". (Join-Path `$orchDir 'tools\OrchLandCommon.ps1')",
        ". `$broken",
        ('$tokens = @(''-Job'', ''job-0003'', ''-Apply'', ''-UserSeq'', ' + (Quote-PsLiteral ([string]$UserSeq)) + ', ''-Target'', ' + (Quote-PsLiteral $Target) + ')'),
        ('$result = Invoke-OrchFleetLand (ConvertTo-OrchArgs $tokens) ' + (Quote-PsLiteral $State)),
        'foreach ($line in @($result.Text)) { [Console]::Out.WriteLine([string]$line) }',
        'if ($null -ne $script:OrchResultExit) { exit [int]$script:OrchResultExit }',
        'exit 0'
    )
    [IO.File]::WriteAllText($harness, (($lines -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($false)))
    return $harness
}
function Test-BackupHolds([string] $Path, [string] $Rel, [byte[]] $Expected) {
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path)) { return $false }
    $item = Get-Item -LiteralPath $Path
    if (-not $item.PSIsContainer) {
        return ((Get-ShaBytes ([IO.File]::ReadAllBytes($Path))) -eq (Get-ShaBytes $Expected))
    }
    $leaf = $Rel.Substring($Rel.LastIndexOf('/') + 1)
    foreach ($f in @([IO.Directory]::GetFiles($Path, '*', [IO.SearchOption]::AllDirectories))) {
        $key = Get-RelKey $f.Substring($Path.Length).TrimStart('\')
        if (($key -eq $Rel -or $key -eq $leaf -or $key.EndsWith('/' + $leaf)) -and ((Get-ShaBytes ([IO.File]::ReadAllBytes($f))) -eq (Get-ShaBytes $Expected))) { return $true }
    }
    return $false
}

Write-Host "fleet land: evidence under $root"
$source = New-FakeSource

# 1. -Apply without a recorded user.say seq is refused before anything is written.
Write-Host "`n[1] apply without -UserSeq"
$c = New-LabCase 'case1-no-userseq' $source
New-Job $c.State 'job-0001' $c.Area $c.Lab $c.Fleet @('src/a.txt')
Write-Text (Join-Path $c.Lab 'src\a.txt') "lab change one`n"
$before = Get-TreeHashes $c.Target
$r = Invoke-Orch $c.State @('fleet', 'land', '-Job', 'job-0001', '-Apply', '-Target', $c.Target)
Check 'exit 2 when -Apply has no -UserSeq' ($r.exit -eq 2) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the refusal names -UserSeq/user.say' ((Get-TextOf $r) -match '(?i)userseq|user\.say') (Get-TextOf $r)
Check 'the target is byte-for-byte unchanged' (Test-TreeSame $c.Target $before)
Check 'no backup file was created' (@(Get-BackupCandidates $c.Dir $c.Lab $c.Target $source).Count -eq 0) (@(Get-BackupCandidates $c.Dir $c.Lab $c.Target $source) -join ', ')

# 2. Dry run lists the changed file and writes nothing.
Write-Host "`n[2] dry run"
$c = New-LabCase 'case2-dry' $source
New-Job $c.State 'job-0002' $c.Area $c.Lab $c.Fleet @('src/b.txt')
Write-Text (Join-Path $c.Lab 'src\b.txt') "lab change two`n"
$before = Get-TreeHashes $c.Target
$r = Invoke-Orch $c.State @('fleet', 'land', '-Job', 'job-0002', '-Target', $c.Target)
$text = Get-NormText $r
Check 'dry run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'dry run lists src/b.txt as changed' ($text -match 'src/b\.txt') $text
Check 'dry run says nothing was written' ($text -match '(?i)dry run: nothing was written') $text
Check 'dry run leaves the target byte-for-byte unchanged' (Test-TreeSame $c.Target $before)
Check 'dry run creates no backup' (@(Get-BackupCandidates $c.Dir $c.Lab $c.Target $source).Count -eq 0) (@(Get-BackupCandidates $c.Dir $c.Lab $c.Target $source) -join ', ')

# 3. An Assets/ change is never written; it needs a Unity slot booking (exit 5).
Write-Host "`n[3] Assets change"
$c = New-LabCase 'case3-assets' $source
New-Job $c.State 'job-0003' $c.Area $c.Lab $c.Fleet @('Assets/foo.asset')
Write-Text (Join-Path $c.Lab 'Assets\foo.asset') "asset changed in lab`n"
$say = New-Say $c.State
Check 'a user.say seq was recorded for the Assets case' ($say.exit -eq 0 -and $say.seq -gt 0) "exit=$($say.exit) seq=$($say.seq)"
$before = Get-TreeHashes $c.Target
$r = Invoke-Orch $c.State @('fleet', 'land', '-Job', 'job-0003', '-Apply', '-UserSeq', [string]$say.seq, '-Target', $c.Target)
$text = Get-TextOf $r
Check 'an Assets-only apply exits 5' ($r.exit -eq 5) "exit=$($r.exit) $text"
Check 'the output says it needs a Unity slot booking' ($text -match '(?i)needs a Unity slot booking') $text
Check 'the Assets file in the target is not written' (Test-TreeSame $c.Target $before)
Check 'the Assets file in the target keeps its base bytes' ((Get-ShaBytes ([IO.File]::ReadAllBytes((Join-Path $c.Target 'Assets\foo.asset')))) -eq (Get-ShaBytes ([IO.File]::ReadAllBytes((Join-Path $source 'Assets\foo.asset')))))
# Must-detect: a broken copy of the command (Assets guard disabled) does write Assets.
# The same target-hash check above would catch that write, so the hazard is visible.
$broken = New-BrokenAssetsCommand $c.Dir $c.State $c.Target $say.seq
$rb = Invoke-Host @($broken)
$afterBroken = Get-TreeHashes $c.Target
$assetKey = 'Assets/foo.asset'
MustDetect 'the Assets check catches a broken land copy that does write Assets' ($rb.exit -eq 0 -and $afterBroken.ContainsKey($assetKey) -and [string]$afterBroken[$assetKey] -ne [string]$before[$assetKey]) "exit=$($rb.exit) $(Get-TextOf $rb)"

# 4. A target moved since the lab base is refused with exit 2 and the file is named.
Write-Host "`n[4] moved target"
$c = New-LabCase 'case4-moved' $source
New-Job $c.State 'job-0004' $c.Area $c.Lab $c.Fleet @('src/a.txt')
Write-Text (Join-Path $c.Lab 'src\a.txt') "lab change four`n"
Write-Text (Join-Path $c.Target 'src\a.txt') "someone else changed the target`n"
$before = Get-TreeHashes $c.Target
$r = Invoke-Orch $c.State @('fleet', 'land', '-Job', 'job-0004', '-Target', $c.Target)
$text = Get-NormText $r
Check 'a moved target exits 2' ($r.exit -eq 2) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the moved file src/a.txt is named' ($text -match 'src/a\.txt') $text
Check 'the moved target file is not overwritten' (Test-TreeSame $c.Target $before)
Check 'the moved target still has its own bytes' ([IO.File]::ReadAllText((Join-Path $c.Target 'src\a.txt')) -eq "someone else changed the target`n")

# 5. Apply with a recorded user.say: bytes land, a backup and a fleet.land event exist,
#    and a deleted lab file is not deleted in the target.
Write-Host "`n[5] apply with -UserSeq"
$c = New-LabCase 'case5-apply' $source
New-Job $c.State 'job-0005' $c.Area $c.Lab $c.Fleet @('src/a.txt', 'src/nested/c.txt')
$preA = [IO.File]::ReadAllBytes((Join-Path $c.Target 'src\a.txt'))
$preC = [IO.File]::ReadAllBytes((Join-Path $c.Target 'src\nested\c.txt'))
Write-Text (Join-Path $c.Lab 'src\a.txt') "landed a`nsecond line`n"
[IO.File]::Delete((Join-Path $c.Lab 'src\nested\c.txt'))
$say = New-Say $c.State
Check 'a user.say seq was recorded for apply' ($say.exit -eq 0 -and $say.seq -gt 0) "exit=$($say.exit) seq=$($say.seq)"
$r = Invoke-Orch $c.State @('fleet', 'land', '-Job', 'job-0005', '-Apply', '-UserSeq', [string]$say.seq, '-Target', $c.Target)
$text = Get-TextOf $r
Check 'apply exits 0' ($r.exit -eq 0) "exit=$($r.exit) $text"
$labA = [IO.File]::ReadAllBytes((Join-Path $c.Lab 'src\a.txt'))
$tgtA = [IO.File]::ReadAllBytes((Join-Path $c.Target 'src\a.txt'))
Check 'src/a.txt lands byte-for-byte' ([Convert]::ToBase64String($labA) -eq [Convert]::ToBase64String($tgtA)) "lab=$($labA.Length) target=$($tgtA.Length)"
Check 'a deleted lab file is not deleted in the target' ([IO.File]::Exists((Join-Path $c.Target 'src\nested\c.txt')) -and [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $c.Target 'src\nested\c.txt'))) -eq [Convert]::ToBase64String($preC))
$events = @(Get-Events $c.State)
$land = $null
foreach ($e in $events) { if ([string]$e.cmd -ceq 'fleet.land') { $land = $e } }
Check 'a fleet.land event was appended' ($null -ne $land)
if ($null -ne $land) {
    $jobField = Get-PropText $land @('job', 'id', 'jobId')
    $filesField = $land.PSObject.Properties['files']
    $backupField = Get-PropText $land @('backup', 'backupPath', 'backupRoot')
    Check 'the event names the job' ($jobField -eq 'job-0005') "job=$jobField"
    $files = @()
    if ($null -ne $filesField) { $files = @($filesField.Value | ForEach-Object { [string]$_ }) }
    $fileHits = @($files | Where-Object { (Get-RelKey $_) -eq 'src/a.txt' })
    Check 'the event lists src/a.txt' ($fileHits.Count -eq 1) "files=$($files -join ',')"
    Check 'the event records a backup path' (-not [string]::IsNullOrWhiteSpace($backupField)) "backup=$backupField"
    $resolved = Resolve-EventPath $backupField $c.State
    Check 'the recorded backup path exists' (-not [string]::IsNullOrWhiteSpace($resolved) -and (Test-Path -LiteralPath $resolved)) "backup=$resolved"
    $holds = Test-BackupHolds $resolved 'src/a.txt' $preA
    if (-not $holds -and -not [string]::IsNullOrWhiteSpace($resolved)) {
        foreach ($f in @(Get-BackupCandidates $c.Dir $c.Lab $c.Target $source)) {
            if (Test-BackupHolds $f 'src/a.txt' $preA) { $holds = $true; break }
        }
    }
    Check 'the backup holds the pre-apply target bytes' $holds "backup=$resolved"
}
Check 'apply prints a backup marker' ($text -match '(?i)backup:') $text

# 6. A PNG change lands byte-identical (the binary-safe landing guard).
Write-Host "`n[6] PNG apply"
$c = New-LabCase 'case6-png' $source
New-Job $c.State 'job-0006' $c.Area $c.Lab $c.Fleet @('art/icon.png')
$png = [byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x03, 0x08, 0x06, 0x00, 0x00, 0x00, 0xFF, 0xEE, 0xDD, 0xCC)
Write-Bytes (Join-Path $c.Lab 'art\icon.png') $png
$say = New-Say $c.State 'land the png'
Check 'a user.say seq was recorded for the PNG case' ($say.exit -eq 0 -and $say.seq -gt 0) "exit=$($say.exit) seq=$($say.seq)"
$before = Get-TreeHashes $c.Target
$r = Invoke-Orch $c.State @('fleet', 'land', '-Job', 'job-0006', '-Apply', '-UserSeq', [string]$say.seq, '-Target', $c.Target)
Check 'the PNG apply exits 0' ($r.exit -eq 0) "exit=$($r.exit) $(Get-TextOf $r)"
$labPng = [IO.File]::ReadAllBytes((Join-Path $c.Lab 'art\icon.png'))
$tgtPng = [IO.File]::ReadAllBytes((Join-Path $c.Target 'art\icon.png'))
Check 'the PNG lands byte-identical' ([Convert]::ToBase64String($labPng) -eq [Convert]::ToBase64String($tgtPng)) "lab=$($labPng.Length) target=$($tgtPng.Length)"
$afterPng = Get-TreeHashes $c.Target
Check 'the PNG target differs from the base copy' ([string]$afterPng['art/icon.png'] -ne [string]$before['art/icon.png'])

Write-Host "`nfleet-land: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
