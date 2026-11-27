[CmdletBinding()] param()
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$Lab=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$Case=Join-Path $Lab ('test-state\codex-page-integration-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $Case -Force
$ErrorActionPreference='Stop'
. (Join-Path $Lab 'scripts/orch/tests/CodexChatFixture.ps1')
$codex=Join-Path $Case 'codex';$id='11111111-2222-4333-8444-555555555555';$now=[DateTime]::UtcNow
$path=Join-Path $codex ('sessions/2026/11/08/rollout-2026-11-08T00-00-00-'+$id+'.jsonl')
$events=@(
 [ordered]@{timestamp=$now.AddSeconds(-70).ToString('o');type='session_meta';payload=[ordered]@{id=$id;cwd='A:\Zombera';originator='Codex Desktop'}},
 [ordered]@{timestamp=$now.AddSeconds(-60).ToString('o');type='event_msg';payload=[ordered]@{type='task_started';turn_id='test-turn'}},
 (New-CodexHumanMessageLine 'u1' 'Continue fixture task' $now.AddSeconds(-59).ToString('o')),
 (New-CodexMessageLine 'assistant' 'a1' 'Completed the first phase; working on the next.' $now.AddSeconds(-30).ToString('o') @() @() 'commentary')
)
Write-CodexFixtureText $path (($events|ForEach-Object {New-CodexFixtureLine $_}) -join "`n")
Write-CodexFixtureText (Join-Path $codex 'session_index.jsonl') ((New-CodexFixtureLine ([ordered]@{id=$id;thread_name='Active Codex fixture';updated_at=$now.AddSeconds(-30).ToString('o')}))+"`n")
$vars=@{ORCH_TEST_CODEX_ROOT=$codex;ORCH_TEST_CHATS_SESSIONS_ROOT=(Join-Path $Case 'sessions');ORCH_TEST_CHATS_PROJECTS_ROOT=(Join-Path $Case 'projects');ORCH_TEST_CHATS_BRIDGE_ROOT=(Join-Path $Case 'bridge');ORCH_TEST_THREAD_BRIDGE_ROOT=(Join-Path $Case 'bridge');ORCH_TEST_USAGE_CLAUDE_ROOTS=(Join-Path $Case 'claude');ORCH_TEST_USAGE_BRIDGE_ROOTS=(Join-Path $Case 'bridge');ORCH_TEST_USAGE_EDITOR_JOB=(Join-Path $Case 'no-job.txt');ORCH_TEST_USAGE_HIDE_NVIDIA_SMI='1';ORCH_TEST_USAGE_HIDE_BLENDER='1'}
foreach($key in $vars.Keys){[Environment]::SetEnvironmentVariable($key,[string]$vars[$key],'Process')}
foreach($name in @('sessions','projects','bridge','claude')){$null=New-Item -ItemType Directory -Path (Join-Path $Case $name) -Force}
& powershell.exe -NoProfile -File (Join-Path $Lab 'scripts/orch/orch.ps1') usage -Html -StateRoot $Case
if($LASTEXITCODE){throw ('usage exited '+$LASTEXITCODE)}
$html=[IO.File]::ReadAllText((Join-Path $Case 'usage/index.html'));$match=[regex]::Match($html,'<script type="application/json" id="usage-data">(.*?)</script>');$data=$match.Groups[1].Value|ConvertFrom-Json
$active=@($data.processes|Where-Object {$_.kind -eq 'codex' -and $_.running})
if($active.Count -ne 1 -or $active[0].title -ne 'Active Codex fixture' -or $active[0].status -ne 'Working (activity)' -or $active[0].verifiedRunning){throw ('Wrong Codex projection: '+($active|ConvertTo-Json -Compress))}
if(-not $html.Contains('Working (activity)') -or -not $html.Contains('ico ico-codex')){throw 'Missing truthful Running markup/mark'}
$rowStart=$html.IndexOf('<div class="prow running-row" data-kind="codex">');$epochStart=$html.IndexOf('<span class="epoch">',$rowStart);$epochContent=$html.IndexOf('>',$epochStart)+1;$epochEnd=$html.IndexOf('</span>',$epochStart)
if($rowStart -lt 0 -or $epochStart -lt 0 -or $epochContent -le 0 -or $epochEnd -ne $epochContent){throw 'Unknown Codex activity shows an invented elapsed timer'}
. (Join-Path $Lab 'scripts/orch/OrchUsagePage.ps1')
. (Join-Path $Lab 'scripts/orch/OrchUsageRunningTab.ps1')
. (Join-Path $Lab 'scripts/orch/OrchUsageCliPage.ps1')
$zero=New-OrchUsageProcessRow 'known zero' '' '' 'zero' 'cli' 'Running' $true $null 0 '' '' '' '' '' '' @()
if(-not (Get-OrchUsageRunningTab @($zero)).Html.Contains('<span class="epoch">00:00</span>')){throw 'Known zero elapsed timer was not retained'}
$result=[ordered]@{ok=$true;case=$Case;activeCodex=$active.Count;status=$active[0].status;verified=$active[0].verifiedRunning;utf8Bytes=[Text.Encoding]::UTF8.GetByteCount($html);scope='Actual fixture-only usage -Html from session_index and rollout through raw-row projection before normalization'}
[IO.File]::WriteAllText((Join-Path $Case 'result.json'),($result|ConvertTo-Json),(New-Object Text.UTF8Encoding($false)))
$result|ConvertTo-Json
