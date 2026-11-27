# Test-ChatDeepSeekLabsCache.ps1 - T22c DeepSeek lab-run cache contract.
# The first read enumerates every configured run root; an unchanged second read is a
# cache hit that reads no run folder; a new run folder, -NoCache and a corrupt cache
# each fall back to a correct rescan. Windows PowerShell 5.1 only. Fixtures live only
# under this lab's test-state.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-deepseek-labs-cache-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside test-state: $full" }
    return $full
}
$root = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
function New-RunName([int] $MinutesAgo, [int] $Suffix) {
    return ([DateTime]::UtcNow.AddMinutes(-$MinutesAgo).ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-' + $Suffix)
}
function Write-Run([string] $LabPath, [string] $Name, [string] $Task, [bool] $Ended, [string] $Address = '') {
    $dir = Assert-TestPath (Join-Path $LabPath $Name)
    $null = [IO.Directory]::CreateDirectory($dir)
    Write-Text (Join-Path $dir 'task.txt') ($Task + "`n")
    Write-Text (Join-Path $dir 'summary.txt') ('summary for ' + $Task + "`n")
    if (-not [string]::IsNullOrWhiteSpace($Address)) { Write-Text (Join-Path $dir 'address.txt') ($Address + "`n") }
    if ($Ended) { Write-Text (Join-Path $dir 'final.txt') "ended`n" }
    return $dir
}
function Get-RunNames($Data) {
    $names = @()
    if ($null -ne $Data) {
        foreach ($r in @($Data.Runs)) { if ($null -ne $r) { $names += [string]$r.Name } }
    }
    return @($names | Sort-Object)
}
function Read-LabData([switch] $NoCache) {
    $result = $null
    $message = ''
    try {
        if ($NoCache) { $result = Get-OrchChatDeepSeekLabData -Root $root -NoCache }
        else { $result = Get-OrchChatDeepSeekLabData -Root $root }
    }
    catch { $message = $_.Exception.Message }
    return [pscustomobject]@{ Data = $result; Error = $message }
}
function Show-Summary {
    Write-Host ''
    Write-Host ("chat deepseek lab cache: {0} passed, {1} failed" -f $script:passes, $script:failures)
}

Write-Host 'fixture: 2 lab roots, 4 timestamp runs, 1 empty bridge'
$labsRoot = Assert-TestPath (Join-Path $root 'labs')
$labA = Assert-TestPath (Join-Path $labsRoot 'a')
$labB = Assert-TestPath (Join-Path $labsRoot 'b')
$null = [IO.Directory]::CreateDirectory($labA)
$null = [IO.Directory]::CreateDirectory($labB)
Write-Text (Join-Path $labA 'brief-orch-lab-a.md') "# Brief orch-lab-a: Alpha cache lab`n`n## The user's words`nprove the cache`n"
Write-Text (Join-Path $labB 'brief-orch-lab-b.md') "# Brief orch-lab-b: Beta cache lab`n`n## The user's words`nprove the cache`n"
$a1 = New-RunName 24 1
$a2 = New-RunName 18 2
$b1 = New-RunName 12 3
$b2 = New-RunName 6 4
$null = Write-Run $labA $a1 'alpha task one for hud-chat' $true 'hud-chat'
$null = Write-Run $labA $a2 'alpha task two still running' $false
$null = Write-Run $labB $b1 'beta task one for inv-chat' $true 'inv-chat'
$null = Write-Run $labB $b2 'beta task two ended' $true
$expectedFour = @($a1, $a2, $b1, $b2 | Sort-Object)

$cacheRoot = Assert-TestPath (Join-Path $root 'cache')
$null = [IO.Directory]::CreateDirectory($cacheRoot)
$emptyBridge = Assert-TestPath (Join-Path $root 'bridge-empty')
$null = [IO.Directory]::CreateDirectory($emptyBridge)
$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $labsRoot '*')
$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT = $cacheRoot
$env:ORCH_TEST_THREAD_BRIDGE_ROOT = $emptyBridge

# Baseline: the read-only snapshot and the rest of test-state must stay untouched.
$snapshot = Assert-TestPath (Join-Path $testState 'live-snapshot')
$snapshotExists = [IO.Directory]::Exists($snapshot)
$snapshotNames = @()
$snapshotStamp = [long]0
if ($snapshotExists) {
    $snapshotNames = @([IO.Directory]::GetFileSystemEntries($snapshot) | ForEach-Object { [IO.Path]::GetFileName($_) } | Sort-Object)
    $snapshotStamp = ([IO.Directory]::GetLastWriteTimeUtc($snapshot)).Ticks
}
$outsideRoot = $testState.TrimEnd('\')
$outsideNames = @([IO.Directory]::GetFileSystemEntries($outsideRoot) | ForEach-Object { [IO.Path]::GetFileName($_) } | Sort-Object)

Write-Host 'load the cache reader and its three dependencies'
$scripts = Join-Path $labRoot 'scripts\orch'
$cacheModule = Join-Path $scripts 'OrchChatDeepSeekLabsCache.ps1'
Check 'the cache module file exists' ([IO.File]::Exists($cacheModule)) ("path=$cacheModule")
if (-not [IO.File]::Exists($cacheModule)) { Show-Summary; exit 1 }
foreach ($f in @('OrchStore.ps1', 'OrchStoreWrite.ps1', 'OrchChats.ps1')) { . (Join-Path $scripts $f) }
. $cacheModule
$reader = Get-Command Get-OrchChatDeepSeekLabData -ErrorAction SilentlyContinue
Check 'the cache reader is loaded' ($null -ne $reader) ''
if ($null -eq $reader) { Show-Summary; exit 1 }

Write-Host 'first read: -NoCache enumerates both labs and writes the cache'
$firstCall = Read-LabData -NoCache
$first = $firstCall.Data
Check 'the first -NoCache read returns lab data' ($null -ne $first) $firstCall.Error
if ($null -eq $first) { Show-Summary; exit 1 }
$firstRuns = @($first.Runs)
$firstNames = Get-RunNames $first
Check 'the first read enumerates at least one run folder' ([int]$first.RunFoldersRead -gt 0) ("RunFoldersRead=$($first.RunFoldersRead)")
Check 'the first read scans at least one run root' ([int]$first.RootsRead -gt 0) ("RootsRead=$($first.RootsRead)")
Check 'the first read returns four runs' ($firstRuns.Count -eq 4) ("count=$($firstRuns.Count)")
Check 'the first read returns exactly the fixture run names' (($firstNames -join ',') -eq ($expectedFour -join ',')) ("names=" + ($firstNames -join ','))
Check 'the empty bridge fixture contributes no bridge runs' (@($first.BridgeRuns).Count -eq 0) ("BridgeRuns=$(@($first.BridgeRuns).Count)")
$firstCache = [string]$first.CachePath
$cachePrefix = $cacheRoot.TrimEnd('\') + '\'
$hasCachePath = -not [string]::IsNullOrWhiteSpace($firstCache)
Check 'CachePath is under the fixture cache root' ($hasCachePath -and $firstCache.StartsWith($cachePrefix, [StringComparison]::OrdinalIgnoreCase)) ("CachePath=$firstCache")
Check 'the cache file exists after the first read' ($hasCachePath -and [IO.File]::Exists($firstCache)) ("CachePath=$firstCache")
$cacheFiles = @([IO.Directory]::GetFiles($cacheRoot, '*', [IO.SearchOption]::TopDirectoryOnly))
Check 'the only cache-root file is the reported cache file' ($cacheFiles.Count -eq 1 -and $cacheFiles[0] -eq $firstCache) ("files=" + ($cacheFiles -join ','))
$labPrefix = $labsRoot.TrimEnd('\') + '\'
$badLabs = @()
foreach ($lab in @($first.Labs)) {
    $lp = [string]$lab.Path
    if ([string]::IsNullOrWhiteSpace($lp) -or -not ([IO.Path]::GetFullPath($lp)).StartsWith($labPrefix, [StringComparison]::OrdinalIgnoreCase)) { $badLabs += $lp }
}
Check 'both fixture lab roots are present in Labs' (@($first.Labs).Count -eq 2 -and $badLabs.Count -eq 0) ("labs=$(@($first.Labs).Count) bad=" + ($badLabs -join ','))

Write-Host 'second read: unchanged labs are a cache hit with no enumeration'
$secondCall = Read-LabData
$second = $secondCall.Data
Check 'the unchanged second read succeeds' ($null -ne $second) $secondCall.Error
Check 'the unchanged second read is a cache hit' ([bool]$second.CacheHit) ("CacheHit=$($second.CacheHit)")
Check 'a cache hit reads no run folders' ([int]$second.RunFoldersRead -eq 0) ("RunFoldersRead=$($second.RunFoldersRead)")
Check 'a cache hit reads no run roots' ([int]$second.RootsRead -eq 0) ("RootsRead=$($second.RootsRead)")
Check 'the cache hit returns the same four run names' (((Get-RunNames $second) -join ',') -eq ($firstNames -join ',')) ("names=" + ((Get-RunNames $second) -join ','))

Write-Host 'new run folder: the changed root must be rescanned'
$newRun = New-RunName 1 5
$null = Write-Run $labA $newRun 'alpha task three fresh' $false
[IO.Directory]::SetLastWriteTimeUtc($labA, [DateTime]::UtcNow)
$thirdCall = Read-LabData
$third = $thirdCall.Data
Check 'a new run folder forces a rescan' ($null -ne $third -and [int]$third.RunFoldersRead -gt 0) ("RunFoldersRead=$($third.RunFoldersRead) " + $thirdCall.Error)
$thirdNames = Get-RunNames $third
Check 'the new run is present after the rescan' ($thirdNames -contains $newRun) ("names=" + ($thirdNames -join ','))
Check 'the rescan returns all five runs' (@($third.Runs).Count -eq 5) ("count=$(@($third.Runs).Count)")

Write-Host 'next unchanged read: cache hit again'
$fourthCall = Read-LabData
$fourth = $fourthCall.Data
Check 'the next read after the rescan is a cache hit' ($null -ne $fourth -and [bool]$fourth.CacheHit) ("CacheHit=$($fourth.CacheHit) " + $fourthCall.Error)
Check 'the second cache hit reads no folders or roots' ([int]$fourth.RunFoldersRead -eq 0 -and [int]$fourth.RootsRead -eq 0) ("RunFoldersRead=$($fourth.RunFoldersRead) RootsRead=$($fourth.RootsRead)")
Check 'the second cache hit returns all five runs' (@($fourth.Runs).Count -eq 5 -and ((Get-RunNames $fourth) -join ',') -eq ($thirdNames -join ',')) ("count=$(@($fourth.Runs).Count)")

Write-Host 'expired cache: sealed runs are reused, no unchanged run folder is read'
$expiredJson = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($firstCache, [Text.Encoding]::UTF8))
$expiredJson.generatedUtc = [DateTime]::UtcNow.AddMinutes(-5).ToString('o')
[IO.File]::WriteAllText($firstCache, (ConvertTo-Json -InputObject $expiredJson -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
$expiredCall = Read-LabData
$expired = $expiredCall.Data
Check 'an expired cache is a miss' ($null -ne $expired -and -not [bool]$expired.CacheHit) ("CacheHit=$($expired.CacheHit) " + $expiredCall.Error)
Check 'an expired cache re-reads no unchanged run folder' ($null -ne $expired -and [int]$expired.RunFoldersRead -eq 0) ("RunFoldersRead=$($expired.RunFoldersRead)")
Check 'an expired cache returns all five runs' ($null -ne $expired -and @($expired.Runs).Count -eq 5 -and ((Get-RunNames $expired) -join ',') -eq ($thirdNames -join ',')) ("count=$(@($expired.Runs).Count)")

Write-Host '-NoCache: force a full enumeration and keep every run'
$fifthCall = Read-LabData -NoCache
$fifth = $fifthCall.Data
Check '-NoCache forces enumeration' ($null -ne $fifth -and [int]$fifth.RunFoldersRead -gt 0) ("RunFoldersRead=$($fifth.RunFoldersRead) " + $fifthCall.Error)
Check '-NoCache still returns all five runs' (@($fifth.Runs).Count -eq 5 -and ((Get-RunNames $fifth) -join ',') -eq ($thirdNames -join ',')) ("count=$(@($fifth.Runs).Count)")
$sealedText = @($expired.Runs | ForEach-Object { [string]$_.TaskPeek } | Sort-Object) -join "`n"
$freshText = @($fifth.Runs | ForEach-Object { [string]$_.TaskPeek } | Sort-Object) -join "`n"
Check 'a sealed run carries the same task text as a fresh read' ($sealedText -eq $freshText) ''

Write-Host 'corrupt cache: no throw, rescan, runs intact'
$corruptWriteError = ''
try { [IO.File]::WriteAllText($firstCache, '{not json', (New-Object Text.UTF8Encoding($false))) }
catch { $corruptWriteError = $_.Exception.Message }
Check 'the corrupt cache fixture was written' ([string]::IsNullOrEmpty($corruptWriteError)) $corruptWriteError
$corruptCall = Read-LabData
$corrupt = $corruptCall.Data
Check 'a corrupt cache does not throw' ($null -ne $corrupt) $corruptCall.Error
Check 'a corrupt cache leads to a rescan' ($null -ne $corrupt -and [int]$corrupt.RunFoldersRead -gt 0) ("RunFoldersRead=$($corrupt.RunFoldersRead)")
Check 'the rescan after corruption keeps all five runs' (@($corrupt.Runs).Count -eq 5 -and ((Get-RunNames $corrupt) -join ',') -eq ($thirdNames -join ',')) ("count=$(@($corrupt.Runs).Count)")
$rewritten = $false
if ($hasCachePath -and [IO.File]::Exists($firstCache)) {
    try { $null = ConvertFrom-Json ([IO.File]::ReadAllText($firstCache, [Text.Encoding]::UTF8)); $rewritten = $true } catch { }
}
Check 'the corrupt cache was replaced with valid JSON' $rewritten ''

Write-Host 'scope: everything came from the fixture, the snapshot stayed untouched'
$allRuns = @()
foreach ($data in @($first, $second, $third, $fourth, $fifth, $corrupt)) {
    if ($null -eq $data) { continue }
    foreach ($r in @($data.Runs)) { if ($null -ne $r) { $allRuns += ,$r } }
}
$rootPrefix = $root.TrimEnd('\') + '\'
$outside = @()
$pathText = New-Object System.Collections.Generic.List[string]
foreach ($r in $allRuns) {
    foreach ($t in @([string]$r.Path, [string]$r.LabPath, [string]$r.BriefFile)) {
        if (-not [string]::IsNullOrWhiteSpace($t)) { $pathText.Add($t) }
    }
    $p = [string]$r.Path
    if (-not [string]::IsNullOrWhiteSpace($p) -and -not ([IO.Path]::GetFullPath($p)).StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) { $outside += $p }
}
$joinedPaths = ($pathText.ToArray() -join "`n")
Check 'every discovered run path is under the fixture StateRoot' ($allRuns.Count -gt 0 -and $outside.Count -eq 0) ("all=$($allRuns.Count) outside=" + ($outside -join ','))
Check 'no fixture result refers to test-state\live-snapshot' ($joinedPaths.IndexOf($snapshot, [StringComparison]::OrdinalIgnoreCase) -lt 0) ''
$snapshotNamesAfter = @()
$snapshotStampAfter = [long]0
if ($snapshotExists -and [IO.Directory]::Exists($snapshot)) {
    $snapshotNamesAfter = @([IO.Directory]::GetFileSystemEntries($snapshot) | ForEach-Object { [IO.Path]::GetFileName($_) } | Sort-Object)
    $snapshotStampAfter = ([IO.Directory]::GetLastWriteTimeUtc($snapshot)).Ticks
}
Check 'the live snapshot was not written' ((-not $snapshotExists) -or ($snapshotStampAfter -eq $snapshotStamp -and (($snapshotNamesAfter -join ',') -eq ($snapshotNames -join ',')))) ''
$outsideNamesAfter = @([IO.Directory]::GetFileSystemEntries($outsideRoot) | ForEach-Object { [IO.Path]::GetFileName($_) } | Sort-Object)
Check 'no entry was created under test-state outside StateRoot' (($outsideNamesAfter -join ',') -eq ($outsideNames -join ',')) ''

Show-Summary
if ($script:failures -gt 0) { exit 1 }
exit 0
