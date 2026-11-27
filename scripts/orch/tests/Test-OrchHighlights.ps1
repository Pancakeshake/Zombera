# Test-OrchHighlights.ps1 - offline proof for the local highlights picker.
# A stubbed Ollama seam only: new items become highlights, the cursor stops reposts,
# a down or bad model writes nothing and leaves the cursor, and images come only from
# the source item. Every fixture lives under the lab test-state root.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $labRoot 'test-state') ('highlights-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force

$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Reset-Log { $script:logs = @() }

# Stubs must exist before OrchHighlights.ps1 is dot-sourced.
$script:statusOk = $true
$script:replyMode = 'select'
$script:chatCalls = 0
$script:lastMessages = @()
$script:logs = @()
function Get-OrchOllamaStatus {
    param([string] $Root, [string] $Backend)
    return [pscustomobject]@{
        ok = [bool]$script:statusOk
        error = $(if ($script:statusOk) { '' } else { 'fixture endpoint unavailable' })
        loaded = @(); models = @([pscustomobject]@{ name = 'fixture:small' })
    }
}
function Invoke-OrchOllamaChat {
    param($Model, $Messages, [string] $Format = '', $Options = $null,
        [int] $TimeoutSec = 300, [string] $Root = '', [string] $Backend = '', [string] $BaseUrl = '')
    $script:chatCalls++
    $script:lastMessages = @($Messages)
    $prompt = [string]@($Messages)[@($Messages).Count - 1].content
    if ($script:replyMode -eq 'bad') {
        return [pscustomobject]@{ ok = $true; error = ''; reply = 'not json { '; model = $Model; timings = $null }
    }
    if ($script:replyMode -eq 'unknown') {
        return [pscustomobject]@{ ok = $true; error = ''; reply = '{"highlights":[{"id":"h999","sentence":"Invented result."}]}'; model = $Model; timings = $null }
    }
    if ($script:replyMode -eq 'empty') {
        return [pscustomobject]@{ ok = $true; error = ''; reply = '{"highlights":[]}'; model = $Model; timings = $null }
    }
    $rows = @()
    foreach ($m in [regex]::Matches($prompt, '(?m)^(h[0-9]+) \|')) {
        $rows += [ordered]@{
            id = $m.Groups[1].Value
            sentence = 'Fixture item ' + $m.Groups[1].Value + ' reports a result.'
            images = @(('f' * 64) -join '')
        }
    }
    return [pscustomobject]@{ ok = $true; error = ''; reply = (ConvertTo-Json -InputObject ([ordered]@{ highlights = @($rows) }) -Compress -Depth 6); model = $Model; timings = $null }
}
function Add-OrchUsageLog {
    param([string] $Root, [string] $Text)
    $script:logs += [string]$Text
}

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchHighlights.ps1')

function Write-FixtureJson([string] $Path, $Object) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, ((ConvertTo-Json -InputObject $Object -Depth 8) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function Add-FixtureMessage([string] $Thread, [string] $Id, [string] $Utc, [string] $Text, $Media = @(), [string] $Route = 'none') {
    $obj = [ordered]@{
        id = $Id; utc = $Utc; from = 'worker'; route = $Route; text = $Text
        runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = ''
    }
    if (@($Media).Count -gt 0) { $obj['media'] = @($Media) }
    $path = Join-Path (Join-Path $root ('threads\' + $Thread)) 'thread.jsonl'
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::AppendAllText($path, ((ConvertTo-Json -InputObject $obj -Compress -Depth 8) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function New-FixtureMedia([string] $Id, [string] $Alt, [string] $Caption) {
    return [ordered]@{
        id = $Id; kind = 'image'; placeholder = $false; reason = ''; mime = 'image/png'
        bytes = 123; alt = $Alt; caption = $Caption; source = 'post'; sourceKind = 'assistant-artifact'
    }
}
function Read-HighlightsFile([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)))
}
function Find-Highlight($File, [string] $Suffix) {
    foreach ($h in @(Get-HighlightRows $File)) { if (([string]$h.id).EndsWith($Suffix)) { return $h } }
    return $null
}
function Get-HighlightRows($File) {
    if ($null -eq $File -or $null -eq $File.PSObject.Properties['highlights']) { return @() }
    return @($File.highlights)
}

$imageA = ('a' * 64) -join ''
$imageB = ('b' * 64) -join ''
Add-FixtureMessage 'work-a' 'msg-a1' '2026-11-22T01:00:00.000Z' 'Posted image' @(New-FixtureMedia $imageA 'alpha.png' 'Alpha result: 42 tests pass') 'post'
Add-FixtureMessage 'work-a' 'msg-a2' '2026-11-22T02:00:00.000Z' 'Beta build passed 9 tests' @()
Add-FixtureMessage 'work-b' 'msg-b1' '2026-11-22T03:00:00.000Z' 'Posted image' @(New-FixtureMedia $imageB 'beta.png' 'Gamma failure in render pass') 'post'
Write-FixtureJson (Join-Path $root 'fleet\state.json') ([ordered]@{
    jobs = @([ordered]@{
        id = 'job-0007'; state = 'finished'; result = 'fail'; area = 'prop-convert'
        finishedUtc = '2026-11-22T04:00:00.000Z'; firstError = 'bridge timed out'
    })
})

$highlightsPath = Get-OrchHighlightsJsonPath $root
$cursorPath = Get-OrchHighlightsCursorPath $root
$result = Update-OrchHighlights -Root $root
$file = Read-HighlightsFile $highlightsPath
$fileRows = @(Get-HighlightRows $file)
Check 'a successful run reports its picks and the local model' ([bool]$result.ok -and [int]$result.added -eq 4 -and [string]$result.model -eq 'fixture:small' -and $script:chatCalls -eq 1) "ok=$($result.ok) added=$($result.added) model=$($result.model) calls=$($script:chatCalls) error=$($result.error)"
Check 'new thread, message and fleet items become highlights' ($fileRows.Count -eq 4) "count=$($fileRows.Count)"
Check 'highlights are newest first' ($fileRows.Count -gt 0 -and [string]$fileRows[0].utc -eq '2026-11-22T04:00:00.000Z') "first=$(@($fileRows | Select-Object -First 1).utc)"
$alpha = Find-Highlight $file 'msg-a1'
$beta = Find-Highlight $file 'msg-a2'
Check 'an image highlight carries exactly its source image' ($null -ne $alpha -and @($alpha.images).Count -eq 1 -and [string]$alpha.images[0].id -ceq $imageA) "images=$(@($alpha.images).Count)"
Check 'a text-only source item gets no invented image' ($null -ne $beta -and @($beta.images).Count -eq 0) "images=$(@($beta.images).Count)"
Check 'a model-supplied image field is ignored' ($null -ne $alpha -and -not (([string]$alpha.images[0].id).Contains('f'))) ''
$posted = @(Read-OrchThreadMessages -Root $root -Name 'highlights')
Check 'each new highlight is posted once into the highlights thread' ($posted.Count -eq 4 -and @($posted | Where-Object { [string]$_.sourceId -notmatch '^highlight:' }).Count -eq 0) "posted=$($posted.Count)"
$alphaPost = @($posted | Where-Object { [string]$_.sourceId -eq ('highlight:thread:work-a:msg-a1') })
Check 'the posted highlight uses the same writer and its source image' ($alphaPost.Count -eq 1 -and @($alphaPost[0].media).Count -eq 1 -and [string]$alphaPost[0].media[0].id -ceq $imageA) "posts=$($alphaPost.Count)"
Check 'the cursor records the newest processed time' ($null -ne (Read-HighlightsFile $cursorPath) -and [string](Read-HighlightsFile $cursorPath).utc -eq '2026-11-22T04:00:00.000Z') ''
$payload = Get-OrchHighlightsPayload -Root $root
Check 'the page payload exposes the same safe highlight records' ([bool]$payload.ok -and [int]$payload.count -eq 4 -and @($payload.highlights).Count -eq 4 -and @($payload.highlights[0].images).Count -eq 0) "ok=$($payload.ok) count=$($payload.count)"
$emptyPayload = Get-OrchHighlightsPayload -Root (Join-Path $root 'missing-usage')
Check 'a missing highlights file serves an honest empty payload' ([bool]$emptyPayload.ok -and [int]$emptyPayload.count -eq 0) "count=$($emptyPayload.count)"
$prompt = [string]@($script:lastMessages)[@($script:lastMessages).Count - 1].content
Check 'the prompt is bounded to the batch of four items' (@([regex]::Matches($prompt, '(?m)^h[0-9]+ \|')).Count -eq 4) ''

$result = Update-OrchHighlights -Root $root
Check 'a second run with no new items makes no model call and no repost' ($script:chatCalls -eq 1 -and [int]$result.added -eq 0 -and @(Read-OrchThreadMessages -Root $root -Name 'highlights').Count -eq 4) "calls=$($script:chatCalls) added=$($result.added)"

Add-FixtureMessage 'work-a' 'msg-a3' '2026-11-22T05:00:00.000Z' 'Delta run passed 12 tests' @()
$script:replyMode = 'bad'
$cursorBefore = [IO.File]::ReadAllText($cursorPath)
$result = Update-OrchHighlights -Root $root
Check 'a bad model answer writes no new highlight and posts nothing' (-not [bool]$result.ok -and @(Read-OrchThreadMessages -Root $root -Name 'highlights').Count -eq 4 -and @(Get-HighlightRows (Read-HighlightsFile $highlightsPath)).Count -eq 4) "ok=$($result.ok) posts=$(@(Read-OrchThreadMessages -Root $root -Name 'highlights').Count)"
Check 'a bad model answer leaves the cursor unchanged' ([IO.File]::ReadAllText($cursorPath) -ceq $cursorBefore) ''
Check 'a bad model answer logs one line' (@($script:logs | Where-Object { $_ -match '^highlights: ' }).Count -eq 1) "logs=$($script:logs.Count)"
$script:replyMode = 'select'
$result = Update-OrchHighlights -Root $root
Check 'the next good run picks up the item a bad answer left behind' ([bool]$result.ok -and [int]$result.added -eq 1 -and [int]$result.posted -eq 1) "ok=$($result.ok) added=$($result.added) posted=$($result.posted)"

$downRoot = Join-Path (Join-Path $labRoot 'test-state') ('highlights-down-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $downRoot -Force
$root = $downRoot
Add-FixtureMessage 'work-a' 'msg-d1' '2026-11-22T06:00:00.000Z' 'Nobody should see this when the model is down' @()
$script:statusOk = $false
Reset-Log
$result = Update-OrchHighlights -Root $downRoot
Check 'Ollama down writes no highlights file and no cursor' (-not [bool]$result.ok -and -not [IO.File]::Exists((Get-OrchHighlightsJsonPath $downRoot)) -and -not [IO.File]::Exists((Get-OrchHighlightsCursorPath $downRoot))) "ok=$($result.ok)"
Check 'Ollama down logs one line only' (@($script:logs).Count -eq 1 -and $script:logs[0] -match '^highlights: ') "logs=$($script:logs -join '|')"

$script:statusOk = $true
$script:replyMode = 'unknown'
Reset-Log
$result = Update-OrchHighlights -Root $downRoot
Check 'a model answer that matches no source item writes nothing' (-not [bool]$result.ok -and -not [IO.File]::Exists((Get-OrchHighlightsJsonPath $downRoot)) -and -not [IO.File]::Exists((Get-OrchHighlightsCursorPath $downRoot))) "ok=$($result.ok)"
Check 'an unmatched answer logs one line' (@($script:logs).Count -eq 1) "logs=$($script:logs.Count)"

# At most 30 items: 35 new messages must produce a 30-item prompt, not 35.
$boundedRoot = Join-Path (Join-Path $labRoot 'test-state') ('highlights-bounded-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $boundedRoot -Force
$root = $boundedRoot
for ($i = 1; $i -le 35; $i++) {
    $minute = [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0:00}', $i)
    Add-FixtureMessage 'busy' ('msg-' + [string]$i) ('2026-11-22T07:' + $minute + ':00.000Z') ('Result number ' + [string]$i) @()
}
$script:replyMode = 'select'
$result = Update-OrchHighlights -Root $boundedRoot
$prompt = [string]@($script:lastMessages)[@($script:lastMessages).Count - 1].content
Check 'the prompt caps the batch at 30 items' (@([regex]::Matches($prompt, '(?m)^h[0-9]+ \|')).Count -eq 30) "keys=$(@([regex]::Matches($prompt, '(?m)^h[0-9]+ \|')).Count)"
Check 'the highlight file keeps at most 20 entries' (@(Get-HighlightRows (Read-HighlightsFile (Get-OrchHighlightsJsonPath $boundedRoot))).Count -eq 20) ''

Write-Host ''
Write-Host ('highlights: ' + $script:passes + ' passed, ' + $script:failures + ' failed')
if ($script:failures -gt 0) { exit 1 }
exit 0
