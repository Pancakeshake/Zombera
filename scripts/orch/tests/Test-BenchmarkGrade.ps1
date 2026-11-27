[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$benchmarkRoot = Join-Path $PSScriptRoot '..\benchmarks'
. (Join-Path $PSScriptRoot '..\OrchBenchmarkGrade.ps1')
$checks = 0
function Check([string] $Name, [bool] $Pass) {
    $script:checks++
    if (-not $Pass) { throw "FAIL: $Name" }
    Write-Output ("ok  " + $Name)
}

$pack = Get-OrchBenchmarkPack $benchmarkRoot
Check 'pack loads with valid cross-references' ($pack.ok -eq $true -and $pack.error -eq '')
$tasks = @($pack.tasks)
Check 'catalogue has exactly sixteen tasks' ($tasks.Count -eq 16)
Check 'sample and expected counts match sixteen' (@($pack.samplesByKey.Keys).Count -eq 16 -and @($pack.expectedByKey.Keys).Count -eq 16)
foreach ($task in $tasks) {
    $key = [string]$task.id + '|sample-1'
    Check ([string]$task.id + ' joins one exact sample and expected answer') (
        @($task.sampleIds).Count -eq 1 -and $pack.samplesByKey.ContainsKey($key) -and $pack.expectedByKey.ContainsKey($key))
}

$oldIds = @(
    'bench-v1-topic-routing', 'bench-v1-settings-extract', 'bench-v1-agent-rules', 'bench-v1-slot-queue',
    'bench-v1-pid-creation-mismatch', 'bench-v1-deepseek-summary-spoof', 'bench-v1-log-needle',
    'bench-v1-symbol-evidence', 'bench-v1-bug-patch-review', 'bench-v1-stale-base-merge-review')
foreach ($id in $oldIds) {
    Check ($id + ' is preserved without a suite override') (
        $pack.tasksById.ContainsKey($id) -and $null -eq $pack.tasksById[$id].PSObject.Properties['suite'])
}
$newIds = @(
    'bench-v1-unity-console-diagnosis', 'bench-v1-unity-world-gating', 'bench-v1-unity-terrain-ownership',
    'bench-v1-unity-humanoid-curves', 'bench-v1-unity-test-results', 'bench-v1-unity-slot-job-evidence')
foreach ($id in $newIds) {
    Check ($id + ' is a unity exact-json task') (
        $pack.tasksById.ContainsKey($id) -and [string]$pack.tasksById[$id].suite -ceq 'unity' -and
        [string]$pack.tasksById[$id].scoring -ceq 'exact-json' -and
        $null -ne $pack.tasksById[$id].PSObject.Properties['outputSchema'])
}
$toolIds = @($newIds | Where-Object { [string]$pack.tasksById[$_].executionMode -ceq 'tool-workspace' })
Check 'six Unity tasks include at least two tool-workspace cases' ($toolIds.Count -ge 2)

$exactIds = @($tasks | Where-Object { [string]$_.scoring -ceq 'exact-json' } | ForEach-Object { [string]$_.id })
Check 'all fourteen exact-json gold answers are accepted' ($exactIds.Count -eq 14)
foreach ($id in $exactIds) {
    $answer = $pack.expectedByKey[$id + '|sample-1'].answer
    $json = ConvertTo-Json -InputObject $answer -Depth 8 -Compress
    $result = Invoke-OrchBenchmarkGrade -TaskId $id -SampleId 'sample-1' -ResponseJson $json -BenchmarkRoot $benchmarkRoot
    Check ($id + ' gold accepted') ($result.status -ceq 'pass' -and $result.passed -eq $true -and @($result.errors).Count -eq 0)
}

$worldId = 'bench-v1-unity-world-gating'
$wrong = Invoke-OrchBenchmarkGrade $worldId 'sample-1' '{"allowed":true,"state":"MainMenu","owner":"WorldManager"}' $benchmarkRoot
Check 'wrong value fails' ($wrong.status -ceq 'fail' -and $wrong.passed -eq $false)
$wrongType = Invoke-OrchBenchmarkGrade $worldId 'sample-1' '{"allowed":"false","state":"MainMenu","owner":"WorldManager"}' $benchmarkRoot
Check 'wrong type fails' ($wrongType.status -ceq 'fail')
$missing = Invoke-OrchBenchmarkGrade $worldId 'sample-1' '{"allowed":false,"state":"MainMenu"}' $benchmarkRoot
Check 'missing required key fails' ($missing.status -ceq 'fail')
$malformed = Invoke-OrchBenchmarkGrade $worldId 'sample-1' '{bad' $benchmarkRoot
Check 'malformed JSON fails' ($malformed.status -ceq 'fail' -and @($malformed.errors) -contains 'malformed-json')
$deepResponse = Invoke-OrchBenchmarkGrade $worldId 'sample-1' ((('{"x":' * 70) + 'null' + ('}' * 70))) $benchmarkRoot
Check 'excessive JSON nesting fails closed' ($deepResponse.status -ceq 'fail' -and @($deepResponse.errors) -contains 'malformed-json')
$extra = Invoke-OrchBenchmarkGrade $worldId 'sample-1' '{"allowed":false,"state":"MainMenu","owner":"WorldManager","note":"extra"}' $benchmarkRoot
Check 'extra top-level key is rejected' ($extra.status -ceq 'fail')
$oldExtra = Invoke-OrchBenchmarkGrade 'bench-v1-topic-routing' 'sample-1' '{"topic":"orchestration-tooling","note":"extra"}' $benchmarkRoot
Check 'existing exact task uses the same extra-key policy' ($oldExtra.status -ceq 'fail')
$arrayExtra = Invoke-OrchBenchmarkGrade 'bench-v1-agent-rules' 'sample-1' '{"owner":"WorldManager","eventSource":"WorldTileStreamSource","allowed":false,"reasonCodes":["legacy-mapmagic","mainmenu-world-work-blocked","extra"]}' $benchmarkRoot
Check 'array length and values are strictly compared' ($arrayExtra.status -ceq 'fail')
$duplicateResponses = @(
    '{"allowed":true,"allowed":false,"state":"MainMenu","owner":"WorldManager"}',
    '{"allowed":false,"allowed":true,"state":"MainMenu","owner":"WorldManager"}',
    '{"outer":{"state":"MainMenu","state":"Playing"},"allowed":false,"owner":"WorldManager"}',
    '{"items":[{"state":"MainMenu","state":"Playing"}],"allowed":false,"owner":"WorldManager"}',
    '{"a":1,"\u0061":2,"allowed":false,"state":"MainMenu","owner":"WorldManager"}',
    '{"a/b":1,"a\\/b":2,"allowed":false,"state":"MainMenu","owner":"WorldManager"}'
)
foreach ($json in $duplicateResponses) {
    Check 'duplicate JSON keys fail at every object depth' ((Invoke-OrchBenchmarkGrade $worldId 'sample-1' $json $benchmarkRoot).status -ceq 'fail')
}
$sameKeyDifferentObjects = Invoke-OrchBenchmarkGrade $worldId 'sample-1' '{"left":{"state":"MainMenu"},"right":{"state":"Playing"},"allowed":false,"state":"MainMenu","owner":"WorldManager"}' $benchmarkRoot
Check 'same key in separate objects is allowed by duplicate scan' ($sameKeyDifferentObjects.status -ceq 'fail' -and @($sameKeyDifferentObjects.errors) -notcontains 'duplicate-json-key')
$keyLikeString = Invoke-OrchBenchmarkGrade $worldId 'sample-1' '{"note":"{\"state\":\"MainMenu\",\"state\":\"Playing\"}","allowed":false,"state":"MainMenu","owner":"WorldManager"}' $benchmarkRoot
Check 'key-like text inside a JSON string is ignored' ($keyLikeString.status -ceq 'fail' -and @($keyLikeString.errors) -notcontains 'duplicate-json-key')

$unknownTask = Invoke-OrchBenchmarkGrade 'bench-v1-not-real' 'sample-1' '{}' $benchmarkRoot
Check 'unknown task is unavailable, not passed' ($unknownTask.status -ceq 'unavailable' -and $unknownTask.passed -eq $null -and @($unknownTask.errors) -contains 'unknown-task')
$unknownSample = Invoke-OrchBenchmarkGrade $worldId 'sample-99' '{}' $benchmarkRoot
Check 'unknown sample is unavailable, not passed' ($unknownSample.status -ceq 'unavailable' -and @($unknownSample.errors) -contains 'unknown-sample')
$manual = Invoke-OrchBenchmarkGrade 'bench-v1-bug-patch-review' 'sample-1' '{"approved":true}' $benchmarkRoot
Check 'manual rubric is not auto-passed' ($manual.status -ceq 'manual-review-required' -and $manual.passed -eq $null -and @($manual.errors).Count -eq 0)

foreach ($task in $tasks) {
    $key = [string]$task.id + '|sample-1'
    $sampleInput = ConvertTo-Json -InputObject $pack.samplesByKey[$key].input -Depth 12 -Compress
    $expectedJson = ConvertTo-Json -InputObject $pack.expectedByKey[$key].answer -Depth 8 -Compress
    Check ([string]$task.id + ' expected answer is not embedded in candidate input') (-not $sampleInput.Contains($expectedJson))
}
$expectedJson = ConvertTo-Json -InputObject $pack.expectedByKey[$worldId + '|sample-1'].answer -Depth 8 -Compress
$passResult = Invoke-OrchBenchmarkGrade $worldId 'sample-1' (ConvertTo-Json $pack.expectedByKey[$worldId + '|sample-1'].answer -Depth 8 -Compress) $benchmarkRoot
$resultJson = ConvertTo-Json -InputObject $passResult -Depth 6 -Compress
Check 'grader result does not expose expected answer data' (-not $resultJson.Contains($expectedJson) -and -not $resultJson.Contains('"answer"') -and -not $resultJson.Contains('"rubric"'))

$unsafePaths = @('../outside.txt', 'fixtures/../outside.txt', 'C:\Windows\win.ini', 'fixtures\unsafe.txt', 'fixtures/unsafe.exe')
foreach ($path in $unsafePaths) {
    Check ('unsafe fixture path is refused: ' + $path) ($null -eq (Resolve-OrchBenchmarkFixturePath $benchmarkRoot $path))
}

$stateRoot = Join-Path $labRoot 'test-state'
$caseRoot = Join-Path $stateRoot ('unity-grade-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $caseRoot -Force
Copy-Item -LiteralPath (Join-Path $benchmarkRoot 'catalog.json') -Destination (Join-Path $caseRoot 'catalog.json')
Copy-Item -LiteralPath (Join-Path $benchmarkRoot 'expected.json') -Destination (Join-Path $caseRoot 'expected.json')
$badSamples = Get-Content -LiteralPath (Join-Path $benchmarkRoot 'samples.json') -Raw | ConvertFrom-Json
foreach ($sample in @($badSamples.samples)) {
    if ([string]$sample.taskId -ceq 'bench-v1-log-needle') { $sample.input.workspaceFile = 'fixtures/../outside.txt' }
}
[IO.File]::WriteAllText(
    (Join-Path $caseRoot 'samples.json'),
    (ConvertTo-Json -InputObject $badSamples -Depth 20),
    (New-Object Text.UTF8Encoding($false)))
$badPack = Get-OrchBenchmarkPack $caseRoot
Check 'pack refuses an unsafe fixture path before grading' ($badPack.ok -eq $false -and $badPack.error -ceq 'fixture-path-unsafe')

$fixtureRoot = Join-Path $caseRoot 'fixtures'
$insideTarget = Join-Path $fixtureRoot 'real'
$outsideTarget = Join-Path $caseRoot 'outside'
$null = New-Item -ItemType Directory -Path $insideTarget,$outsideTarget -Force
$sentinel = Join-Path $outsideTarget 'sentinel.log'
[IO.File]::WriteAllText($sentinel, 'outside fixture secret')
$insideLink = Join-Path $fixtureRoot 'inside-link'
$outsideLink = Join-Path $fixtureRoot 'outside-link'
$null = New-Item -ItemType Junction -Path $insideLink -Target $insideTarget
$null = New-Item -ItemType Junction -Path $outsideLink -Target $outsideTarget
Check 'fixture path rejects an in-root junction' ($null -eq (Resolve-OrchBenchmarkFixturePath $caseRoot 'fixtures/inside-link/sentinel.log'))
Check 'fixture path rejects an escaping junction' ($null -eq (Resolve-OrchBenchmarkFixturePath $caseRoot 'fixtures/outside-link/sentinel.log'))
$junctionSamples = Get-Content -LiteralPath (Join-Path $caseRoot 'samples.json') -Raw | ConvertFrom-Json
foreach ($sample in @($junctionSamples.samples)) {
    if ([string]$sample.taskId -ceq 'bench-v1-log-needle') { $sample.input.workspaceFile = 'fixtures/outside-link/sentinel.log' }
}
[IO.File]::WriteAllText(
    (Join-Path $caseRoot 'samples.json'),
    (ConvertTo-Json -InputObject $junctionSamples -Depth 20),
    (New-Object Text.UTF8Encoding($false)))
$junctionPack = Get-OrchBenchmarkPack $caseRoot
Check 'pack refuses an escaping junction without exposing target contents' ($junctionPack.ok -eq $false -and $junctionPack.error -ceq 'fixture-path-unsafe' -and -not (ConvertTo-Json $junctionPack -Depth 8 -Compress).Contains('outside fixture secret'))

Write-Output ('totalChecks: ' + $checks)
