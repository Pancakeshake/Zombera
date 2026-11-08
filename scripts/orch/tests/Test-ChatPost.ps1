# Test-ChatPost.ps1 - orch chat post: validated assistant-side image posts with captions.
# Windows PowerShell 5.1 only. Images and state stay in this lab's artifacts and test-state.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $labRoot 'test-state') ('chat-post-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$artifactRoot = Join-Path $labRoot 'artifacts\chatpost-test'
$outsideRoot = Join-Path (Join-Path $labRoot 'test-state') 'chatpost-notartifacts'
$null = New-Item -ItemType Directory -Path $artifactRoot -Force
$null = New-Item -ItemType Directory -Path $outsideRoot -Force
$script:passes = 0
$script:failures = 0
$script:lastError = ''
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Write-Bytes([string] $Path, [byte[]] $Bytes) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllBytes($Path, $Bytes)
}
function Write-Ascii([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Get-Messages([string] $Name) {
    return @(Read-OrchThreadMessages -Root $root -Name $Name)
}
function Get-MediaCount {
    $dir = Get-OrchChatMediaMetaDir $root
    if (-not [IO.Directory]::Exists($dir)) { return 0 }
    return @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json').Count
}
function Invoke-Post([string[]] $Tokens) {
    return (Invoke-OrchChatPostCommand -Tokens $Tokens -Root $root)
}
function Invoke-PostExpectRefused([string[]] $Tokens) {
    $script:lastError = ''
    $script:lastExit = 0
    try { $null = Invoke-Post $Tokens } catch { $script:lastError = $_.Exception.Message; $script:lastExit = [int]$_.Exception.Data['OrchExit'] }
    return $script:lastError
}

. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatMedia.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchDispatch.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatPost.ps1')

$png = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=')
$pngPath = Join-Path $artifactRoot 'chatpost-1x1.png'
$badPngPath = Join-Path $artifactRoot 'bad-signature.png'
$txtPath = Join-Path $artifactRoot 'note.txt'
$outsidePng = Join-Path $outsideRoot 'outside.png'
Write-Bytes $pngPath $png
Write-Ascii $badPngPath 'this is not a png image'
Write-Ascii $txtPath 'not an image'
Write-Bytes $outsidePng $png
$event = [ordered]@{ seq = 1; utc = '2026-01-01T00:00:01.000Z'; actor = 'user'; cmd = 'hold.set'; name = 'commits'; reason = 'chatpost-fixture' }
Write-Ascii (Join-Path $root 'events.jsonl') ((ConvertTo-Json -InputObject $event -Compress) + "`n")

$caption1 = 'Plan sheets for the new layout'
$firstTokens = @('-Image', $pngPath, '-Caption', $caption1, '-From', 'Plan sheets')
$first = Invoke-Post $firstTokens
$msgs1 = @(Get-Messages 'grandplan')
$m1 = $msgs1 | Select-Object -First 1
Check 'valid post appends one assistant message with caption media and from text' (
    $null -ne $first -and [string]$first.Text -match '^grandplan posted id=' -and
    [string]$first.Data.thread -ceq 'grandplan' -and [bool]$first.Data.added -and [int]$first.Data.media -eq 1 -and
    $msgs1.Count -eq 1 -and [string]$m1.from -ceq 'claude' -and [string]$m1.route -ceq 'post' -and
    [string]$m1.text -ceq 'Posted by Plan sheets' -and @($m1.media).Count -eq 1 -and
    [string]$m1.media[0].caption -ceq $caption1) "text=$($first.Text) msgs=$($msgs1.Count)"

$second = Invoke-Post $firstTokens
Check 'the same call again is already-posted and appends nothing' (
    $null -ne $second -and -not [bool]$second.Data.added -and
    [string]$second.Text -match '^grandplan already-posted id=' -and
    [string]$second.Data.id -ceq [string]$first.Data.id -and
    @(Get-Messages 'grandplan').Count -eq 1) "text=$($second.Text)"

$caption2 = 'Plan sheets revised'
$third = Invoke-Post @('-Image', $pngPath, '-Caption', $caption2, '-From', 'Plan sheets')
$msgs3 = @(Get-Messages 'grandplan')
$last3 = $msgs3 | Select-Object -Last 1
Check 'same image with a different caption appends a second message' (
    $null -ne $third -and [bool]$third.Data.added -and $msgs3.Count -eq 2 -and
    @($last3.media).Count -eq 1 -and [string]$last3.media[0].caption -ceq $caption2) "msgs=$($msgs3.Count)"

$before = @(Get-Messages 'grandplan').Count
$outsideError = Invoke-PostExpectRefused @('-Image', $outsidePng, '-Caption', 'outside path')
Check 'a path outside the approved roots is refused and appends no message' (
    $outsideError -match '^chat post: image refused: outside\.png$' -and
    $outsideError -notmatch [regex]::Escape($outsideRoot) -and
    @(Get-Messages 'grandplan').Count -eq $before) $outsideError

$before = @(Get-Messages 'grandplan').Count
$badError = Invoke-PostExpectRefused @('-Image', $badPngPath, '-Caption', 'bad signature')
Check 'a png whose bytes are text is refused and appends no message' (
    $badError -match '^chat post: image refused: bad-signature\.png$' -and
    @(Get-Messages 'grandplan').Count -eq $before) $badError

$before = @(Get-Messages 'grandplan').Count
$txtError = Invoke-PostExpectRefused @('-Image', $txtPath, '-Caption', 'text file')
Check 'a txt file is refused and appends no message' (
    $txtError -match '^chat post: image refused: note\.txt$' -and
    @(Get-Messages 'grandplan').Count -eq $before) $txtError

$before = @(Get-Messages 'grandplan').Count
$mediaBefore = Get-MediaCount
$five = @($pngPath, $pngPath, $pngPath, $pngPath, $pngPath) -join ','
$fiveError = Invoke-PostExpectRefused @('-Image', $five, '-Caption', 'five images')
Check 'five images are refused before anything is saved or appended' (
    $fiveError -match 'at most 4 images' -and
    @(Get-Messages 'grandplan').Count -eq $before -and
    (Get-MediaCount) -eq $mediaBefore) $fiveError

$before = @(Get-Messages 'grandplan').Count
$longError = Invoke-PostExpectRefused @('-Image', $pngPath, '-Caption', ('x' * 301))
$emptyError = Invoke-PostExpectRefused @('-Image', $pngPath, '-Caption', '')
Check 'a caption over 300 characters and an empty caption are refused' (
    $longError -match '300' -and $emptyError -match 'Caption is required' -and
    @(Get-Messages 'grandplan').Count -eq $before) "long=$longError empty=$emptyError"

$before = @(Get-Messages 'grandplan').Count
$mixedError = Invoke-PostExpectRefused @('-Image', ($pngPath + ',' + $txtPath), '-Caption', 'mixed list')
Check 'a mixed valid and refused image list appends no message' (
    $mixedError -match '^chat post: image refused: note\.txt$' -and
    @(Get-Messages 'grandplan').Count -eq $before) $mixedError

$before = @(Get-Messages 'grandplan').Count
$default = Invoke-Post @('-Image', $pngPath, '-Caption', 'default thread post')
$defaultMessages = @(Get-Messages 'grandplan')
$defaultLast = $defaultMessages | Select-Object -Last 1
Check 'the default thread is grandplan when -Thread is omitted' (
    $null -ne $default -and [string]$default.Data.thread -ceq 'grandplan' -and
    $defaultMessages.Count -eq ($before + 1) -and
    [string]$defaultLast.media[0].caption -ceq 'default thread post') "thread=$($default.Data.thread)"
Check 'a post without -GenMs stores no genMs property' (-not (Test-OrchProp $defaultLast 'genMs')) "genMs=$($defaultLast.genMs)"

$before = @(Get-Messages 'grandplan').Count
$timed = Invoke-Post @('-Image', $pngPath, '-Caption', 'timed post', '-GenMs', '10692')
$timedMessages = @(Get-Messages 'grandplan')
$timedLast = $timedMessages | Select-Object -Last 1
Check 'GenMs 10692 is stored as a number and leaves the caption and text unchanged' (
    $null -ne $timed -and [bool]$timed.Data.added -and
    $timedMessages.Count -eq ($before + 1) -and (Test-OrchProp $timedLast 'genMs') -and
    ($timedLast.genMs -is [int] -or $timedLast.genMs -is [long]) -and [int]$timedLast.genMs -eq 10692 -and
    [int]$timed.Data.genMs -eq 10692 -and
    [string]$timedLast.media[0].caption -ceq 'timed post' -and [string]$timedLast.text -ceq 'Posted image') "msgs=$($timedMessages.Count) genMs=$($timedLast.genMs)"

$timedAgain = Invoke-Post @('-Image', $pngPath, '-Caption', 'timed post', '-GenMs', '10692')
$untimed = Invoke-Post @('-Image', $pngPath, '-Caption', 'timed post')
Check 'GenMs is part of the idempotency source and omitted GenMs keeps the old source' (
    $null -ne $timedAgain -and -not [bool]$timedAgain.Data.added -and
    [string]$timedAgain.Data.id -ceq [string]$timed.Data.id -and
    $null -ne $untimed -and [bool]$untimed.Data.added -and
    [string]$untimed.Data.id -cne [string]$timed.Data.id -and
    @(Get-Messages 'grandplan').Count -eq ($before + 2)) "again=$($timedAgain.Text) untimed=$($untimed.Text)"

$before = @(Get-Messages 'grandplan').Count
$mediaBefore = Get-MediaCount
$genMessage = 'chat post: -GenMs must be a non-negative integer (milliseconds)'
$negError = Invoke-PostExpectRefused @('-Image', $pngPath, '-Caption', 'bad gen', '-GenMs', '-5'); $negExit = $script:lastExit
$decError = Invoke-PostExpectRefused @('-Image', $pngPath, '-Caption', 'bad gen', '-GenMs', '1.5'); $decExit = $script:lastExit
$abcError = Invoke-PostExpectRefused @('-Image', $pngPath, '-Caption', 'bad gen', '-GenMs', 'abc'); $abcExit = $script:lastExit
$emptyError = Invoke-PostExpectRefused @('-Image', $pngPath, '-Caption', 'bad gen', '-GenMs', ''); $emptyExit = $script:lastExit
Check 'GenMs negative, decimal, text and empty are refused with exit 3 and save nothing' (
    $negError -ceq $genMessage -and $negExit -eq 3 -and
    $decError -ceq $genMessage -and $decExit -eq 3 -and
    $abcError -ceq $genMessage -and $abcExit -eq 3 -and
    $emptyError -ceq $genMessage -and $emptyExit -eq 3 -and
    @(Get-Messages 'grandplan').Count -eq $before -and (Get-MediaCount) -eq $mediaBefore) "neg=$negError/$negExit dec=$decError/$decExit abc=$abcError/$abcExit empty=$emptyError/$emptyExit"

$eventsBefore = @((Read-OrchStore -Root $root).Events).Count
$before = @(Get-Messages 'grandplan').Count
$eventPost = Invoke-Post @('-Image', $pngPath, '-Caption', 'event store check')
$eventsAfter = @((Read-OrchStore -Root $root).Events).Count
$eventMessages = @(Get-Messages 'grandplan')
$eventLast = $eventMessages | Select-Object -Last 1
$userEvents = @((Read-OrchStore -Root $root).Events | Where-Object { [string]$_.cmd -in @('user.chat', 'user.say') })
Check 'the post adds no user.chat or user.say event and is not from user' (
    $eventsBefore -eq $eventsAfter -and $userEvents.Count -eq 0 -and
    $eventMessages.Count -eq ($before + 1) -and [bool]$eventPost.Data.added -and
    [string]$eventLast.from -cne 'user') "events=$eventsBefore/$eventsAfter userEvents=$($userEvents.Count)"

Remove-Item Function:\Invoke-OrchChatPostCommand -ErrorAction SilentlyContinue
$dispatchError = ''
$dispatched = $null
try {
    $dispatched = Invoke-OrchDispatch -Noun 'chat' -Verb 'post' -Tokens @('-Thread', 'dispatch', '-Image', $pngPath, '-Caption', 'dispatch caption', '-GenMs', '250') -Root $root -Actor 'cli'
} catch { $dispatchError = $_.Exception.Message }
$dispatchMessages = @(Get-Messages 'dispatch')
Check 'the dispatcher routes chat post and auto-loads the command' (
    $dispatchError -eq '' -and
    $null -ne $dispatched -and [string]$dispatched.Data.thread -ceq 'dispatch' -and
    [bool]$dispatched.Data.added -and $dispatchMessages.Count -eq 1 -and
    [string]$dispatchMessages[0].from -ceq 'claude' -and
    [string]$dispatchMessages[0].route -ceq 'post' -and
    [int]$dispatchMessages[0].genMs -eq 250) "error=$dispatchError text=$($dispatched.Text)"

Write-Host "chat post: passes=$($script:passes) failures=$($script:failures). Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
