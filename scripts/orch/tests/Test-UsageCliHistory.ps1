# Test-UsageCliHistory.ps1 - bounded retained CLI history and safe aggregates.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$lab = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = Join-Path $lab 'test-state'
$root = Join-Path $testBase ('cli-history-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root -Force
$usage = Join-Path $root 'usage'
$null = New-Item -ItemType Directory -Path $usage -Force
$file = Join-Path $usage 'cli.json'
$script:passes=0; $script:failures=0
function Check([string] $Name, [bool] $Ok, [string] $Detail='') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name $Detail" }
}
function Write-HistoryJson([string] $Path, $Value) {
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Value -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
}
. (Join-Path $lab 'scripts\orch\OrchUsageCli.ps1')
. (Join-Path $lab 'scripts\orch\OrchUsageCliHistory.ps1')
$rows = @(
    [ordered]@{ source='orch'; sourceId='run-a'; file='private-a'; tool='git'; command='git diff -- sk-abcdef1234567890 C:\Users\secret\game.cs'; startUtc='2026-11-07T10:00:00Z'; durationMs=100; exit=0; timed=$true; seenUtc='2026-11-07T10:00:01Z' },
    [ordered]@{ source='orch'; sourceId='run-b'; file='private-b'; tool='unity'; command='command eval "return private text"'; startUtc='2026-11-07T11:00:00Z'; durationMs=$null; exit=$null; timed=$false; seenUtc='2026-11-07T11:00:02Z' },
    [ordered]@{ source='deepseek'; sourceId='run-c'; file='private-c'; tool='git'; command='git diff -- C:\private\second.cs'; startUtc='2026-11-07T12:00:00Z'; durationMs=200; exit=1; timed=$true; seenUtc='2026-11-07T12:00:03Z' },
    [ordered]@{ source='deepseek'; sourceId='run-d'; file='private-d'; tool='powershell'; command='powershell -File C:\private\secret.ps1'; startUtc=''; durationMs=$null; exit=$null; timed=$false; seenUtc='2026-11-07T12:30:00Z' },
    [ordered]@{ source='orch'; tool='git' }
)
Write-HistoryJson $file ([ordered]@{ version=1; records=$rows })
$first = Get-OrchCliHistory -Root $root -Offset 0 -Limit 2
$second = Get-OrchCliHistory -Root $root -Offset 2 -Limit 2
Check 'pages are bounded, ordered and expose a continuation offset' ($first.ok -and $first.rows.Count -eq 2 -and $first.total -eq 4 -and $first.nextOffset -eq 2 -and $second.rows.Count -eq 2 -and $null -eq $second.nextOffset) ''
Check 'stable IDs do not repeat across pages' (@($first.rows.id + $second.rows.id | Select-Object -Unique).Count -eq 4) ''
$untimed = @($first.rows + $second.rows | Where-Object { $_.tool -eq 'unity' })[0]
Check 'untimed and missing-exit record stays explicit; end time is not guessed' ($null -ne $untimed -and -not $untimed.timed -and $untimed.status -eq 'finished' -and $null -eq $untimed.durationMs -and $untimed.endUtc -eq '') ''
$git = Get-OrchCliHistory -Root $root -Tool 'git' -Query 'diff' -Limit 5
Check 'tool and query filters select the same two git entries' ($git.total -eq 2 -and @($git.rows | Where-Object { $_.tool -ne 'git' }).Count -eq 0) ''
Check 'frequent list aggregates only safe command names' (@($git.frequent | Where-Object { $_.tool -eq 'git' -and $_.command -eq 'git diff' -and $_.count -eq 2 }).Count -eq 1) ''
$serialized = ConvertTo-Json -InputObject $first -Depth 8 -Compress
$collisionBase = [ordered]@{ source='orch'; sourceId='same-run'; file='same-file'; tool='git'; startUtc='2026-11-07T13:00:00Z'; durationMs=90; timed=$true; exit=0; seenUtc='2026-11-07T13:00:01Z' }
$collisionA = [ordered]@{}; foreach ($key in $collisionBase.Keys) { $collisionA[$key] = $collisionBase[$key] }; $collisionA.command = 'git diff -- A.cs'
$collisionB = [ordered]@{}; foreach ($key in $collisionBase.Keys) { $collisionB[$key] = $collisionBase[$key] }; $collisionB.command = 'git diff -- B.cs'
$untimedNumeric = [ordered]@{ source='orch'; sourceId='untimed'; file='untimed-file'; tool='node'; command='node --version'; startUtc='2026-11-07T13:01:00Z'; durationMs=75; timed=$false; exit=0; seenUtc='2026-11-07T13:01:01Z' }
Write-HistoryJson $file ([ordered]@{ version=1; records=@($collisionA,$collisionB,$collisionA,$untimedNumeric) })
$collisions = Get-OrchCliHistory -Root $root -Limit 10
$gitCollisions = @($collisions.rows | Where-Object tool -eq 'git')
$gitFrequency = @($collisions.frequent | Where-Object { $_.tool -eq 'git' -and $_.command -eq 'git diff' })
Check 'distinct raw commands with identical projected labels and timestamps remain separate while exact duplicates collapse' ($gitCollisions.Count -eq 2 -and @($gitCollisions.id | Select-Object -Unique).Count -eq 2 -and $gitFrequency.Count -eq 1 -and $gitFrequency[0].count -eq 2 -and $collisions.notice.Contains('Collapsed 1 exact duplicate') -and -not $collisions.notice.Contains('Skipped 1 malformed')) ''
$untimedRow = @($collisions.rows | Where-Object tool -eq 'node')[0]
Check 'numeric duration is ignored unless producer marked the record literally timed' ($null -ne $untimedRow -and -not $untimedRow.timed -and $null -eq $untimedRow.durationMs -and $untimedRow.endUtc -eq '') ''
Check 'history output omits raw arguments, paths, file IDs and secrets' (-not $serialized.Contains('abcdef1234567890') -and -not $serialized.Contains('C:\Users\secret') -and -not $serialized.Contains('private-a') -and -not $serialized.Contains('return private text')) ''
$bulk = New-Object 'System.Collections.Generic.List[object]'
for ($i = 0; $i -lt 120; $i++) {
    $stamp = ([DateTime]::Parse('2026-11-01T00:00:00Z')).AddMinutes($i).ToString('o')
    $bulk.Add([ordered]@{ source='orch'; sourceId=('bulk-' + $i); file=('bulk-' + $i); tool='node'; command='node --version'; startUtc=$stamp; durationMs=10; exit=0; timed=$true; seenUtc=$stamp })
}
Write-HistoryJson $file ([ordered]@{ version=1; records=$bulk.ToArray() })
$bounded = Get-OrchCliHistory -Root $root -Limit 900
Check 'requested page limit is capped to one hundred' ($bounded.rows.Count -eq 100 -and $bounded.total -eq 120 -and $bounded.nextOffset -eq 100) ''
$badOffset = Get-OrchCliHistory -Root $root -Offset -1
Check 'negative offsets fail without reading records' (-not $badOffset.ok) ''
Write-HistoryJson $file ([ordered]@{ version=1; records=@([ordered]@{ source='orch'; tool='git' }) })
$invalid = Get-OrchCliHistory -Root $root
Check 'malformed individual rows are skipped with a notice' ($invalid.ok -and $invalid.total -eq 0 -and $invalid.notice.Contains('Skipped 1')) $invalid.notice
foreach ($badEnvelope in @(
    [ordered]@{ version=1; records=$null },
    [ordered]@{ version=1; records='not-an-array' },
    [ordered]@{ version=2; records=@() },
    [ordered]@{ records=@() }
)) {
    Write-HistoryJson $file $badEnvelope
    $badStore = Get-OrchCliHistory -Root $root
    Check 'null/scalar records or unsupported store version are refused' (-not $badStore.ok -and $badStore.rows.Count -eq 0) $badStore.notice
}
Write-HistoryJson $file ([ordered]@{ version=1; records=@() })
$emptyStore = Get-OrchCliHistory -Root $root
Check 'version 1 empty record array is a valid empty store' ($emptyStore.ok -and $emptyStore.total -eq 0) $emptyStore.notice
[IO.File]::WriteAllText($file, '{bad json', (New-Object Text.UTF8Encoding($false)))
$malformed = Get-OrchCliHistory -Root $root
Check 'malformed store JSON returns bounded empty failure' (-not $malformed.ok -and $malformed.rows.Count -eq 0) $malformed.notice
[IO.File]::Delete($file)
$missing = Get-OrchCliHistory -Root $root
Check 'missing store returns honest empty history' ($missing.ok -and $missing.total -eq 0 -and $missing.notice.Contains('No retained')) $missing.notice
$link = Join-Path $testBase ('cli-history-link-' + [guid]::NewGuid().ToString('N'))
$null = cmd.exe /c ('mklink /J "' + $link + '" "' + $root + '"') 2>&1
if ($LASTEXITCODE -ne 0) { throw 'fixture could not create the history reparse junction' }
Check 'reparse state roots are refused' (-not (Test-OrchCliHistorySafePath -Root $link -Path (Join-Path $link 'usage\cli.json'))) ''
Write-Host "CLI history: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
