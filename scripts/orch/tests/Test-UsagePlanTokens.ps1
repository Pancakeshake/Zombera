# Test-UsagePlanTokens.ps1 - focused checks for the weekly plan cards, provider token
# totals, Codex daily rows, live redraw hooks and the honest unknown/stale policy.
# Every fixture is under this lab's test-state. Windows PowerShell 5.1 only.
[CmdletBinding()]
param([string] $StateRoot = '', [string] $SourceRoot = '')

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($SourceRoot)) { $SourceRoot = $labRoot }
$SourceRoot = [IO.Path]::GetFullPath($SourceRoot).TrimEnd('\')
if ($SourceRoot -ne $labRoot) { throw "SourceRoot must be this lab: $SourceRoot" }
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside test-state: $full" }
    return $full
}
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('usage-plan-tokens-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = Assert-TestPath $StateRoot
$null = [IO.Directory]::CreateDirectory($StateRoot)
$orchDir = Join-Path $labRoot 'scripts\orch'
$psExe = Join-Path $PSHOME 'powershell.exe'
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
function New-Plan {
    param([hashtable] $Override = @{})
    $plan = [ordered]@{
        provider = 'claude'; windowMinutes = 10080; usedPercent = 11; leftPercent = 89
        available = $true; unknown = $false; reason = ''; asOfUtc = '2026-11-08T05:00:00Z'
        ageSeconds = 60; stale = $false; source = 'claude-plan'; windowSlot = 'Weekly (all models)'
        resetsAt = '2026-11-13T23:02:43Z'; manual = $null; freshness = 'fresh'; resetPassed = $false; expiresUtc = ''
    }
    foreach ($k in $Override.Keys) { $plan[$k] = $Override[$k] }
    return $plan
}
function Get-StatsHtml([string] $Html) {
    return [regex]::Match($Html, '<div class="plan-stats">.*?</div></div>').Value
}
function Get-StateLabel([string] $Html) {
    return [regex]::Match($Html, '<span class="pill plan-state[^"]*">([^<]+)').Groups[1].Value
}
function New-Sum([long] $inTok, [long] $cacheWrite, [long] $cacheRead, [long] $outTok, [long] $thinking, [long] $messages) {
    $total = $inTok + $cacheWrite + $cacheRead + $outTok
    $share = 0.0
    if ($total -gt 0) { $share = [math]::Round(100.0 * $cacheRead / $total, 1) }
    return [ordered]@{ input = $inTok; cacheWrite = $cacheWrite; cacheRead = $cacheRead; output = $outTok; thinking = $thinking; messages = $messages; total = $total; cacheReadShare = $share }
}
function Get-Row([string] $Html, [string] $Provider, [string] $Window) {
    return [regex]::Match($Html, '<tr data-provider="' + $Provider + '" data-window="' + $Window + '">.*?</tr>').Value
}
function Get-RowCells([string] $Row) {
    return @([regex]::Matches($Row, '<td[^>]*>(.*?)</td>') | ForEach-Object { $_.Groups[1].Value })
}

# Load the production page modules once.
foreach ($name in @('OrchUsageCli.ps1', 'OrchUsagePage.ps1', 'OrchUsagePageHtml.ps1', 'OrchUsagePageScript.ps1', 'OrchUsagePageStyle.ps1')) {
    . (Join-Path $orchDir $name)
}

Write-Host 'production provider window: reasoning is carried but never added to total'
$windowDays = @(
    [pscustomobject]@{ date = (Get-Date).ToString('yyyy-MM-dd'); provider = 'claude'; input = 10; cacheWrite = 2; cacheRead = 3; output = 5; thinking = 4; messages = 1; total = 20 },
    [pscustomobject]@{ date = (Get-Date).ToString('yyyy-MM-dd'); provider = 'codex'; input = 100; cacheWrite = 0; cacheRead = 20; output = 30; thinking = 10; messages = 1; total = 150 }
)
$claudeWindow = Get-OrchUsageProviderWindow $windowDays 'claude' (Get-Date).ToString('yyyy-MM-dd')
$codexWindow = Get-OrchUsageProviderWindow $windowDays 'codex' (Get-Date).ToString('yyyy-MM-dd')
Check 'production Claude window carries thinking=4 and total=20 (reasoning not added)' ([long]$claudeWindow.thinking -eq 4 -and [long]$claudeWindow.total -eq 20) ($claudeWindow | ConvertTo-Json -Compress)
Check 'production Codex window carries thinking=10 and total=150 (reasoning not added)' ([long]$codexWindow.thinking -eq 10 -and [long]$codexWindow.total -eq 150) ($codexWindow | ConvertTo-Json -Compress)

Write-Host 'plan cards: known, exact rounding, unknown, invalid, stale, manual and reset passed'
$c100 = Get-OrchUsagePlanCardHtml 'claude' (New-Plan @{ usedPercent = 100; leftPercent = 0 })
Check '100 used / 0 remaining is prominent and the meter is 100' ((Get-StatsHtml $c100).Contains('100%') -and (Get-StatsHtml $c100).Contains('0%') -and $c100.Contains('aria-valuenow="100"') -and $c100.Contains('role="meter"')) (Get-StatsHtml $c100)
$c11 = Get-OrchUsagePlanCardHtml 'claude' (New-Plan)
Check '11 used / 89 remaining is exact' ((Get-StatsHtml $c11).Contains('11%') -and (Get-StatsHtml $c11).Contains('89%') -and $c11.Contains('aria-valuenow="11"')) (Get-StatsHtml $c11)
$cRound = Get-OrchUsagePlanCardHtml 'claude' (New-Plan @{ usedPercent = 33.33; leftPercent = 66.67 })
Check 'two-decimal percentages round exactly' ((Get-StatsHtml $cRound).Contains('33.33%') -and (Get-StatsHtml $cRound).Contains('66.67%') -and $cRound.Contains('aria-valuenow="33.33"')) (Get-StatsHtml $cRound)
$unknown = Get-OrchUsagePlanCardHtml 'codex' (New-Plan @{ provider = 'codex'; available = $false; unknown = $true; usedPercent = $null; leftPercent = $null; reason = 'no weekly window'; freshness = 'unknown' })
Check 'unknown is labelled UNKNOWN with no meter and no fake 0/100' ((Get-StateLabel $unknown) -eq 'UNKNOWN' -and -not $unknown.Contains('role="meter"') -and -not (Get-StatsHtml $unknown).Contains('0%') -and -not (Get-StatsHtml $unknown).Contains('100%')) (Get-StatsHtml $unknown)
$invalid = Get-OrchUsagePlanCardHtml 'claude' (New-Plan @{ available = $true; unknown = $false; usedPercent = 120; leftPercent = -20; reason = 'invalid used_percent; not treated as 0 or 100'; freshness = 'fresh' })
Check 'an out-of-range reading is unknown, never clamped to 100' ((Get-StateLabel $invalid) -eq 'UNKNOWN' -and -not $invalid.Contains('role="meter"') -and -not $invalid.Contains('120%')) $invalid
$inconsistent = Get-OrchUsagePlanCardHtml 'claude' (New-Plan @{ available = $true; unknown = $false; usedPercent = 60; leftPercent = 20; reason = 'inconsistent reading'; freshness = 'fresh' })
Check 'used plus remaining must be 100 or the card is unknown' ((Get-StateLabel $inconsistent) -eq 'UNKNOWN' -and -not $inconsistent.Contains('role="meter"')) $inconsistent
$nonfinite = Get-OrchUsagePlanCardHtml 'claude' (New-Plan @{ available = $true; unknown = $false; usedPercent = [double]::NaN; leftPercent = 50; reason = 'non-finite reading'; freshness = 'fresh' })
Check 'NaN is unknown, never a number on the meter' ((Get-StateLabel $nonfinite) -eq 'UNKNOWN' -and -not $nonfinite.Contains('role="meter"')) $nonfinite
$boolean = Get-OrchUsagePlanCardHtml 'claude' (New-Plan @{ available = $true; unknown = $false; usedPercent = $true; leftPercent = 50; reason = 'boolean reading'; freshness = 'fresh' })
Check 'a boolean is not a percentage' ((Get-StateLabel $boolean) -eq 'UNKNOWN' -and -not $boolean.Contains('role="meter"')) $boolean
$summer = Format-OrchUsagePlanStamp '2026-11-08T05:00:00Z'
$winter = Format-OrchUsagePlanStamp '2026-06-08T05:00:00Z'
$expectedSummer = ([DateTime]::Parse('2026-11-08T05:00:00Z', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)).ToLocalTime().ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
$expectedWinter = ([DateTime]::Parse('2026-06-08T05:00:00Z', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)).ToLocalTime().ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
Check 'as-of and reset stamps are local, not UTC-only' ($summer.StartsWith($expectedSummer) -and $winter.StartsWith($expectedWinter) -and -not $summer.Contains('UTC') -and -not $winter.Contains('UTC')) ($summer + ' / ' + $winter)
Check 'local stamps are DST-correct on the Sydney host' ($summer -ne $winter -and $summer.Contains('AEDT') -and $winter.Contains('AEST')) ($summer + ' / ' + $winter)
$stale = Get-OrchUsagePlanCardHtml 'claude' (New-Plan @{ usedPercent = 42; leftPercent = 58; stale = $true; freshness = 'stale'; reason = 'reset passed; last known reading only'; asOfUtc = '2026-11-08T02:00:00Z'; ageSeconds = 10800 })
Check 'a stale reading is LAST KNOWN, keeps its known meter and says stale' ((Get-StateLabel $stale) -eq 'LAST KNOWN' -and $stale.Contains('role="meter"') -and $stale.Contains('stale') -and $stale.Contains('42%')) $stale
$manual = Get-OrchUsagePlanCardHtml 'claude' (New-Plan @{ usedPercent = 64; leftPercent = 36; manual = [ordered]@{ usedPercent = 64 }; freshness = 'manual'; reason = '' })
Check 'a manual reading is LAST KNOWN and explicitly not a live read' ((Get-StateLabel $manual) -eq 'LAST KNOWN' -and $manual.Contains('Manual reading; last known value, not a live read.')) $manual
$reset = Get-OrchUsagePlanCardHtml 'codex' (New-Plan @{ provider = 'codex'; usedPercent = 7; leftPercent = 93; stale = $true; resetPassed = $true; freshness = 'stale'; resetsAt = '2026-11-07T00:00:00Z' })
Check 'a passed reset is LAST KNOWN and names the passed reset' ((Get-StateLabel $reset) -eq 'LAST KNOWN' -and $reset.Contains('passed') -and $reset.Contains('7%')) $reset
$futurePlan = Get-OrchUsagePlanCardHtml 'claude' (New-Plan @{ usedPercent = 25; leftPercent = 75; asOfUtc = (Get-Date).AddDays(1).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'); stale = $false; freshness = 'fresh' })
Check 'a future as-of is LAST KNOWN, never fresh' ((Get-StateLabel $futurePlan) -eq 'LAST KNOWN' -and $futurePlan.Contains('future as-of') -and -not $futurePlan.Contains('>FRESH<')) $futurePlan
Check 'plan cards use the exact provider logos and matching headings' ($c11.Contains('ico-claude') -and $c11.Contains('aria-label="Claude"') -and $reset.Contains('provider-codex') -and $reset.Contains('aria-label="Codex"') -and $reset.Contains('<h2 id="plan-title-codex">Codex</h2>'))

Write-Host 'token totals: Claude and Codex next to each other, DeepSeek preserved'
$tokens = [ordered]@{
    todayClaude = (New-Sum 1000 50 400 100 50 10); weekClaude = (New-Sum 2000 100 800 200 100 20)
    todayCodex = (New-Sum 500 0 200 80 20 5); weekCodex = (New-Sum 900 0 350 140 40 9)
    todayDeepSeek = (New-Sum 300 10 90 30 0 3); weekDeepSeek = (New-Sum 700 20 210 70 0 7)
}
$view = [ordered]@{ tokens = $tokens; codexUsage = [ordered]@{ available = $true; notice = 'fixture notice' } }
$th = Get-OrchUsagePlanTokenTotalsHtml $view
$codexCells = Get-RowCells (Get-Row $th 'codex' 'Today')
$claudeCells = Get-RowCells (Get-Row $th 'claude' 'Today')
$deepCells = Get-RowCells (Get-Row $th 'deepseek' 'Today')
Check 'six rows: Claude, Codex and DeepSeek for today and last 7 days' (([regex]::Matches($th, '<tr data-provider=')).Count -eq 6 -and $th.Contains('data-window="Last 7 days"'))
Check 'Codex today total/input/cache-read/output/reasoning are columns 1-6' (($codexCells[1..6] -join ',') -eq '780,500,200,not reported,80,20') ($codexCells -join ',')
Check 'Claude reasoning and cache-write are numeric' ($claudeCells[4] -eq '50' -and $claudeCells[6] -eq '50') ($claudeCells -join ',')
Check 'DeepSeek is preserved and its unimplemented reasoning is not reported' ($deepCells[1] -eq '430' -and $deepCells[4] -eq '10' -and $deepCells[6] -eq 'not reported') ($deepCells -join ',')
$zero = [ordered]@{
    todayClaude = (New-Sum 0 0 0 0 0 0); weekClaude = (New-Sum 0 0 0 0 0 0)
    todayCodex = (New-Sum 0 0 0 0 0 0); weekCodex = (New-Sum 0 0 0 0 0 0)
    todayDeepSeek = (New-Sum 0 0 0 0 0 0); weekDeepSeek = (New-Sum 0 0 0 0 0 0)
}
$zeroHtml = Get-OrchUsagePlanTokenTotalsHtml ([ordered]@{ tokens = $zero; codexUsage = [ordered]@{ available = $true } })
$zeroCodex = Get-RowCells (Get-Row $zeroHtml 'codex' 'Today')
Check 'a known Codex zero renders 0, not an unknown dash' ($zeroCodex[1] -eq '0' -and $zeroCodex[4] -eq 'not reported' -and $zeroCodex[6] -eq '0') ($zeroCodex -join ',')
$missingHtml = Get-OrchUsagePlanTokenTotalsHtml ([ordered]@{ tokens = $tokens; codexUsage = [ordered]@{ available = $false; notice = 'Codex usage helper is not installed.' } })
$missingCodex = Get-RowCells (Get-Row $missingHtml 'codex' 'Today')
Check 'unavailable Codex tokens are dashes, not fake zeros' (($missingCodex[1..7] -join ',') -eq '-,-,-,-,-,-,-' -and $missingHtml.Contains('Codex usage unavailable')) ($missingCodex -join ',')
Check 'Claude and DeepSeek stay known when Codex is unavailable' ((Get-RowCells (Get-Row $missingHtml 'claude' 'Today'))[1] -eq '1.6K' -and (Get-RowCells (Get-Row $missingHtml 'deepseek' 'Today'))[1] -eq '430')

Write-Host 'view data: Codex days append, thinking sums, metadata is honest'
$today = (Get-Date).ToString('yyyy-MM-dd')
$weekFrom = (Get-Date).Date.AddDays(-6).ToString('yyyy-MM-dd')
$future = (Get-Date).Date.AddDays(1).ToString('yyyy-MM-dd')
$codexTwoDaysAgo = (Get-Date).Date.AddDays(-2).ToString('yyyy-MM-dd')
$codexYesterday = (Get-Date).Date.AddDays(-1).ToString('yyyy-MM-dd')
function Get-OrchCodexUsage { param([string] $Root) return [pscustomobject]@{ available = $true; asOfUtc = '2026-11-08T05:00:00Z'; collectionAsOfUtc = '2026-11-08T05:01:00Z'; asOfLabel = 'collection'; latestUsageUtc = '2026-11-08T04:55:00Z'; stale = $false; partial = $true; catchingUp = $true; backlogBytes = 8192; pendingFiles = 3; bytesRead = 4096; scope = 'modern unique response IDs'; notice = 'fixture partial'; days = @([pscustomobject]@{ date = $codexTwoDaysAgo; provider = 'codex'; input = 100; cacheWrite = 0; cacheRead = 30; output = 20; thinking = 4; total = 150; messages = 1 }, [pscustomobject]@{ date = $codexYesterday; provider = 'codex'; input = 100; cacheWrite = 0; cacheRead = 50; output = 20; thinking = 5; total = 170; messages = 2 }, [pscustomobject]@{ date = $today; provider = 'codex'; input = 500; cacheWrite = 0; cacheRead = 200; output = 80; thinking = 20; total = 780; messages = 5 }, [pscustomobject]@{ date = $future; provider = 'codex'; input = 900; cacheWrite = 0; cacheRead = 900; output = 900; thinking = 900; total = 2700; messages = 9 }) } }
function Get-OrchWeeklyLeftSummary { param([string] $Root, [DateTime] $NowUtc) return [ordered]@{ claude = (New-Plan); codex = (New-Plan @{ provider = 'codex'; usedPercent = 42; leftPercent = 58; manual = [ordered]@{ usedPercent = 42 }; freshness = 'manual' }) } }
$dataView = [ordered]@{ days = @([ordered]@{ date = $today; provider = 'claude'; input = 1 }); tokens = [ordered]@{ todayClaude = 1; weekClaude = 2 } }
$null = Add-OrchUsagePlanData -View $dataView -Root $StateRoot -Days $dataView.days -Today $today -WeekFrom $weekFrom -Since ''
$todayCodex = $dataView.tokens.todayCodex
Check 'Codex today sums input/cache-read/output/thinking without double counting' ([long]$todayCodex.total -eq 780 -and [long]$todayCodex.input -eq 500 -and [long]$todayCodex.cacheRead -eq 200 -and [long]$todayCodex.output -eq 80 -and [long]$todayCodex.thinking -eq 20) ($todayCodex | ConvertTo-Json -Compress)
Check 'Codex days are appended only through today; a future cached day is excluded' (@($dataView.days).Count -eq 4 -and [string]$dataView.days[1].provider -eq 'codex' -and (@($dataView.days | Where-Object { [string]$_.date -eq $future }).Count -eq 0))
Check 'Since filters Codex chart days only; last seven day totals still include earlier cached days' ([long]$dataView.tokens.weekCodex.total -eq 1100 -and [int]$dataView.codexUsage.coverage.days -eq 3)
$sinceView = [ordered]@{ days = @([ordered]@{ date = $today; provider = 'claude'; input = 1 }); tokens = [ordered]@{} }
$null = Add-OrchUsagePlanData -View $sinceView -Root $StateRoot -Days $sinceView.days -Today $today -WeekFrom $weekFrom -Since $today
Check 'Since=Today keeps one Codex chart day but preserves the full weekly total' (@($sinceView.days | Where-Object { [string]$_.provider -eq 'codex' }).Count -eq 1 -and [long]$sinceView.tokens.weekCodex.total -eq 1100)
Check 'planUsage keeps both provider quota objects' ([double]$dataView.planUsage.claude.usedPercent -eq 11 -and [double]$dataView.planUsage.codex.usedPercent -eq 42)
Check 'codexUsage carries availability, freshness, partial, catch-up and coverage' ([bool]$dataView.codexUsage.available -and -not [bool]$dataView.codexUsage.stale -and [bool]$dataView.codexUsage.partial -and [bool]$dataView.codexUsage.catchingUp -and [int]$dataView.codexUsage.coverage.days -eq 3 -and -not [bool]$dataView.codexUsage.cacheWriteReported)
Check 'codexUsage carries collection, label and latest-usage metadata unchanged' ([string]$dataView.codexUsage.collectionAsOfUtc -eq '2026-11-08T05:01:00Z' -and [string]$dataView.codexUsage.asOfLabel -eq 'collection' -and [string]$dataView.codexUsage.latestUsageUtc -eq '2026-11-08T04:55:00Z' -and [string]$dataView.codexUsage.asOfUtc -eq '2026-11-08T05:00:00Z')
$codexNote = Get-OrchUsageCodexStatusText $dataView.codexUsage
Check 'the Codex note shows partial, catch-up, last usage and collection time' ($codexNote.Contains('partial data') -and $codexNote.Contains('collection catching up') -and $codexNote.Contains('last usage') -and $codexNote.Contains('collection') -and $codexNote.Contains('fixture partial')) $codexNote
Remove-Item Function:\Get-OrchCodexUsage -Force
$fallback = [ordered]@{ days = @(); tokens = [ordered]@{} }
$null = Add-OrchUsagePlanData -View $fallback -Root $StateRoot -Days @() -Today $today -WeekFrom $weekFrom -Since ''
Check 'a missing Codex helper is honestly unavailable with no fake day' ((-not [bool]$fallback.codexUsage.available) -and @($fallback.days).Count -eq 0 -and [string]$fallback.codexUsage.notice -eq 'Codex usage helper is not installed.')

Write-Host 'full page: initial markup, both provider purposes, live payload and bounded charts'
$root = Assert-TestPath (Join-Path $StateRoot 'page')
$runFolder = (Get-Date).ToString('yyyyMMdd') + '-010000-999999'
$null = New-Item -ItemType Directory -Path (Join-Path $root 'claude\A--Zombera-fixture') -Force
$null = New-Item -ItemType Directory -Path (Join-Path $root ('bridge\' + $runFolder)) -Force
$null = New-Item -ItemType Directory -Path (Join-Path $root 'usage') -Force
$now = [DateTime]::UtcNow
$stamp = $now.AddMinutes(-2).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
$line = [ordered]@{ type = 'assistant'; timestamp = $stamp; cwd = 'A:\Zombera'; gitBranch = 'fixture'; message = [ordered]@{ id = 'm1'; model = 'claude-priced'; role = 'assistant'; content = @(); usage = [ordered]@{ input_tokens = 1000; cache_creation_input_tokens = 50; cache_read_input_tokens = 400; output_tokens = 100; output_tokens_details = [ordered]@{ thinking_tokens = 40 } } } }
Write-Text (Join-Path $root 'claude\A--Zombera-fixture\a.jsonl') ((ConvertTo-Json -InputObject $line -Compress -Depth 8) + "`n")
$events = @([ordered]@{ type = 'status'; phase = 'step_end'; turn = 1; step = 1; usage = [ordered]@{ inputTokens = 300; outputTokens = 30; cacheReadTokens = 90; cacheWriteTokens = 10; totalTokens = 430 } })
Write-Text (Join-Path $root ('bridge\' + $runFolder + '\events.ndjson')) ((ConvertTo-Json -InputObject $events -Compress -Depth 8) + "`n")
Write-Text (Join-Path $root ('bridge\' + $runFolder + '\summary.txt')) "elapsed: 1s`nexit: 0`n"
$claudePlan = [ordered]@{ asOfUtc = $now.AddMinutes(-3).ToString('yyyy-MM-ddTHH:mm:ssZ'); windows = @([ordered]@{ label = 'Weekly (all models)'; percentUsed = 11; resetsAt = $now.AddDays(3).ToString('yyyy-MM-ddTHH:mm:ssZ') }) }
Write-Text (Join-Path $root 'usage\claude-plan.json') (ConvertTo-Json -InputObject $claudePlan -Depth 6)
$manual = [ordered]@{ version = 1; readings = @([ordered]@{ provider = 'codex'; windowMinutes = 10080; usedPercent = 42; observedUtc = $now.AddMinutes(-60).ToString('yyyy-MM-ddTHH:mm:ssZ'); resetsAt = $now.AddDays(2).ToString('yyyy-MM-ddTHH:mm:ssZ'); source = 'user.say fixture'; note = 'fixture' }) }
Write-Text (Join-Path $root 'usage\weekly-left-manual.json') (ConvertTo-Json -InputObject $manual -Depth 6)
$env:ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $root 'claude\A--Zombera-fixture')
$env:ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $root 'bridge')
$env:ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $root 'last-job.txt')
$env:ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
$env:ORCH_TEST_CODEX_SESSIONS_ROOT = (Join-Path $root 'codex-empty')
$run = & $psExe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $orchDir 'orch.ps1') usage -Html -StateRoot $root 2>&1
$pagePath = Join-Path $root 'usage\index.html'
$page = ''
if ([IO.File]::Exists($pagePath)) { $page = [IO.File]::ReadAllText($pagePath) }
Check 'usage -Html exits 0 and writes the page' ($LASTEXITCODE -eq 0 -and $page.Length -gt 0) (($run | Out-String).Trim())
$m = [regex]::Match($page, '<script type="application/json" id="usage-data">(.*?)</script>')
$pageData = $null
try { $pageData = ConvertFrom-Json $m.Groups[1].Value } catch { }
Check 'page data carries planUsage and codexUsage' ($null -ne $pageData -and $null -ne $pageData.planUsage.claude -and $null -ne $pageData.codexUsage)
if ($null -ne $pageData) {
    Check 'Claude plan is 11 used / 89 remaining and fresh' ([double]$pageData.planUsage.claude.usedPercent -eq 11 -and [double]$pageData.planUsage.claude.leftPercent -eq 89 -and [string]$pageData.planUsage.claude.freshness -eq 'fresh')
    Check 'Codex manual plan is 42 used / 58 remaining and manual' ([double]$pageData.planUsage.codex.usedPercent -eq 42 -and [double]$pageData.planUsage.codex.leftPercent -eq 58 -and [string]$pageData.planUsage.codex.freshness -eq 'manual')
    Check 'Claude and DeepSeek tokens are preserved and Codex is honestly unavailable' ([long]$pageData.tokens.todayClaude.total -gt 0 -and [long]$pageData.tokens.todayDeepSeek.total -eq 430 -and [long]$pageData.tokens.todayCodex.total -eq 0 -and -not [bool]$pageData.codexUsage.available)
}
Check 'initial markup has both plan cards, the meter pair and the token table' ($page.Contains('id="plan-claude"') -and $page.Contains('id="plan-codex"') -and ([regex]::Matches($page, 'role="meter"')).Count -eq 2 -and $page.Contains('id="usage-tokens"') -and ([regex]::Matches($page, '<tr data-provider=')).Count -eq 6)
Check 'Codex plan is visibly LAST KNOWN in the markup' ([regex]::Match($page, '<article class="card plan-card" id="plan-codex".*?</article>').Value.Contains('LAST KNOWN'))
Check 'all three daily chart hosts exist, including Codex' ($page.Contains('id="chart-claude"') -and $page.Contains('id="chart-codex"') -and $page.Contains('id="chart-deepseek"'))
Check 'charts are bounded by the existing stylesheet' ($script:OrchUsagePageCss.Contains('.usage-chart-card .chart{width:100%;height:200px}'))
Check 'dark, light and exact provider-logo hooks are still present' ($script:OrchUsagePageCss.Contains(':root[data-theme="dark"]') -and $script:OrchUsagePageCss.Contains('@media (prefers-color-scheme:dark)') -and $page.Contains('--provider-codex') -and $page.Contains('ico-claude'))
Check 'page has no external URL and is under 2 MB' (-not $page.Contains('http://') -and -not $page.Contains('https://') -and (Get-Item -LiteralPath $pagePath).Length -lt 2 * 1024 * 1024) ('bytes=' + (Get-Item -LiteralPath $pagePath).Length)
$livePath = Join-Path $root 'usage\live.json'
$live = $null
if ([IO.File]::Exists($livePath)) { $live = ConvertFrom-Json ([IO.File]::ReadAllText($livePath)) }
$liveKeys = @()
if ($null -ne $live -and $null -ne $live.sections) { $liveKeys = @($live.sections.PSObject.Properties.Name) }
Check 'the existing live payload carries planUsage and codexUsage without a new poll' (($liveKeys -contains 'planUsage') -and ($liveKeys -contains 'codexUsage'))

Write-Host 'cli page contract: cached Codex fixture, no real provider read'
$fixtureSource = Assert-TestPath (Join-Path $StateRoot 'codex-source')
$null = New-Item -ItemType Directory -Path $fixtureSource -Force
Copy-Item -LiteralPath (Join-Path $labRoot 'scripts') -Destination (Join-Path $fixtureSource 'scripts') -Recurse -Force
$fixtureModule = @'
function Get-OrchCodexUsage {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'codex-usage.json'
    if (-not [IO.File]::Exists($path)) {
        return [pscustomobject]@{ available = $false; days = @(); asOfUtc = ''; collectionAsOfUtc = ''; asOfLabel = ''; latestUsageUtc = ''; stale = $true; partial = $false; catchingUp = $false; scope = ''; notice = 'No cached Codex usage fixture.' }
    }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop) }
    catch { return [pscustomobject]@{ available = $false; days = @(); asOfUtc = ''; collectionAsOfUtc = ''; asOfLabel = ''; latestUsageUtc = ''; stale = $true; partial = $false; catchingUp = $false; scope = ''; notice = 'Cached Codex fixture could not be read.' } }
}
'@
Write-Text (Join-Path $fixtureSource 'scripts\orch\OrchCodexUsage.ps1') $fixtureModule
$yesterday = (Get-Date).Date.AddDays(-1).ToString('yyyy-MM-dd')
$codexDoc = [ordered]@{
    available = $true; asOfUtc = $now.AddMinutes(-1).ToString('yyyy-MM-ddTHH:mm:ssZ')
    collectionAsOfUtc = $now.AddMinutes(-1).ToString('yyyy-MM-ddTHH:mm:ssZ'); asOfLabel = 'collection'
    latestUsageUtc = $now.AddMinutes(-15).ToString('yyyy-MM-ddTHH:mm:ssZ'); stale = $false
    partial = $true; catchingUp = $true; backlogBytes = 8192; pendingFiles = 3; bytesRead = 4096
    scope = 'modern unique response-ID records'; notice = 'fixture partial cache'
    days = @(
        [ordered]@{ date = $today; provider = 'codex'; input = 500; cacheWrite = 0; cacheRead = 200; output = 80; thinking = 20; total = 780; messages = 5 },
        [ordered]@{ date = $yesterday; provider = 'codex'; input = 100; cacheWrite = 0; cacheRead = 50; output = 20; thinking = 5; total = 170; messages = 2 },
        [ordered]@{ date = $future; provider = 'codex'; input = 999; cacheWrite = 0; cacheRead = 999; output = 999; thinking = 999; total = 2997; messages = 9 }
    )
}
Write-Text (Join-Path $root 'usage\codex-usage.json') (ConvertTo-Json -InputObject $codexDoc -Depth 8)
$previousPreference = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$codexRun = & $psExe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $fixtureSource 'scripts\orch\orch.ps1') usage -Html -StateRoot $root 2>&1
$codexExit = $LASTEXITCODE
$ErrorActionPreference = $previousPreference
$codexPage = ''
if ([IO.File]::Exists($pagePath)) { $codexPage = [IO.File]::ReadAllText($pagePath) }
$codexMatch = [regex]::Match($codexPage, '<script type="application/json" id="usage-data">(.*?)</script>')
$codexData = $null
try { $codexData = ConvertFrom-Json $codexMatch.Groups[1].Value } catch { }
Check 'copied CLI page exits 0 with the cached Codex fixture' ($codexExit -eq 0 -and $null -ne $codexData -and $codexPage.Length -gt 0) (($codexRun | Out-String).Trim())
Check 'the fixture helper reads only the cached usage file, never a rollout folder' ($fixtureModule.Contains("'codex-usage.json'") -and -not $fixtureModule.Contains('sessions'))
if ($null -ne $codexData) {
    Check 'cached Codex metadata is carried through View.codexUsage' ([bool]$codexData.codexUsage.available -and [bool]$codexData.codexUsage.partial -and [bool]$codexData.codexUsage.catchingUp -and [string]$codexData.codexUsage.asOfLabel -eq 'collection' -and [string]$codexData.codexUsage.latestUsageUtc -ne '' -and [string]$codexData.codexUsage.collectionAsOfUtc -ne '')
    Check 'Codex backlog progress is visible with an independent initial revision' ([long]$codexData.codexUsage.backlogBytes -eq 8192 -and [int]$codexData.codexUsage.pendingFiles -eq 3 -and [long]$codexData.codexUsage.bytesRead -eq 4096 -and -not [string]::IsNullOrWhiteSpace([string]$codexData.codexRevision) -and $codexPage.Contains('backlog 8,192 bytes in 3 files') -and $codexPage.Contains('read 4,096 bytes this pass'))
    Check 'cached Codex today totals include reasoning but not in total' ([long]$codexData.tokens.todayCodex.total -eq 780 -and [long]$codexData.tokens.todayCodex.thinking -eq 20 -and [long]$codexData.tokens.weekCodex.total -eq 950 -and [long]$codexData.tokens.weekCodex.thinking -eq 25)
    Check 'a future cached Codex day never enters View.days or today/week' ((@($codexData.days | Where-Object { [string]$_.provider -eq 'codex' -and [string]$_.date -eq $future }).Count -eq 0) -and [long]$codexData.tokens.todayCodex.total -ne 3777)
    Check 'the initial page note shows partial, catch-up, last usage and collection' ($codexPage.Contains('partial data') -and $codexPage.Contains('collection catching up') -and $codexPage.Contains('last usage') -and $codexPage.Contains('collection') -and $codexPage.Contains('fixture partial cache'))
    Check 'the Codex plan remains the manual 42% LAST KNOWN value' ([double]$codexData.planUsage.codex.usedPercent -eq 42 -and [regex]::Match($codexPage, '<article class="card plan-card" id="plan-codex".*?</article>').Value.Contains('LAST KNOWN'))
}

Write-Host 'page script: repeat redraws do not grow nodes and Codex chart table is truthful'
$planJs = Assert-TestPath (Join-Path $StateRoot 'plan.js')
$liveJs = Assert-TestPath (Join-Path $StateRoot 'live.js')
$pageJs = Assert-TestPath (Join-Path $StateRoot 'page.js')
Write-Text $planJs (Get-OrchUsagePlanScript)
Write-Text $liveJs (Get-OrchUsageLiveScript)
Write-Text $pageJs $script:OrchUsagePageJs
$nodeOut = & node (Join-Path $PSScriptRoot 'UsagePlanTokens.fixture.js') $planJs $liveJs $pageJs 2>&1
$nodeExit = $LASTEXITCODE
$nodeText = (@($nodeOut) -join "`n")
$nodeData = $null
try { $nodeData = ConvertFrom-Json $nodeText } catch { }
Check 'node fixture runs the generated plan, live and page scripts' ($nodeExit -eq 0 -and $null -ne $nodeData) $nodeText
if ($null -ne $nodeData) {
    Check 'two repeat redraws keep 2 cards and 6 token rows' ([int]$nodeData.plan.after.planChildren -eq 2 -and [int]$nodeData.plan.after.tokenRows -eq 6)
    Check 'live payload redraw calls token and Codex chart hooks once per update' ([int]$nodeData.plan.after.tokenCalls -eq 3 -and [int]$nodeData.plan.after.codexCalls -eq 2)
    Check 'metadata-only Codex delta refreshes the note/tokens once without plan redraw' ([int]$nodeData.plan.metadataOnly.tokenCalls -eq 1 -and [int]$nodeData.plan.metadataOnly.totalCalls -eq 1 -and [int]$nodeData.plan.metadataOnly.planCalls -eq 0 -and ([string]$nodeData.plan.metadataOnly.codexNote).Contains('fixture now unavailable'))
    Check 'combined plan/token live delta redraws each relevant section once' ([int]$nodeData.plan.combinedUpdate.tokenCalls -eq 1 -and [int]$nodeData.plan.combinedUpdate.totalCalls -eq 1 -and [int]$nodeData.plan.combinedUpdate.planCalls -eq 1)
    Check 'unknown redraw removes the meter and keeps UNKNOWN' ([int]$nodeData.plan.unknown.meters -eq 0 -and [string]$nodeData.plan.unknown.state -eq 'UNKNOWN')
    $badOk = (@($nodeData.plan.invalid | Where-Object { [int]$_.meters -ne 0 -or [string]$_.state -ne 'UNKNOWN' -or (@($_.numbers) -join ',') -ne '-,-' }).Count -eq 0 -and @($nodeData.plan.invalid).Count -eq 4)
    Check 'browser redraw treats every invalid reading as UNKNOWN without a meter' $badOk
    Check 'browser future as-of is LAST KNOWN, never fresh' ([string]$nodeData.plan.future.state -eq 'LAST KNOWN' -and [int]$nodeData.plan.future.meters -eq 1 -and ([string]$nodeData.plan.future.note).Contains('in the future'))
    Check 'browser note shows partial, catch-up, last usage and collection' (([string]$nodeData.plan.first.codexNote).Contains('partial data') -and ([string]$nodeData.plan.first.codexNote).Contains('collection catching up') -and ([string]$nodeData.plan.first.codexNote).Contains('last usage') -and ([string]$nodeData.plan.first.codexNote).Contains('collection'))
    Check 'browser stamps are local and DST-correct' (-not ([string]$nodeData.plan.stamps.summer).Contains('UTC') -and -not ([string]$nodeData.plan.stamps.winter).Contains('UTC') -and [string]$nodeData.plan.stamps.summer -ne [string]$nodeData.plan.stamps.winter) ([string]$nodeData.plan.stamps.summer + ' / ' + [string]$nodeData.plan.stamps.winter)
    Check 'Codex chart table has reasoning and a not-reported cache write' (($nodeData.page.headers -contains 'reasoning') -and [string]$nodeData.page.codexRow[2] -eq 'not reported' -and [string]$nodeData.page.codexRow[5] -eq '20')
    Check 'Codex chart title and accessible label are consistent' ([string]$nodeData.page.title -eq 'Codex tokens per day' -and [string]$nodeData.page.svgLabel -eq 'Codex tokens per day')
}
$planSource = [IO.File]::ReadAllText((Join-Path $orchDir 'OrchUsagePagePlan.ps1'))
Check 'the new plan script adds no fetch, timer or model call' (-not $planSource.Contains('fetch(') -and -not $planSource.Contains('setInterval') -and -not $planSource.Contains('setTimeout'))

Write-Host 'source fingerprints'
foreach ($name in @('OrchUsagePagePlan.ps1', 'OrchUsagePage.ps1', 'OrchUsagePageHtml.ps1', 'OrchUsagePageScript.ps1', 'OrchUsagePageStyle.ps1', 'OrchUsagePageLive.ps1')) {
    $hash = (Get-FileHash -LiteralPath (Join-Path $orchDir $name) -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host ('  source ' + $name + ' sha256=' + $hash)
}
Write-Host ''
Write-Host ("usage plan tokens: {0} passed, {1} failed. Evidence: {2}" -f $script:passes, $script:failures, $StateRoot)
if ($script:failures -gt 0) { exit 1 }
exit 0
