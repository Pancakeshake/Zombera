[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$stateRoot = Join-Path $labRoot 'test-state'
$caseRoot = Join-Path $stateRoot ('benchmarks-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $caseRoot -Force
. (Join-Path $PSScriptRoot '..\OrchUsagePageHtml.ps1')
$unrunResults = Get-OrchUsageBenchmarkResults (Join-Path $caseRoot 'missing-results.json')
$checks = 0
function Check([string] $Name, [bool] $Pass) {
    $script:checks++
    if (-not $Pass) { throw "FAIL: $Name" }
    Write-Output ("ok  " + $Name)
}

$html = Get-OrchUsageBenchmarksHtml '' $unrunResults
$defaultArtifact = Join-Path $labRoot 'artifacts\agent-bridge\benchmark-baseline-v1\results.json'
$defaultHashBefore = if (Test-Path -LiteralPath $defaultArtifact) { (Get-FileHash -LiteralPath $defaultArtifact -Algorithm SHA256).Hash } else { '' }
$defaultResults = Get-OrchUsageBenchmarkResults
$defaultHtml = Get-OrchUsageBenchmarksHtml
if ($defaultHashBefore) {
    if ($defaultResults.available) {
        Check 'valid default snapshot is bound when the local pinned artifact exists' ($defaultHtml.Contains('Bridge time (ms)'))
    } else { Check 'rejected default snapshot remains unavailable' (-not $defaultHtml.Contains('Bridge time (ms)')) }
    $defaultHashAfter = (Get-FileHash -LiteralPath $defaultArtifact -Algorithm SHA256).Hash
    Check 'default read-only render leaves the artifact unchanged' ($defaultHashBefore -ceq $defaultHashAfter)
} else { Check 'absent default snapshot remains unavailable' (-not $defaultResults.available) }
Check 'catalog renders sixteen one-row tasks with four columns and no fabricated metrics' (([regex]::Matches($html, '<tr data-benchmark-id="bench-v1-').Count -eq 16 -and ([regex]::Matches($html, '<span class="benchmark-result-status status-not-run"><span class="unity-check-dot" aria-hidden="true"></span>Not run</span></td>').Count -eq 16) -and ([regex]::Matches($html, 'title="Bridge duration not recorded">—</td>').Count -eq 16) -and ([regex]::Matches($html, 'data-suite="unity"').Count -eq 6) -and ([regex]::Matches($html, 'data-suite="orchestrator"').Count -eq 10) -and ([regex]::Matches($html, 'class="benchmark-summary-item').Count -eq 4) -and -not $html.Contains('benchmark-brief') -and $html.Contains('<th>Task</th><th>Execution mode</th><th>Status</th><th>Duration (ms)</th>') -and $html.Contains('<details class="benchmark-details"><summary><strong class="benchmark-title">') -and $html.Contains('Benchmarks · bench-v1 · 16 tasks') -and $html.Contains('Run results unavailable or out of date') -and $html.Contains('Suite <select') -and $html.Contains('<dt>Type</dt>') -and $html.Contains('<dt>Scoring</dt>') -and $html.Contains('#benchmarks-card tr[data-suite]')))
Check 'catalog omits separate sample and expected data packs' (-not $html.Contains('settingsJson') -and -not $html.Contains('SECRET_SAMPLE_PAYLOAD') -and -not $html.Contains('SECRET_EXPECTED'))
$styleSource = Get-Content (Join-Path $PSScriptRoot '..\OrchUsagePageStyle.ps1') -Raw
$benchmarkCss = Get-Content (Join-Path $PSScriptRoot '..\OrchUsageBenchmarkCss.ps1') -Raw
Check 'benchmark cards load scoped responsive styles with four-group strip and six Unity columns' ($styleSource.Contains("OrchUsageBenchmarkCss.ps1") -and $styleSource.Contains('Get-OrchUsageBenchmarkCss') -and -not $styleSource.Contains('.benchmark-meta{') -and $benchmarkCss.Contains('.benchmark-summary{display:grid;grid-template-columns:repeat(4,minmax(0,1fr))') -and $benchmarkCss.Contains('.benchmarks-table th:nth-child(4){width:16%}') -and $benchmarkCss.Contains('.unity-checks-table th:nth-child(1){width:24%}') -and $benchmarkCss.Contains('.unity-checks-table th:nth-child(3){width:35%}') -and $benchmarkCss.Contains('.unity-checks-table th:nth-child(6){width:8%}') -and $benchmarkCss.Contains('.unity-checks-table{table-layout:fixed;min-width:1080px}') -and $benchmarkCss.Contains('var(--green)') -and $benchmarkCss.Contains('var(--amber)') -and $benchmarkCss.Contains('var(--red)') -and $benchmarkCss.Contains('#benchmarks-card .benchmark-result-status.status-passed') -and $benchmarkCss.Contains('#benchmarks-card .benchmark-result-status.status-manual-failed') -and $benchmarkCss.Contains('--amber:#8a590a') -and $benchmarkCss.Contains(':root[data-theme="light"]') -and $benchmarkCss.Contains('border-right:1px solid var(--bench-divider)') -and $benchmarkCss.Contains('text-transform:none'))

$pageSource = Get-Content (Join-Path $PSScriptRoot '..\OrchUsagePageHtml.ps1') -Raw
$start = $pageSource.IndexOf('id="panel-testing"')
$checksAt = $pageSource.IndexOf('<span>Checks</span>', $start)
$benchAt = $pageSource.IndexOf('Get-OrchUsageBenchmarksHtml', $start)
$unityAt = $pageSource.IndexOf('Get-OrchUsageUnityChecksHtml', $benchAt)
$panelEnd = $pageSource.IndexOf('</div></section>', $unityAt)
Check 'benchmark then Unity evidence cards are inside Testing after Checks' ($start -ge 0 -and $checksAt -gt $start -and $benchAt -gt $checksAt -and $unityAt -gt $benchAt -and $panelEnd -gt $unityAt)

$fixturePath = Join-Path $caseRoot 'catalog.json'
$fixture = [ordered]@{
    version = 'bench-v1'
    tasks = @([ordered]@{ id='bench-v1-xss'; suite='unity'; title='<img src=x>'; type='manual'; scoring='manual-rubric'; executionMode='unity-fixture'; description='<img src=x onerror=alert(1)>'; passCriteria=@('</li><script>alert(1)</script>'); samples=@(@{input='SECRET_SAMPLE_PAYLOAD'}); expected=@(@{answer='SECRET_EXPECTED'}) })
}
[IO.File]::WriteAllText($fixturePath, (ConvertTo-Json -InputObject $fixture -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
$escaped = Get-OrchUsageBenchmarksHtml $fixturePath $unrunResults
Check 'catalog text is HTML escaped' ($escaped.Contains('&lt;img src=x&gt;') -and -not $escaped.Contains('<script>alert(1)</script>'))
Check 'unrecognized result status is never inferred as a pass' ($escaped.Contains('status-not-run') -and $escaped.Contains('Not run</span>') -and -not $escaped.Contains('PASS'))
Check 'sample and expected payload fields are never rendered' (-not $escaped.Contains('SECRET_SAMPLE_PAYLOAD') -and -not $escaped.Contains('SECRET_EXPECTED'))
Check 'Unity suite, visible mode, details and escaped metadata are rendered' ($escaped.Contains('data-suite="unity"') -and $escaped.Contains('unity-fixture') -and $escaped.Contains('<th>Execution mode</th>') -and $escaped.Contains('<dt>Suite</dt>') -and $escaped.Contains('<dt>Type</dt>') -and $escaped.Contains('<dt>Scoring</dt>') -and $escaped.Contains('&lt;img src=x&gt;'))

$many = [ordered]@{ version='bench-v1'; tasks=@() }
for ($i = 0; $i -lt 32; $i++) { $many.tasks += [ordered]@{ id=('bench-v1-task-' + $i); suite='unity'; type='fixture'; scoring='assertion'; executionMode='unity-fixture'; title=('Task ' + $i); description=''; passCriteria=@() } }
[IO.File]::WriteAllText($fixturePath, (ConvertTo-Json -InputObject $many -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
Check 'catalog accepts the bounded 32 task extension' (([regex]::Matches((Get-OrchUsageBenchmarksHtml $fixturePath $unrunResults), '<tr data-benchmark-id="bench-v1-').Count -eq 32))
$many.tasks += [ordered]@{ id='bench-v1-over'; suite='unity'; type='fixture'; scoring='assertion'; executionMode='unity-fixture'; title='overflow'; description=''; passCriteria=@() }
[IO.File]::WriteAllText($fixturePath, (ConvertTo-Json -InputObject $many -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
Check 'catalog over the 32 task limit fails closed' ((Get-OrchUsageBenchmarksHtml $fixturePath $unrunResults).Contains('Catalogue unavailable'))

$unityPath = Join-Path $caseRoot 'usage\unity-checks.json'
$null = New-Item -ItemType Directory -Path (Split-Path $unityPath) -Force
$missingUnity = Get-OrchUsageUnityChecks $caseRoot
$missingUnityHtml = Get-OrchUsageUnityChecksHtml $missingUnity
Check 'missing Unity evidence is explicitly unavailable with balanced card markup' (-not $missingUnity.available -and $missingUnityHtml.Contains('Unity check evidence unavailable.') -and ([regex]::Matches($missingUnityHtml, '<div').Count -eq [regex]::Matches($missingUnityHtml, '</div>').Count))
function Write-UnityEvidence($Records, [string]$Generated=([DateTimeOffset]::UtcNow.ToString('o')), [string]$SlotId='fake-booked-slot') {
    $data = [ordered]@{ version='unity-checks-v2'; generatedUtc=$Generated; projectPath='A:\Zombera'; slotId=$SlotId; checks=@($Records) }
    [IO.File]::WriteAllText($unityPath, (ConvertTo-Json -InputObject $data -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
}
$record = [ordered]@{ id='unity-v1-editor-ready'; status='passed'; durationMs=0; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ ready=$true; idle=$true } }
Write-UnityEvidence @($record) ([DateTimeOffset]::UtcNow.ToString('o')) 'Bearer private-slot-token'
$parsed = Get-OrchUsageUnityChecks $caseRoot
$card = Get-OrchUsageUnityChecksHtml $parsed
Check 'facts render in the six-column compact table with current and best CLI times' ($parsed.available -and $parsed.checks.Count -eq 1 -and $parsed.checks[0].durationMs -eq 0 -and $parsed.checks[0].bestDurationMs -eq 0 -and $parsed.checks[0].bestSampleCount -eq 1 -and $parsed.checks[0].title -eq 'Editor readiness' -and $parsed.checks[0].evidence -eq 'Editor ready=True; idle=True.' -and $card.Contains('<th>Check</th><th>Status</th><th>Evidence</th><th>CLI time (ms)</th><th>Best CLI Time (ms)</th><th>Age</th>') -and $card.Contains('Read-only') -and $card.Contains('class="benchmark-generated"') -and $card.Contains('title="Generated at ') -and $card.Contains(' UTC">') -and $card.Contains('title="Elapsed Unity CLI command duration in milliseconds">0</td>') -and $card.Contains('title="Single observed successful measurement">0</td>') -and $card.Contains('>0 ms</strong>') -and $card.Contains('>1 Passed</span>'))
$null = Add-OrchUsageUnityBestTimes -Root $caseRoot -Checks $parsed.checks
$cacheBeforeRead = [IO.File]::ReadAllText((Get-OrchUsageUnityBestPath $caseRoot))
$null = Get-OrchUsageUnityChecks $caseRoot
Check 'Unity page reads leave the best cache unchanged' ([IO.File]::ReadAllText((Get-OrchUsageUnityBestPath $caseRoot)) -ceq $cacheBeforeRead)
$emptyUnityCard = Get-OrchUsageUnityChecksHtml ([pscustomobject]@{available=$true;checks=@();generatedUtc='';message=''})
Check 'empty Unity table spans all six columns' ($emptyUnityCard.Contains('<td colspan="6" class="empty">'))
Check 'slot identifier is not copied into returned page data' (-not ((ConvertTo-Json -InputObject $parsed -Depth 8 -Compress).Contains('private-slot-token')) -and -not $card.Contains('private-slot-token'))
$bestRoot = Join-Path $caseRoot 'best-history'
$null = New-Item -ItemType Directory -Path $bestRoot -Force
$bestCheck = [pscustomobject]@{id='unity-v1-test-discovery';status='passed';evidence='6013 EditMode tests discovered; 0 executed. Discovery does not imply execution.';durationMs=100;completedUtc=[DateTimeOffset]::UtcNow.AddMinutes(-3).ToString('o')}
$null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($bestCheck)
$bestCheck.durationMs=70; $bestCheck.completedUtc=[DateTimeOffset]::UtcNow.AddMinutes(-2).ToString('o'); $null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($bestCheck)
$bestCheck.durationMs=90; $bestCheck.completedUtc=[DateTimeOffset]::UtcNow.AddMinutes(-1).ToString('o'); $null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($bestCheck)
$null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($bestCheck)
$bestState = Read-OrchUsageUnityBest $bestRoot
Check 'best successful time deduplicates repeated observations and keeps the minimum across fresh cache reads' ($bestState.Count -eq 1 -and [double]($bestState.Values | Select-Object -First 1).bestMs -eq 70 -and [int]($bestState.Values | Select-Object -First 1).samples -eq 2)
$restartScript = Join-Path $bestRoot 'verify-restart.ps1'
$sourcePage = (Join-Path $PSScriptRoot '..\OrchUsagePageHtml.ps1').Replace("'", "''")
$restartRoot = $bestRoot.Replace("'", "''")
[IO.File]::WriteAllText($restartScript, ". '$sourcePage'; (Read-OrchUsageUnityBest -Root '$restartRoot').Values[0].bestMs", (New-Object Text.UTF8Encoding($false)))
$restartResult = & (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $restartScript
Check 'minimum best time survives a fresh PowerShell process' ($LASTEXITCODE -eq 0 -and [string]$restartResult -match '^70(?:\.0+)?$')
$changed = [pscustomobject]@{id='unity-v1-test-discovery';status='passed';evidence='6014 EditMode tests discovered; 0 executed. Discovery does not imply execution.';durationMs=20;completedUtc=[DateTimeOffset]::UtcNow.ToString('o')}
$null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($changed)
Check 'changed evidence context starts a separate best series' ((Read-OrchUsageUnityBest $bestRoot).Count -eq 2)
$reusedBest = [pscustomobject]@{id='unity-v1-test-discovery';status='passed';evidence='6013 EditMode tests discovered; 0 executed. Discovery does not imply execution.';durationMs=0;completedUtc=[DateTimeOffset]::UtcNow.ToString('o')}
$null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($reusedBest) -ReadOnly
$reusedBest.status='failed'; $null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($reusedBest) -ReadOnly
$failedBestCard = Get-OrchUsageUnityChecksHtml ([pscustomobject]@{available=$true;checks=@([pscustomobject]@{title='Discovery';status='failed';evidence='Failed';durationMs=5;completedUtc='';bestDurationMs=70;bestSampleCount=2});generatedUtc='';message=''})
Check 'failed reused records clear cached best and render a dash' ($null -eq $reusedBest.bestDurationMs -and $failedBestCard.Contains('title="No comparable successful measurement">—</td>'))
$reusedBest.status='blocked'; $reusedBest | Add-Member -NotePropertyName bestDurationMs -NotePropertyValue 70 -Force; $reusedBest | Add-Member -NotePropertyName bestSampleCount -NotePropertyValue 2 -Force; $null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($reusedBest) -ReadOnly
Check 'blocked reused records clear cached best' ($null -eq $reusedBest.bestDurationMs)
$reusedBest.status='not-run'; $reusedBest | Add-Member -NotePropertyName bestDurationMs -NotePropertyValue 70 -Force; $reusedBest | Add-Member -NotePropertyName bestSampleCount -NotePropertyValue 2 -Force; $null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($reusedBest) -ReadOnly
Check 'not-run reused records clear cached best without adding history' ($null -eq $reusedBest.bestDurationMs -and (Read-OrchUsageUnityBest $bestRoot).Count -eq 2)
$nullBest = [pscustomobject]@{id='unity-v1-test-discovery';status='passed';evidence='6014 EditMode tests discovered; 0 executed. Discovery does not imply execution.';durationMs=$null;completedUtc=''}
$null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($nullBest) -ReadOnly
Check 'missing current duration keeps the previously known comparable best' ($null -eq $nullBest.durationMs -and $nullBest.bestDurationMs -eq 20)
$badBestPath = Get-OrchUsageUnityBestPath $bestRoot
$badJson = '{"version":"unity-cli-best-v1","entries":[{"key":"' + ('a' * 64) + '","bestMs":"0","latest":"' + ('b' * 64) + '","samples":true}]}'
[IO.File]::WriteAllText($badBestPath, $badJson, (New-Object Text.UTF8Encoding($false)))
$null = Add-OrchUsageUnityBestTimes -Root $bestRoot -Checks @($bestCheck)
Check 'corrupt and wrongly typed best records fail closed without overwriting the file' ((Read-OrchUsageUnityBest $bestRoot).ContainsKey('__invalid') -and [IO.File]::ReadAllText($badBestPath) -ceq $badJson)
$record.durationMs=$null; Write-UnityEvidence @($record)
$nullDurationCard = Get-OrchUsageUnityChecksHtml (Get-OrchUsageUnityChecks $caseRoot)
Check 'missing Unity duration remains a dash with honest history and timing notes' ($nullDurationCard.Contains('title="Not recorded">—</td>') -and $nullDurationCard.Contains('<th>Check</th><th>Status</th><th>Evidence</th><th>CLI time (ms)</th><th>Best CLI Time (ms)</th><th>Age</th>') -and ([regex]::IsMatch($nullDurationCard, '<td title="Completed at [^"]+ UTC">\d+m</td>')) -and $nullDurationCard.Contains('orchestrator startup excluded') -and $nullDurationCard.Contains('test discovery does not imply execution') -and $nullDurationCard.Contains('Comparable run totals not recorded'))
$record.durationMs=[double]1.25; Write-UnityEvidence @($record)
$fractionCard = Get-OrchUsageUnityChecksHtml (Get-OrchUsageUnityChecks $caseRoot)
Check 'fractional validated duration and exact CLI total are displayed' ($fractionCard.Contains('>1.25</td>') -and $fractionCard.Contains('>1.25 ms</strong>') -and $fractionCard.Contains('Elapsed Unity CLI command duration in milliseconds'))
$record.durationMs=$null
$ageNow = Get-OrchUsageBenchmarkAgeInfo ([DateTimeOffset]::UtcNow.AddMinutes(-4).ToString('o'))
$ageMissing = Get-OrchUsageBenchmarkAgeInfo ''
$ageInvalid = Get-OrchUsageBenchmarkAgeInfo 'not-a-date'
$ageFuture = Get-OrchUsageBenchmarkAgeInfo ([DateTimeOffset]::UtcNow.AddMinutes(4).ToString('o'))
Check 'UTC age uses compact elapsed minutes and does not invent age for missing, invalid or future timestamps' ($ageNow.label -match '^\d+m$' -and $ageNow.title -match '^Completed at ' -and $ageMissing.label -eq '—' -and $ageInvalid.label -eq '—' -and $ageFuture.label -eq '—')
$partialSummary = Get-OrchUsageBenchmarkUnitySummaryHtml @(
    [pscustomobject]@{status='passed';durationMs=2.5},
    [pscustomobject]@{status='failed';durationMs=$null},
    [pscustomobject]@{status='blocked';durationMs=90},
    [pscustomobject]@{status='not-run';durationMs=40}
)
Check 'partial total counts only passed/failed recorded durations' ($partialSummary.Contains('2.5 ms') -and $partialSummary.Contains('Partial · 1 of 2 executed durations recorded') -and $partialSummary.Contains('1 Passed') -and $partialSummary.Contains('1 Blocked') -and $partialSummary.Contains('1 Failed') -and $partialSummary.Contains('1 Not run') -and -not $partialSummary.Contains('132.5'))
$unknownSummary = Get-OrchUsageBenchmarkUnitySummaryHtml @([pscustomobject]@{status='passed';durationMs=$null},[pscustomobject]@{status='failed';durationMs=$null})
$blockedSummary = Get-OrchUsageBenchmarkUnitySummaryHtml @([pscustomobject]@{status='blocked';durationMs=90})
$zeroSummary = Get-OrchUsageBenchmarkUnitySummaryHtml @([pscustomobject]@{status='passed';durationMs=0})
Check 'unknown and blocked durations remain dash while a real zero total stays zero' ($unknownSummary.Contains('>—</strong>') -and $unknownSummary.Contains('0 of 2 executed durations recorded') -and $blockedSummary.Contains('>—</strong>') -and $blockedSummary.Contains('No passed/failed checks') -and $zeroSummary.Contains('>0 ms</strong>') -and $zeroSummary.Contains('1 of 1 executed durations recorded'))
$overflowSummary = Get-OrchUsageBenchmarkUnitySummaryHtml @([pscustomobject]@{status='passed';durationMs=[double]::MaxValue},[pscustomobject]@{status='failed';durationMs=[double]::MaxValue})
Check 'overflowing valid durations produce an unavailable total instead of Infinity' ($overflowSummary.Contains('Total unavailable: numeric overflow') -and -not $overflowSummary.Contains('Infinity') -and -not $overflowSummary.Contains('NaN'))
Write-UnityEvidence @($record) '2099-01-01T00:00:00Z'
Check 'future generated timestamps fail closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$record.completedUtc=([DateTimeOffset]::UtcNow.AddMinutes(4).ToString('o')); Write-UnityEvidence @($record)
Check 'near-future completion timestamps fail closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$record.completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); Write-UnityEvidence @($record) ([DateTimeOffset]::UtcNow.AddMinutes(4).ToString('o'))
Check 'near-future generated timestamps fail closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$record.status='unknown'; Write-UnityEvidence @($record)
Check 'unknown statuses fail closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$record.status='PASSED'; Write-UnityEvidence @($record)
Check 'status enum matching is case-sensitive' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$record.status='passed'; $record.id='UNITY-V1-EDITOR-READY'; Write-UnityEvidence @($record)
Check 'check IDs must match the known stable ID exactly' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$record.id='unity-v1-editor-ready'
$record.status='passed'; $record.durationMs=-1; Write-UnityEvidence @($record)
Check 'negative duration fails closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$record.durationMs='123'; Write-UnityEvidence @($record)
Check 'numeric string duration fails closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$record.durationMs=$true; Write-UnityEvidence @($record)
Check 'boolean duration fails closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$record.durationMs=1; Write-UnityEvidence @(@($record) + @($record))
Check 'duplicate check IDs fail closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$poisons = @('\\server\share\private', '/home/user/private', 'password=hunter2', 'token=abc123', 'Bearer secret-token')
$poisonRecord = [ordered]@{ id=$record.id; status=$record.status; durationMs=1; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=$record.facts; title=($poisons -join ' '); evidence=($poisons -join ' ') }
Write-UnityEvidence @($poisonRecord)
$rejectedPoisonView = Get-OrchUsageUnityChecks $caseRoot
$rejectedPoisonJson = ConvertTo-Json -InputObject $rejectedPoisonView -Depth 8 -Compress
$rejectedPoisonHtml = Get-OrchUsageUnityChecksHtml $rejectedPoisonView
$poisonAbsent = $true
foreach ($poison in $poisons) { if ($rejectedPoisonJson.Contains($poison) -or $rejectedPoisonHtml.Contains($poison)) { $poisonAbsent = $false } }
Check 'untrusted title and evidence strings never enter view or HTML' (-not $rejectedPoisonView.available -and $poisonAbsent)
$v1 = [ordered]@{ version='unity-checks-v1'; generatedUtc=([DateTimeOffset]::UtcNow.ToString('o')); projectPath='A:\Zombera'; slotId='fake'; checks=@($record) }
[IO.File]::WriteAllText($unityPath, (ConvertTo-Json -InputObject $v1 -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
Check 'legacy free-form v1 report is unavailable' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$v2Extra = [ordered]@{ version='unity-checks-v2'; generatedUtc=([DateTimeOffset]::UtcNow.ToString('o')); projectPath='A:\Zombera'; slotId='fake'; checks=@($record); extra='secret' }
[IO.File]::WriteAllText($unityPath, (ConvertTo-Json -InputObject $v2Extra -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
Check 'unknown envelope fields fail closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$unknownRecord = [ordered]@{ id=$record.id; status='passed'; durationMs=1; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ ready=$true; idle=$true; extra='ignore' } }
Write-UnityEvidence @($unknownRecord)
Check 'unknown fact fields fail closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$wrongFact = [ordered]@{ ready='true'; idle=$true }; $unknownRecord.facts=$wrongFact
Write-UnityEvidence @($unknownRecord)
Check 'string boolean fact fails closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$badCount = [ordered]@{ id='unity-v1-terrain-read'; status='passed'; durationMs=1; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ activeTerrains='30'; inspectionOnly=$true } }
Write-UnityEvidence @($badCount)
Check 'string numeric fact fails closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$badCount.facts.activeTerrains=1000001
Write-UnityEvidence @($badCount)
Check 'numeric fact over one million fails closed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
$boundedRecords = @(
    [ordered]@{ id='unity-v1-editor-ready'; status='passed'; durationMs=0; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ ready=$true; idle=$true } },
    [ordered]@{ id='unity-v1-compilation'; status='passed'; durationMs=1; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ compilationFailed=$false; compiling=$false } },
    [ordered]@{ id='unity-v1-open-scenes'; status='blocked'; durationMs=$null; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ sceneCount=2; dirtySceneCount=1; worldDirty=$true } },
    [ordered]@{ id='unity-v1-harness-selfcheck'; status='passed'; durationMs=0; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ failures=0 } },
    [ordered]@{ id='unity-v1-health-editmode'; status='blocked'; durationMs=$null; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ discovered=11; executed=0; blockedByDirtyScene=$true } },
    [ordered]@{ id='unity-v1-outbreak-editmode'; status='blocked'; durationMs=$null; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ discovered=17; executed=0; blockedByDirtyScene=$true } },
    [ordered]@{ id='unity-v1-terrain-read'; status='passed'; durationMs=1; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ activeTerrains=30; inspectionOnly=$true } },
    [ordered]@{ id='unity-v1-console-baseline'; status='failed'; durationMs=1; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ consoleErrors=19; consoleWarnings=22; compilationFailed=$false; baselineOnly=$true } },
    [ordered]@{ id='unity-v1-test-discovery'; status='passed'; durationMs=1; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ discovered=6013; executed=0 } },
    [ordered]@{ id='unity-v1-scene-preservation'; status='passed'; durationMs=1; completedUtc=([DateTimeOffset]::UtcNow.ToString('o')); facts=[ordered]@{ unchanged=$true } }
)
Write-UnityEvidence $boundedRecords
$boundedView = Get-OrchUsageUnityChecks $caseRoot
$boundedCard = Get-OrchUsageUnityChecksHtml $boundedView
Check 'typed Unity facts preserve evidence, semantic statuses, summary counts and executed-only total' ($boundedView.available -and $boundedView.checks.Count -eq 10 -and $boundedCard.Contains('11 tests discovered; 0 executed') -and $boundedCard.Contains('6013 EditMode tests discovered; 0 executed') -and $boundedCard.Contains('World dirty=True') -and $boundedCard.Contains('30 active Unity Terrain objects; inspection only=True') -and $boundedCard.Contains('>6 Passed</span>') -and $boundedCard.Contains('>3 Blocked</span>') -and $boundedCard.Contains('>1 Failed</span>') -and $boundedCard.Contains('>5 ms</strong>') -and $boundedCard.Contains('7 of 7 executed durations recorded') -and ([regex]::Matches($boundedCard,'class="unity-check-row status-passed"').Count -eq 6) -and ([regex]::Matches($boundedCard,'class="unity-check-row status-failed"').Count -eq 1) -and ([regex]::Matches($boundedCard,'class="unity-check-row status-blocked"').Count -eq 3))
$badEditMode = $boundedRecords[4].PSObject.Copy(); $badEditMode.status='passed'
Write-UnityEvidence @($boundedRecords[0..3] + @($badEditMode) + $boundedRecords[5..9])
Check 'zero-execution EditMode fixture cannot be reported passed' (-not (Get-OrchUsageUnityChecks $caseRoot).available)
[IO.File]::WriteAllText($unityPath, ('x' * 131073), (New-Object Text.UTF8Encoding($false)))
Check 'oversized evidence file is rejected before unbounded parsing' (-not (Get-OrchUsageUnityChecks $caseRoot).available)

$outsideRoot = Join-Path $stateRoot ('unity-reparse-target-' + [guid]::NewGuid().ToString('N'))
$reparseRoot = Join-Path $stateRoot ('unity-reparse-state-' + [guid]::NewGuid().ToString('N'))
$outsideUsage = Join-Path $outsideRoot 'usage'
$null = New-Item -ItemType Directory -Path $outsideUsage -Force
$null = New-Item -ItemType Directory -Path $reparseRoot -Force
Write-UnityEvidence @($record)
Copy-Item -LiteralPath $unityPath -Destination (Join-Path $outsideUsage 'unity-checks.json')
$null = New-Item -ItemType Junction -Path (Join-Path $reparseRoot 'usage') -Target $outsideUsage
Check 'reparse usage directory is rejected without reading outside state' (-not (Get-OrchUsageUnityChecks $reparseRoot).available)
[IO.File]::WriteAllText($unityPath, '{bad json', (New-Object Text.UTF8Encoding($false)))
Check 'malformed Unity evidence is unavailable' (-not (Get-OrchUsageUnityChecks $caseRoot).available)

[IO.File]::WriteAllText($fixturePath, '{bad json', (New-Object Text.UTF8Encoding($false)))
Check 'malformed catalog fails closed' ((Get-OrchUsageBenchmarksHtml $fixturePath $unrunResults).Contains('Catalogue unavailable'))
Check 'missing catalog fails closed' ((Get-OrchUsageBenchmarksHtml (Join-Path $caseRoot 'missing.json')).Contains('Catalogue unavailable'))

$resultsPath = Join-Path $caseRoot 'results.json'
$catalog = Get-OrchUsageBenchmarkCatalog
$task = $catalog.tasks | Where-Object { $_.scoring -eq 'exact-json' } | Select-Object -First 1
$finalText = 'safe fixture response'
$responseHash = Get-OrchUsageBenchmarkTextSha256 $finalText
$hashFiles = @{
    catalogSha256=(Get-FileHash (Join-Path $labRoot 'scripts\orch\benchmarks\catalog.json') -Algorithm SHA256).Hash.ToLowerInvariant()
    samplesSha256=(Get-FileHash (Join-Path $labRoot 'scripts\orch\benchmarks\samples.json') -Algorithm SHA256).Hash.ToLowerInvariant()
    expectedSha256=(Get-FileHash (Join-Path $labRoot 'scripts\orch\benchmarks\expected.json') -Algorithm SHA256).Hash.ToLowerInvariant()
    graderSha256=(Get-FileHash (Join-Path $labRoot 'scripts\orch\OrchBenchmarkGrade.ps1') -Algorithm SHA256).Hash.ToLowerInvariant()
}
function New-BenchmarkResultFixture([string] $TaskId, [string] $SampleId, [string] $Status='pass') {
    $taskRow = $catalog.tasks | Where-Object { $_.id -ceq $TaskId } | Select-Object -First 1
    $gradeStatus = if ($Status -eq 'pass') {'pass'} elseif ($Status -eq 'fail') {'fail'} else {'manual-review-required'}
    $passed = if ($Status -eq 'pass') {$true} elseif ($Status -eq 'fail') {$false} else {$null}
    $gradeErrors = @(); if ($Status -eq 'fail') { $gradeErrors = @('fixture failure') }
    return [ordered]@{
        taskId=$TaskId; sampleId=$SampleId; status=$Status; bridgeDurationMs=[double]0; wallDurationMs=$null
        usage=[ordered]@{}; costUsd=$null; final=$finalText; responseSha256=$responseHash
        runDir='PRIVATE_RUN_DIR_SENTINEL'; briefSha256=('b' * 64)
        grade=[ordered]@{ status=$gradeStatus; passed=$passed; taskId=$TaskId; sampleId=$SampleId; scoring=$taskRow.scoring; errors=$gradeErrors }
    }
}
$fixtureEnvelope = [ordered]@{
    version='bench-v1'; generatedUtc=([DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')); sourceBaseline=('a' * 40); catalogSourceBaseline=[string]$catalog.sourceBaseline
    catalogSha256=$hashFiles.catalogSha256; samplesSha256=$hashFiles.samplesSha256; expectedSha256=$hashFiles.expectedSha256; graderSha256=$hashFiles.graderSha256; bridgeSha256=('c' * 64)
    model=[ordered]@{ name='fixture-model'; provider='fixture-provider'; parameters='PRIVATE_PARAMETERS_SENTINEL'; permissionMode='read-only'; profile='fixture' }
    consentSeq=1; runsPerSample=1; results=@((New-BenchmarkResultFixture ([string]$task.id) ([string]$task.sampleIds[0]))); completed=$true
}
function Write-BenchmarkFixture($Envelope) {
    [IO.File]::WriteAllText($resultsPath, (ConvertTo-Json -InputObject $Envelope -Depth 12 -Compress), (New-Object Text.UTF8Encoding($false)))
}
Write-BenchmarkFixture $fixtureEnvelope
$projected = Get-OrchUsageBenchmarkResults $resultsPath
$renderedFixture = Get-OrchUsageBenchmarksHtml '' $projected
Check 'pinned result fixture binds known task and preserves numeric zero' ($projected.available -and $projected.rows[0].status -eq 'passed' -and $projected.rows[0].bridgeDurationMs -eq 0 -and $renderedFixture.Contains('Bridge time (ms)') -and $renderedFixture.Contains('>0</td>') -and $renderedFixture.Contains('for all catalog tasks'))
$privateView = ConvertTo-Json -InputObject $projected -Depth 8 -Compress
Check 'projection and rendered card exclude final text, run paths and model parameters' (-not $privateView.Contains('PRIVATE_') -and -not $renderedFixture.Contains('PRIVATE_') -and -not $renderedFixture.Contains($finalText))
$badVersion = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $badVersion.version=@('bench-v1'); Write-BenchmarkFixture $badVersion
Check 'array-valued version is rejected' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
$badRuns = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $badRuns.runsPerSample=2; Write-BenchmarkFixture $badRuns
Check 'multiple runs per sample are rejected instead of silently choosing one' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
$badIdentity = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $badIdentity.results[0].taskId=$task.id.ToUpperInvariant(); Write-BenchmarkFixture $badIdentity
Check 'case-changed task identity is rejected' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
$badGrade = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $badGrade.results[0].grade.status=@('pass'); Write-BenchmarkFixture $badGrade
Check 'array-valued grade status is rejected' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
$badDuplicate = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $badDuplicate.results=@($badDuplicate.results[0],$badDuplicate.results[0]); Write-BenchmarkFixture $badDuplicate
Check 'duplicate task results are rejected' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
$manualTask = $catalog.tasks | Where-Object { $_.scoring -eq 'manual-rubric' } | Select-Object -First 1
$badManual = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $badManual.results=@((New-BenchmarkResultFixture ([string]$manualTask.id) ([string]$manualTask.sampleIds[0]) 'pass')); Write-BenchmarkFixture $badManual
Check 'manual rubric task cannot accept automatic pass result' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
$needsReview = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $manualRecord=New-BenchmarkResultFixture ([string]$manualTask.id) ([string]$manualTask.sampleIds[0]) 'manual-review-required'; $manualRecord.manualReview=[ordered]@{status='pass';reviewer='fixture reviewer';reviewedUtc=[DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ');responseSha256=('d' * 64);criteria=@()}; $needsReview.results=@($manualRecord); Write-BenchmarkFixture $needsReview
$manualProjection=Get-OrchUsageBenchmarkResults $resultsPath
Check 'manual review with mismatched response hash remains needs review' ($manualProjection.available -and ($manualProjection.rows | Where-Object taskId -eq $manualTask.id).status -eq 'needs-review')
$badDuration = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $badDuration.results[0].bridgeDurationMs='0'; Write-BenchmarkFixture $badDuration
Check 'numeric string duration is rejected' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
$futureResults = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $futureResults.generatedUtc='2099-01-01T00:00:00Z'; Write-BenchmarkFixture $futureResults
Check 'future snapshot timestamp is unavailable' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
[IO.File]::WriteAllText($resultsPath, ('x' * 1048577), (New-Object Text.UTF8Encoding($false)))
Check 'result reader rejects files above the one-megabyte streaming bound' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
$badPin = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $badPin.samplesSha256=('e' * 64); Write-BenchmarkFixture $badPin
Check 'changed source pin makes the entire results view unavailable' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
Check 'explicit result paths outside the derived repository root are rejected' (-not (Get-OrchUsageBenchmarkResults 'A:\Zombera\artifacts\agent-bridge\benchmark-baseline-v1\results.json').available)
$badSample = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $badSample.results[0].sampleId='sample-unknown'; $badSample.results[0].grade.sampleId='sample-unknown'; Write-BenchmarkFixture $badSample
Check 'unknown sample identity is rejected' (-not (Get-OrchUsageBenchmarkResults $resultsPath).available)
$missingBridge = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $missingBridge.results[0].bridgeDurationMs=$null; $missingBridge.results[0].wallDurationMs=999; Write-BenchmarkFixture $missingBridge
$missingBridgeView=Get-OrchUsageBenchmarkResults $resultsPath
$missingBridgeHtml=Get-OrchUsageBenchmarksHtml '' $missingBridgeView
Check 'missing bridge time remains a dash without falling back to wall duration' ($missingBridgeView.available -and $missingBridgeHtml.Contains('title="Bridge duration not recorded">—</td>') -and -not $missingBridgeHtml.Contains('>999</td>'))
$failedFixture = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $failedFixture.results=@((New-BenchmarkResultFixture ([string]$task.id) ([string]$task.sampleIds[0]) 'fail')); Write-BenchmarkFixture $failedFixture
$failedView=Get-OrchUsageBenchmarkResults $resultsPath
Check 'automatic failure remains distinctly labeled' ($failedView.available -and $failedView.rows[0].status -eq 'failed' -and (Get-OrchUsageBenchmarksHtml '' $failedView).Contains('status-failed'))
$manualPass = ConvertFrom-Json (ConvertTo-Json -InputObject $fixtureEnvelope -Depth 12 -Compress); $passRecord=New-BenchmarkResultFixture ([string]$manualTask.id) ([string]$manualTask.sampleIds[0]) 'manual-review-required'; $passCriteria=@(); foreach($criterion in @($manualTask.passCriteria)){$passCriteria+=,[ordered]@{criterion=[string]$criterion;passed=$true;evidence='fixture evidence'}}; $passRecord.manualReview=[ordered]@{status='pass';reviewer='fixture reviewer';reviewedUtc=[DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ');responseSha256=$responseHash;criteria=$passCriteria}; $manualPass.results=@($passRecord); Write-BenchmarkFixture $manualPass
$manualPassView=Get-OrchUsageBenchmarkResults $resultsPath
Check 'valid hash-bound manual review displays manual pass distinctly' ($manualPassView.available -and ($manualPassView.rows | Where-Object taskId -ceq $manualTask.id).status -eq 'manual-passed' -and (Get-OrchUsageBenchmarksHtml '' $manualPassView).Contains('status-manual-passed'))
$badReview = ConvertFrom-Json (ConvertTo-Json -InputObject $manualPass -Depth 12 -Compress); $badReview.results[0].manualReview.status='fail'; Write-BenchmarkFixture $badReview
$manualFailView=Get-OrchUsageBenchmarkResults $resultsPath
Check 'manual fail requires a failed criterion' ($manualFailView.available -and ($manualFailView.rows | Where-Object taskId -ceq $manualTask.id).status -eq 'needs-review')
$manualFail = ConvertFrom-Json (ConvertTo-Json -InputObject $manualPass -Depth 12 -Compress); $manualFail.results[0].manualReview.status='fail'; $manualFail.results[0].manualReview.criteria[0].passed=$false; $manualFail.results[0].manualReview.criteria[0].evidence='fixture criterion failed'; Write-BenchmarkFixture $manualFail
$manualFailValid=Get-OrchUsageBenchmarkResults $resultsPath
$manualFailHtml=Get-OrchUsageBenchmarksHtml '' $manualFailValid
Check 'valid hash-bound manual failure displays manual fail distinctly' ($manualFailValid.available -and ($manualFailValid.rows | Where-Object taskId -ceq $manualTask.id).status -eq 'manual-failed' -and $manualFailHtml.Contains('status-manual-failed'))
Write-Output ("totalChecks: " + $checks)
