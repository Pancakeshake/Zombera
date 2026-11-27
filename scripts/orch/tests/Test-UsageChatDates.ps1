[CmdletBinding()] param()
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1');Assert-OrchLabSuite $PSScriptRoot
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$state=Join-Path $root ('test-state\usage-chat-dates-'+[guid]::NewGuid().ToString('N'));$null=New-Item -ItemType Directory -Path $state -Force
. (Join-Path $root 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $root 'scripts\orch\OrchUsagePageChatScript.ps1')
function Check([string]$Name,[bool]$Ok){if(-not $Ok){throw "FAIL: $Name"};Write-Host "ok $Name"}
function Get-OrchUsageProviderMark { param($Driver,[switch]$Root); return '' }
function Get-OrchUsageChatMediaHtml { param($Media,[bool]$IsServer); if(@($Media).Count){return '<span class="fixture-media"></span>'};return '' }
$a=Get-OrchUsageChatDateInfo '2026-11-08T12:59:00Z';$b=Get-OrchUsageChatDateInfo '2026-11-08T13:01:00Z'
Check 'Sydney midnight changes the local day consistently' ($a.key -ne $b.key -and $a.label -eq 'Nov 08' -and $b.label -eq 'Nov 09')
$messages=@(
 [pscustomobject]@{id='first';from='system';utc='2026-11-08T13:01:00Z';sourceUtc='2026-11-08T12:59:00Z';text='first'},
 [pscustomobject]@{id='bad';from='system';utc='not-a-time';text='invalid timestamp'},
 [pscustomobject]@{id='bad-day';from='system';utc='2026-02-30T12:00:00Z';text='invalid calendar'},
 [pscustomobject]@{id='no-zone';from='system';utc='2026-11-08T12:59:00';text='no zone'},
 [pscustomobject]@{id='group-latest';from='system';utc='2026-11-08T13:01:00Z';text='latest progress'},
 [pscustomobject]@{id='second';from='user';utc='2026-11-08T13:01:00Z';text='second';media=@([pscustomobject]@{kind='image'})},
 [pscustomobject]@{id='same-day';from='codex';utc='2026-11-08T13:02:00Z';text='third';ref='room'}
)
$server=Get-OrchUsageChatMessagesHtml -Messages $messages -Driver codex
Check 'SSR emits two day bars and preserves media/actions' (([regex]::Matches($server,'class="chat-date-divider"')).Count -eq 2 -and $server.Contains('fixture-media') -and $server.Contains('data-chat-ref="room"'))
foreach($id in @('bad','bad-day','no-zone')){Check ('invalid date is not assigned a day: '+$id) (-not ([regex]::Match($server,'data-message-id="'+$id+'"[^>]*data-message-utc=')).Success)}
Check 'SSR preserves original message order and source timestamp precedence' ($server.IndexOf('data-chat-day="'+$a.key+'"') -lt $server.IndexOf('data-message-id="first"') -and $server.IndexOf('data-chat-day="'+$b.key+'"') -lt $server.IndexOf('data-message-id="group-latest"') -and $server.IndexOf('data-message-id="first"') -lt $server.IndexOf('data-message-id="bad"'))
Check 'rebuilding server messages is deterministic' ($server -ceq (Get-OrchUsageChatMessagesHtml -Messages $messages -Driver codex))
$script=Join-Path $state 'chat-date.js';[IO.File]::WriteAllText($script,(Get-OrchUsageChatDateScript),(New-Object Text.UTF8Encoding($false)))
$chatJs=Get-OrchUsageChatScript
Check 'actual client script inserts date helper after existing grouping' ($chatJs.Contains('function applyChatDateDividers') -and -not $chatJs.Contains('/*__ORCH_CHAT_DATE_JS__*/') -and $chatJs -match 'appendChatMessages\(host,msgs\);\s*applyChatDateDividers\(host,msgs\);')
$out=@(& node (Join-Path $PSScriptRoot 'Test-UsageChatDates.js') $script $a.label $b.label 2>&1);if($LASTEXITCODE -ne 0){throw ($out -join [Environment]::NewLine)};$out
Write-Output ('Evidence: '+$state)
