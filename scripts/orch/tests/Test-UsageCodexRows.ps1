[CmdletBinding()] param()
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1'); Assert-OrchLabSuite $PSScriptRoot
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$state=Join-Path $root ('test-state\usage-codex-'+[guid]::NewGuid().ToString('N'));$null=New-Item -ItemType Directory -Path $state -Force
. (Join-Path $root 'scripts\orch\OrchUsageProcessRow.ps1')
. (Join-Path $root 'scripts\orch\OrchUsageCodexRows.ps1')
. (Join-Path $root 'scripts\orch\OrchUsageRunningTab.ps1')
. (Join-Path $root 'scripts\orch\OrchUsageRunningLive.ps1')
. (Join-Path $root 'scripts\orch\OrchUsageCliPage.ps1')
. (Join-Path $root 'scripts\orch\OrchUsagePageChatLogo.ps1')
function Format-OrchUsageAge($Seconds) { return ([int]$Seconds).ToString()+'s' }
function Format-OrchUsageClock($Seconds) { return '00:00' }
function ConvertTo-OrchUsageHtmlText($Value) { return ([string]$Value).Replace('&','&amp;').Replace('<','&lt;').Replace('>','&gt;').Replace('"','&quot;') }
function Check([string]$Name,[bool]$Ok) { if(-not $Ok){throw "FAIL: $Name"};Write-Host "ok $Name" }
$now=[DateTime]::Parse('2026-11-08T01:00:00Z').ToUniversalTime();$recent=$now.AddMinutes(-2).ToString('yyyy-MM-ddTHH:mm:ssZ')
$fixture=@(
 [pscustomobject]@{carrier='codex';state='working';sessionId='work-1';title='UI chat';lastActivityUtc=$recent;isArchived=$false;status='Completed first phase; now fixing Running';spawnedFromTitle='Parent';branch='main';cwd='A:\Zombera'},
 [pscustomobject]@{carrier='codex';state='working';sessionId='stale';title='Stale';lastActivityUtc=$now.AddMinutes(-11).ToString('o');isArchived=$false},
 [pscustomobject]@{carrier='codex';state='working';sessionId='future';title='Future';lastActivityUtc=$now.AddSeconds(1).ToString('o');isArchived=$false},
 [pscustomobject]@{carrier='codex';state='working';sessionId='missing';title='Missing';lastActivityUtc='';isArchived=$false},
 [pscustomobject]@{carrier='codex';state='idle';sessionId='complete';title='Completed';lastActivityUtc=$recent;isArchived=$false;status='completed'},
 [pscustomobject]@{carrier='codex';state='idle';sessionId='abort';title='Aborted';lastActivityUtc=$recent;isArchived=$false;status='aborted'},
 [pscustomobject]@{carrier='codex';state='working';sessionId='archived';title='Archived';lastActivityUtc=$recent;isArchived=$true},
 [pscustomobject]@{carrier='deepseek';state='working';sessionId='ds';title='DeepSeek';lastActivityUtc=$recent;isArchived=$false}
)
$codex=@(Get-OrchUsageCodexRows -Rows $fixture -NowUtc $now)
Check 'only fresh unarchived raw working Codex row projects' ($codex.Count -eq 1)
$c=$codex[0]
Check 'activity stays unverified with no synthetic start timer' ($c.status -eq 'Working (activity)' -and $c.running -and -not $c.verifiedRunning -and $c.sourceState -eq 'working' -and $null -eq $c.startEpochMs -and $null -eq $c.elapsedSeconds)
Check 'prose does not override lifecycle; title, parent and path survive' ($c.title -eq 'UI chat' -and $c.icons -contains 'codex' -and $c.note.Contains('last log activity') -and $c.sub.Contains('parent Parent') -and $c.branch -eq 'main' -and $c.path -eq 'A:\Zombera' -and $c.folder -eq '')
$ds=New-OrchUsageProcessRow 'DeepSeek run' '' '' 'ds' 'deepseek' 'Running' $true $null $null '' '' '' '' '' '' @('deepseek')
$old=New-OrchUsageProcessRow 'old finished' '' '' 'work-1' 'codex' 'Completed' $false $null $null '' '' '' '' '' '' @('codex')
$history=New-OrchUsageProcessRow 'history' '' '' 'history' 'cli' 'Completed' $false $null $null '' '' '' '' '' '' @()
$merged=@(Merge-OrchUsageCodexRows -Processes @($ds,$old,$history) -CodexRows $codex)
Check 'merge keeps DeepSeek and active-first order, replacing ended duplicate' ($merged.Count -eq 3 -and $merged[0].kind -eq 'deepseek' -and $merged[1].status -eq 'Working (activity)' -and $merged[2].title -eq 'history')
$duplicate=New-OrchUsageProcessRow 'active existing' '' 'metadata' 'work-1' 'codex' 'Running' $true 1700000000000 8 '' '' '' '' '' '' @('codex')
$kept=@(Merge-OrchUsageCodexRows -Processes @($ds,$duplicate,$history) -CodexRows $codex)
Check 'same-id active process metadata is kept once' ($kept.Count -eq 3 -and $kept[1].title -eq 'active existing' -and $kept[1].sub -eq 'metadata')
$tab=Get-OrchUsageRunningTab $merged
Check 'Running count and rendered activity status agree' ($tab.Count -eq 2 -and ([regex]::Matches($tab.Html,'class="prow running-row"')).Count -eq 2 -and $tab.Html.Contains('Working (activity)'))
Check 'unknown activity timer starts blank' ($tab.Html.Contains('<span class="epoch"></span>'))
$zero=New-OrchUsageProcessRow 'zero timer' '' '' 'zero' 'cli' 'Running' $true $null 0 '' '' '' '' '' '' @()
$zeroTab=Get-OrchUsageRunningTab @($zero)
Check 'known zero timer remains visible' ($zeroTab.Html.Contains('<span class="epoch">00:00</span>'))
$liveJs=Join-Path $state 'running-live.js';[IO.File]::WriteAllText($liveJs,(Get-OrchUsageRunningLiveScript),(New-Object Text.UTF8Encoding($false)))
$iconHtml=Get-OrchUsageIconSpans @('codex');$providerCss=Get-OrchUsageChatProviderCss
Check 'Codex mark uses shared span and provider theme token' ($iconHtml.Contains('class="ico ico-codex"') -and $providerCss.Contains('--provider-codex:') -and (Get-OrchUsageRunningCss).Contains('.ico-codex{background-image:var(--provider-codex)}'))
. (Join-Path $root 'scripts\orch\OrchUsagePageScript.ps1')
$fullLiveJs=Join-Path $state 'full-live.js';$pageJs=Join-Path $state 'page.js'
[IO.File]::WriteAllText($fullLiveJs,(Get-OrchUsageLiveScript),(New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($pageJs,$script:OrchUsagePageJs,(New-Object Text.UTF8Encoding($false)))
$out=@(& node (Join-Path $PSScriptRoot 'Test-UsageRunningLive.js') $liveJs $fullLiveJs $pageJs 2>&1);if($LASTEXITCODE -ne 0){throw ($out -join [Environment]::NewLine)};$out
Write-Output ('Evidence: '+$state)
