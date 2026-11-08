[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$stateRoot = Join-Path $labRoot 'test-state'
$caseRoot = Join-Path $stateRoot ('usage-discovery-cache-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $caseRoot -Force
. (Join-Path $PSScriptRoot '..\OrchUsageDiscoveryCache.ps1')
$runStart = [DateTimeOffset]::UtcNow
$checks = 0
function Check([string] $Name, [bool] $Pass) {
    $script:checks++
    if (-not $Pass) { throw "FAIL: $Name" }
    Write-Output ("ok  " + $Name)
}

function Assert-UnderLab([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not ($full.Equals($labRoot, [StringComparison]::OrdinalIgnoreCase) -or
        $full.StartsWith($labRoot + '\', [StringComparison]::OrdinalIgnoreCase))) {
        throw ("refused: write outside lab: " + $full)
    }
}

function New-DiscoveryCase([string] $Name) {
    $root = Join-Path $caseRoot $Name
    Assert-UnderLab $root
    $project = Join-Path $root 'project'
    $state = Join-Path $root 'state'
    $null = New-Item -ItemType Directory -Path $project -Force
    $null = New-Item -ItemType Directory -Path $state -Force
    return [pscustomobject]@{ Root = $root; Project = $project; State = $state }
}

function New-AssemblySet([string] $Project, [string[]] $Names, [datetime] $Utc) {
    $dir = Join-Path $Project 'Library\ScriptAssemblies'
    Assert-UnderLab $dir
    $null = New-Item -ItemType Directory -Path $dir -Force
    foreach ($name in $Names) {
        $path = Join-Path $dir $name
        Assert-UnderLab $path
        [IO.File]::WriteAllBytes($path, [byte[]](1, 2, 3, 4, 5, 6, 7, 8))
        [IO.File]::SetLastWriteTimeUtc($path, $Utc)
    }
}

function Write-DiscoveryFixture([string] $Path, [int] $Count, [int] $TestsCount) {
    Assert-UnderLab $Path
    $tests = @()
    for ($i = 0; $i -lt $TestsCount; $i++) {
        $tests += [ordered]@{
            FullName = ('Fixture.EditMode.Case' + $i)
            Assembly = 'Fixture.EditMode'
            Categories = @()
            Explicit = $false
        }
    }
    $payload = [ordered]@{
        success = $true
        data = [ordered]@{
            result = [ordered]@{ Mode = 'EditMode'; Count = $Count; Tests = $tests }
        }
    }
    $json = ConvertTo-Json -InputObject $payload -Depth 8 -Compress
    [IO.File]::WriteAllText($Path, $json, (New-Object Text.UTF8Encoding($false)))
}

function New-DiscoveryRecords {
    return @(
        [pscustomobject]@{
            id = 'unity-v1-test-discovery'; title = 'EditMode test discovery'
            status = 'not-run'; evidence = 'Awaiting an editor list.'
            durationMs = $null; completedUtc = '2026-01-01T00:00:00.000Z'
        },
        [pscustomobject]@{
            id = 'unity-v1-editor-ready'; title = 'Editor readiness'
            status = 'passed'; evidence = 'Editor ready=True; idle=True.'
            durationMs = 0; completedUtc = '2026-01-01T00:00:00.000Z'
        }
    )
}

function Get-CheckById($Records, [string] $Id) {
    $found = @($Records | Where-Object { [string]$_.id -ceq $Id })
    if ($found.Count -ne 1) { throw ("expected one record with id " + $Id) }
    return $found[0]
}

function ConvertTo-RecordJson($Record) {
    return (ConvertTo-Json -InputObject $Record -Depth 8 -Compress)
}

function Get-UtcOrNull($Value) {
    if ($null -eq $Value) { return $null }
    if ($Value -is [DateTimeOffset]) { return $Value.ToUniversalTime() }
    if ($Value -is [DateTime]) { return ([DateTimeOffset]$Value).ToUniversalTime() }
    $parsed = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse([string]$Value, [ref]$parsed)) { return $null }
    return $parsed.ToUniversalTime()
}

function Test-SameInstant($Left, $Right) {
    $a = Get-UtcOrNull $Left
    $b = Get-UtcOrNull $Right
    return ($null -ne $a -and $null -ne $b -and $a -eq $b)
}

function Get-CacheData([string] $State) {
    $path = Join-Path $State 'usage\unity-discovery-cache.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop) }
    catch { return $null }
}

$dllTime = [datetime]::SpecifyKind([datetime]'2026-01-01T00:00:00', [DateTimeKind]::Utc)
$completed = '2026-01-02T03:04:05.000Z'
$expectedCachePrefix = 'Cached: assemblies unchanged since the editor list at 2026-01-02T03:04Z'
$expectedDiscovery = '3 EditMode tests discovered; 0 executed'

# 1. Save then Resolve with unchanged assemblies.
$case1 = New-DiscoveryCase 'same-assemblies'
New-AssemblySet $case1.Project @('Game.dll', 'Plugins.dll') $dllTime
$fixture1 = Join-Path $case1.Root 'discovery.json'
Write-DiscoveryFixture $fixture1 3 3
Save-OrchUsageDiscoveryCache -StateRoot $case1.State -ProjectRoot $case1.Project -DiscoveryJson $fixture1 -DurationMs 9141 -CompletedUtc $completed

$cache1 = Get-CacheData $case1.State
$cacheFileOk = ($null -ne $cache1 -and [string]$cache1.version -ceq 'unity-discovery-cache-v1' -and [int]$cache1.discovered -eq 3)
Check 'save writes a unity-discovery-cache-v1 file with the discovered count' $cacheFileOk

$records1 = New-DiscoveryRecords
$targetBefore1 = ConvertTo-RecordJson (Get-CheckById $records1 'unity-v1-test-discovery')
$otherBefore1 = ConvertTo-RecordJson (Get-CheckById $records1 'unity-v1-editor-ready')
$resolved1 = @(Resolve-OrchUsageDiscoveryCheck -StateRoot $case1.State -ProjectRoot $case1.Project -Checks $records1)
$target1 = Get-CheckById $resolved1 'unity-v1-test-discovery'
$other1 = Get-CheckById $resolved1 'unity-v1-editor-ready'
$targetAfter1 = ConvertTo-RecordJson $target1
$otherAfter1 = ConvertTo-RecordJson $other1

Check 'unchanged assemblies resolve the discovery row as passed' ([string]$target1.status -ceq 'passed')
Check 'cached evidence names the editor list and the discovered total' (
    ([string]$target1.evidence).Contains($expectedCachePrefix) -and
    ([string]$target1.evidence).Contains($expectedDiscovery) -and
    ([string]$target1.evidence).Contains('Discovery does not imply execution.'))
$durationType1 = if ($null -ne $target1.durationMs) { $target1.durationMs.GetType().FullName } else { '' }
$duration1Ok = ($durationType1 -in @('System.Int32', 'System.Int64', 'System.Int16', 'System.UInt32', 'System.UInt64',
    'System.Single', 'System.Double', 'System.Decimal') -and [double]$target1.durationMs -ge 0)
Check 'cached resolution records a non-negative local key duration' $duration1Ok
$completed1 = Get-UtcOrNull $target1.completedUtc
Check 'cached resolution stamps a fresh completion time' (
    $null -ne $completed1 -and $completed1 -ge $runStart.AddMinutes(-5) -and $completed1 -le [DateTimeOffset]::UtcNow.AddMinutes(1))
Check 'non-discovery record is identical before and after resolution' ($otherBefore1 -ceq $otherAfter1)
Check 'only the discovery record changes on cached resolution' (
    $resolved1.Count -eq 2 -and $otherBefore1 -ceq $otherAfter1 -and $targetBefore1 -cne $targetAfter1)

# 2. Touch one assembly after the save.
$touchedDll = Join-Path $case1.Project 'Library\ScriptAssemblies\Game.dll'
[IO.File]::SetLastWriteTimeUtc($touchedDll, [datetime]::UtcNow)
$cacheCompleted = $cache1.completedUtc
$records2 = New-DiscoveryRecords
$resolved2 = @(Resolve-OrchUsageDiscoveryCheck -StateRoot $case1.State -ProjectRoot $case1.Project -Checks $records2)
$target2 = Get-CheckById $resolved2 'unity-v1-test-discovery'
Check 'touched assembly marks the discovery row not-run with no duration' (
    [string]$target2.status -ceq 'not-run' -and $null -eq $target2.durationMs)
Check 'changed key keeps the cache completion time exactly' (Test-SameInstant $target2.completedUtc $cacheCompleted)
Check 'changed key uses the exact re-run evidence' (
    [string]$target2.evidence -ceq 'Assemblies changed since the editor list at 2026-01-02T03:04Z; re-run list_tests in a Unity slot.')

# 3. Add an assembly after the save.
$case3 = New-DiscoveryCase 'added-assembly'
New-AssemblySet $case3.Project @('Game.dll') $dllTime
$fixture3 = Join-Path $case3.Root 'discovery.json'
Write-DiscoveryFixture $fixture3 3 3
Save-OrchUsageDiscoveryCache -StateRoot $case3.State -ProjectRoot $case3.Project -DiscoveryJson $fixture3 -DurationMs 10 -CompletedUtc $completed
New-AssemblySet $case3.Project @('Game.dll', 'Added.dll') $dllTime
$resolved3 = @(Resolve-OrchUsageDiscoveryCheck -StateRoot $case3.State -ProjectRoot $case3.Project -Checks (New-DiscoveryRecords))
Check 'added assembly marks the discovery row not-run' ([string](Get-CheckById $resolved3 'unity-v1-test-discovery').status -ceq 'not-run')

# 4. No cache file: the records must pass through untouched.
$case4 = New-DiscoveryCase 'no-cache'
New-AssemblySet $case4.Project @('Game.dll') $dllTime
$records4 = New-DiscoveryRecords
$targetBefore4 = ConvertTo-RecordJson (Get-CheckById $records4 'unity-v1-test-discovery')
$resolved4 = @(Resolve-OrchUsageDiscoveryCheck -StateRoot $case4.State -ProjectRoot $case4.Project -Checks $records4)
$target4 = Get-CheckById $resolved4 'unity-v1-test-discovery'
Check 'missing cache leaves the whole discovery record unchanged' (
    (ConvertTo-RecordJson $target4) -ceq $targetBefore4 -and
    [string]$target4.status -ceq 'not-run' -and
    [string]$target4.evidence -ceq 'Awaiting an editor list.' -and
    $null -eq $target4.durationMs -and
    [string]$target4.completedUtc -ceq '2026-01-01T00:00:00.000Z')
Check 'missing cache is not invented by resolution' (-not [IO.File]::Exists((Join-Path $case4.State 'usage\unity-discovery-cache.json')))

# 5. Corrupt cache files fail closed.
$case5 = New-DiscoveryCase 'corrupt-cache'
New-AssemblySet $case5.Project @('Game.dll') $dllTime
$cacheDir5 = Join-Path $case5.State 'usage'
$null = New-Item -ItemType Directory -Path $cacheDir5 -Force
$cachePath5 = Join-Path $cacheDir5 'unity-discovery-cache.json'
$records5 = New-DiscoveryRecords
$targetBefore5 = ConvertTo-RecordJson (Get-CheckById $records5 'unity-v1-test-discovery')
[IO.File]::WriteAllText($cachePath5, '{bad json', (New-Object Text.UTF8Encoding($false)))
$resolved5 = @(Resolve-OrchUsageDiscoveryCheck -StateRoot $case5.State -ProjectRoot $case5.Project -Checks $records5)
Check 'invalid cache JSON leaves the discovery record unchanged' (
    (ConvertTo-RecordJson (Get-CheckById $resolved5 'unity-v1-test-discovery')) -ceq $targetBefore5)
$wrongVersion = [ordered]@{ version = 'unity-discovery-cache-v0'; assembliesKey = ('a' * 64); discovered = 3; durationMs = 1; completedUtc = $completed }
[IO.File]::WriteAllText($cachePath5, (ConvertTo-Json -InputObject $wrongVersion -Compress), (New-Object Text.UTF8Encoding($false)))
$records5b = New-DiscoveryRecords
$targetBefore5b = ConvertTo-RecordJson (Get-CheckById $records5b 'unity-v1-test-discovery')
$resolved5b = @(Resolve-OrchUsageDiscoveryCheck -StateRoot $case5.State -ProjectRoot $case5.Project -Checks $records5b)
Check 'wrong cache version leaves the discovery record unchanged' (
    (ConvertTo-RecordJson (Get-CheckById $resolved5b 'unity-v1-test-discovery')) -ceq $targetBefore5b)

# 6. Count must equal Tests.Count on save.
$case6 = New-DiscoveryCase 'count-mismatch'
New-AssemblySet $case6.Project @('Game.dll') $dllTime
$fixture6 = Join-Path $case6.Root 'discovery.json'
Write-DiscoveryFixture $fixture6 3 2
$threw6 = $false
try { $null = Save-OrchUsageDiscoveryCache -StateRoot $case6.State -ProjectRoot $case6.Project -DiscoveryJson $fixture6 -DurationMs 1 -CompletedUtc $completed }
catch { $threw6 = $true }
Check 'save refuses a Count that differs from Tests.Count' $threw6

# 7. An assembly newer than CompletedUtc predates the editor output.
$case7 = New-DiscoveryCase 'stale-output'
New-AssemblySet $case7.Project @('Game.dll') ([datetime]::UtcNow)
$fixture7 = Join-Path $case7.Root 'discovery.json'
Write-DiscoveryFixture $fixture7 3 3
$threw7 = $false
try { $null = Save-OrchUsageDiscoveryCache -StateRoot $case7.State -ProjectRoot $case7.Project -DiscoveryJson $fixture7 -DurationMs 1 -CompletedUtc $completed }
catch { $threw7 = $true }
Check 'save refuses an assembly newer than CompletedUtc' $threw7

Write-Output ("totalChecks: " + $checks)
