# Test-ChatAsk.ps1 - orch chat ask: validated cards, idempotent ask, read, answers.
# Windows PowerShell 5.1 only. All state stays under this lab's test-state.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $labRoot 'test-state') ('chat-ask-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0
$script:failures = 0
$script:lastError = ''
$script:lastCode = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Get-Events { return @((Read-OrchStore -Root $root).Events) }
function Get-Messages([string] $Name) { return @(Read-OrchThreadMessages -Root $root -Name $Name) }
function Get-Decision([string] $Id) {
    $state = (Get-OrchReadState $root).State
    foreach ($d in @($state.decisions)) { if ([string]$d.id -ceq $Id) { return $d } }
    return $null
}
function Invoke-Ask([string[]] $Tokens) { return (Invoke-OrchChatAskCommand -Tokens $Tokens -Root $root -Actor 'cli') }
function Invoke-Answer($Body) { return (Invoke-OrchServeChatAskAnswer $Body $root) }
function Invoke-ExpectError([scriptblock] $Block) {
    $script:lastError = ''
    $script:lastCode = 0
    $script:lastValue = $null
    try { $script:lastValue = & $Block }
    catch {
        $script:lastError = $_.Exception.Message
        $ex = $_.Exception
        while ($null -ne $ex) {
            if ($ex.Data.Contains('OrchExit')) { $script:lastCode = [int]$ex.Data['OrchExit']; break }
            $ex = $ex.InnerException
        }
    }
    return $script:lastCode
}

. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchDispatch.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatAsk.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeActions.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeChatAsk.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeHttp.ps1')

$question = 'Ship the release?'
$askTokens = @('-Question', $question, '-Options', 'Yes|No', '-Context', 'release gate', '-From', 'claude')
$first = Invoke-Ask $askTokens
$firstId = [string]$first.Data.id
$msgs = @(Get-Messages 'grandplan')
$events = @(Get-Events)
$adds = @($events | Where-Object { [string]$_.cmd -ceq 'decide.add' })
$m1 = $msgs[0]
$d1 = Get-Decision $firstId
Check 'ask opens one chat-ask decision and one ask thread message' (
    [string]$first.Text -eq ($firstId + ' asked thread=grandplan') -and
    $firstId -match '^ask-[0-9a-f]{12}$' -and
    @((Get-OrchReadState $root).State.decisions).Count -eq 1 -and
    $adds.Count -eq 1 -and [string]$adds[0].kind -ceq 'chat-ask' -and
    $null -ne $d1 -and [string]$d1.state -ceq 'open' -and
    $msgs.Count -eq 1 -and [string]$m1.from -ceq 'claude' -and [string]$m1.route -ceq 'ask' -and
    [string]$m1.text -ceq $question -and [string]$m1.sourceId -ceq ('ask:' + $firstId) -and
    [string]$m1.ask.id -ceq $firstId -and [string]$m1.ask.question -ceq $question -and
    [string]$m1.ask.context -ceq 'release gate' -and @($m1.ask.options).Count -eq 2 -and
    [string]$m1.ask.options[0] -ceq 'Yes' -and [string]$m1.ask.options[1] -ceq 'No' -and
    -not [bool]$m1.ask.gated -and [string]$m1.ask.from -ceq 'claude' -and
    [string]$m1.role -ceq 'subchat') "text=$($first.Text) decisions=$(@((Get-OrchReadState $root).State.decisions).Count)"

$eventCount = @(Get-Events).Count
$messageCount = @(Get-Messages 'grandplan').Count
$again = Invoke-Ask $askTokens
Check 'the same ask again is already-asked and writes nothing' (
    [string]$again.Text -eq ($firstId + ' already-asked state=open') -and
    -not [bool]$again.Data.added -and
    @(Get-Events).Count -eq $eventCount -and
    @(Get-Messages 'grandplan').Count -eq $messageCount) "text=$($again.Text)"

$explicitTokens = @('-Id', 'explicit-ask-1', '-Question', 'Backup first?', '-Options', 'Yes|No')
$explicit = Invoke-Ask $explicitTokens
$eventCount = @(Get-Events).Count
$messageCount = @(Get-Messages 'grandplan').Count
$explicitAgain = Invoke-Ask $explicitTokens
Check 'an explicit -Id ask repeats as already-asked without writing' (
    [string]$explicit.Data.id -ceq 'explicit-ask-1' -and [bool]$explicit.Data.added -and
    [string]$explicitAgain.Text -eq 'explicit-ask-1 already-asked state=open' -and
    -not [bool]$explicitAgain.Data.added -and
    @(Get-Events).Count -eq $eventCount -and
    @(Get-Messages 'grandplan').Count -eq $messageCount) "text=$($explicitAgain.Text)"

$different = Invoke-Ask @('-Question', 'Ship the release now?', '-Options', 'Yes|No', '-Context', 'release gate', '-From', 'claude')
Check 'a different question gets a new id and is added' (
    [bool]$different.Data.added -and [string]$different.Data.id -cne $firstId -and
    [string]$different.Data.id -match '^ask-[0-9a-f]{12}$') "id=$($different.Data.id)"

$eventCount = @(Get-Events).Count
$messageCount = @(Get-Messages 'grandplan').Count
$readOpen = Invoke-Ask @('-Read', $firstId)
$waitWatch = [Diagnostics.Stopwatch]::StartNew()
$readZero = Invoke-Ask @('-Read', $firstId, '-Wait', '0')
$waitWatch.Stop()
Check 'read on an open id says open and writes nothing' (
    [string]$readOpen.Text -eq ($firstId + ' open') -and [string]$readOpen.Data.state -ceq 'open' -and
    [string]$readZero.Text -eq ($firstId + ' open') -and $waitWatch.Elapsed.TotalSeconds -lt 5 -and
    @(Get-Events).Count -eq $eventCount -and
    @(Get-Messages 'grandplan').Count -eq $messageCount) "text=$($readOpen.Text) wait=$($waitWatch.Elapsed.TotalSeconds)s"

$unknownCode = Invoke-ExpectError { Invoke-Ask @('-Read', 'no-such-decision') }
Check 'an unknown id is refused with exit 3' (
    $unknownCode -eq 3 -and $script:lastError -match 'unknown decision') "code=$unknownCode error=$($script:lastError)"

$answer = Invoke-Answer @{ id = $firstId; option = 'Yes' }
$answered = Get-Decision $firstId
$say = $null
foreach ($e in @(Get-Events)) {
    if ([int]$e.seq -eq [int]$answered.answerUserSeq -and [string]$e.cmd -ceq 'user.say') { $say = $e }
}
$answerMessages = @(Get-Messages 'grandplan')
$answerMsg = $answerMessages[$answerMessages.Count - 1]
Check 'a button answer records user.say, answers the decision and appends ask-answer' (
    [bool]$answer.ok -and [string]$answered.state -ceq 'answered' -and
    $null -ne $say -and [string]$say.words -ceq 'Yes' -and
    [string]$say.chat -ceq ('decision:' + $firstId) -and [string]$say.actor -ceq 'user-dashboard' -and
    [int]$answer.userSeq -eq [int]$say.seq -and
    [string]$answerMsg.from -ceq 'system' -and [string]$answerMsg.route -ceq 'ask-answer' -and
    [string]$answerMsg.sourceId -ceq ('ask-answer:' + $firstId) -and
    [string]$answerMsg.text -ceq 'Answered: Yes' -and
    [string]$answerMsg.askAnswer.id -ceq $firstId -and
    [string]$answerMsg.askAnswer.choice -ceq 'Yes' -and
    [string]$answerMsg.askAnswer.via -ceq 'button') "route=$($answerMsg.route) text=$($answerMsg.text)"

$readAnswered = Invoke-Ask @('-Read', $firstId)
Check 'read on the answered id returns the chosen option and words' (
    [string]$readAnswered.Text -eq ($firstId + ' answered choice=Yes words=Yes') -and
    [string]$readAnswered.Data.state -ceq 'answered' -and
    [string]$readAnswered.Data.choice -ceq 'Yes' -and
    [string]$readAnswered.Data.words -ceq 'Yes' -and
    [int]$readAnswered.Data.userSeq -gt 0 -and
    -not [bool]$readAnswered.Data.gated) "text=$($readAnswered.Text)"

$otherWords = 'only after the backup finishes'
$other = Invoke-Answer @{ id = 'explicit-ask-1'; words = $otherWords }
$otherDecision = Get-Decision 'explicit-ask-1'
$otherSay = $null
foreach ($e in @(Get-Events)) {
    if ([int]$e.seq -eq [int]$otherDecision.answerUserSeq -and [string]$e.cmd -ceq 'user.say') { $otherSay = $e }
}
Check 'free Other words answer an open ask and stay verbatim' (
    [bool]$other.ok -and [string]$other.choice -ceq 'other' -and [string]$other.words -ceq $otherWords -and
    [string]$otherDecision.state -ceq 'answered' -and
    $null -ne $otherSay -and [string]$otherSay.words -ceq $otherWords -and
    [string]$otherSay.chat -ceq 'decision:explicit-ask-1' -and
    [string]$otherSay.actor -ceq 'user-dashboard') "choice=$($other.choice) words=$($other.words)"
$readOther = Invoke-Ask @('-Read', 'explicit-ask-1')
Check 'read on Other words says answered choice=other' (
    [string]$readOther.Text -eq ('explicit-ask-1 answered choice=other words=' + $otherWords)) "text=$($readOther.Text)"

$gatedAsk = Invoke-Ask @('-Question', 'Deploy to production?', '-Options', 'Yes|No', '-Gated')
$gatedId = [string]$gatedAsk.Data.id
$eventCount = @(Get-Events).Count
$gatedCode = Invoke-ExpectError { Invoke-Answer @{ id = $gatedId; option = 'Yes' } }
Check 'a gated ask refuses a button and writes nothing' (
    $gatedCode -eq 2 -and
    $script:lastError -eq 'chat ask: this decision needs your typed words; a button cannot answer it' -and
    @(Get-Events).Count -eq $eventCount -and [string](Get-Decision $gatedId).state -ceq 'open') "code=$gatedCode error=$($script:lastError)"
$gatedAnswer = Invoke-Answer @{ id = $gatedId; words = 'yes go ahead' }
$readGated = Invoke-Ask @('-Read', $gatedId)
Check 'typed words answer a gated ask and read reports gated true' (
    [bool]$gatedAnswer.ok -and [string](Get-Decision $gatedId).state -ceq 'answered' -and
    [string]$readGated.Data.choice -ceq 'other' -and
    [string]$readGated.Data.words -ceq 'yes go ahead' -and
    [bool]$readGated.Data.gated) "text=$($readGated.Text)"

$optAsk = Invoke-Ask @('-Question', 'Proceed with option checks?', '-Options', 'Yes|No')
$optId = [string]$optAsk.Data.id
$eventCount = @(Get-Events).Count
$notListed = Invoke-ExpectError { Invoke-Answer @{ id = $optId; option = 'Maybe' } }
$both = Invoke-ExpectError { Invoke-Answer @{ id = $optId; option = 'Yes'; words = 'Yes' } }
$neither = Invoke-ExpectError { Invoke-Answer @{ id = $optId } }
Check 'an unlisted option, both fields and neither field are refused' (
    $notListed -eq 3 -and $both -eq 3 -and $neither -eq 3 -and
    @(Get-Events).Count -eq $eventCount -and [string](Get-Decision $optId).state -ceq 'open') "codes=$notListed/$both/$neither"

$secondCode = Invoke-ExpectError { Invoke-Answer @{ id = $firstId; option = 'No' } }
Check 'a second answer on an answered id is refused' (
    $secondCode -eq 2 -and $script:lastError -match 'already answered' -and
    [string](Get-Decision $firstId).state -ceq 'answered') "code=$secondCode error=$($script:lastError)"

# --- close (withdraw) ---------------------------------------------------------
$closeAsk = Invoke-Ask @('-Question', 'Close this card?', '-Options', 'Yes|No', '-From', 'claude')
$closeId = [string]$closeAsk.Data.id
$beforeCloseEvents = @(Get-Events)
$beforeSay = @($beforeCloseEvents | Where-Object { [string]$_.cmd -ceq 'user.say' }).Count
$closed = Invoke-Ask @('-Close', $closeId, '-Reason', 'answered in chat')
$afterCloseEvents = @(Get-Events)
$closeDecision = Get-Decision $closeId
$closeMessages = @(Get-Messages 'grandplan')
$closeMsg = $closeMessages[$closeMessages.Count - 1]
$closeUserSay = @($afterCloseEvents | Where-Object { [string]$_.cmd -ceq 'user.say' }).Count
Check 'close makes the card withdrawn and appends one Closed ask-answer, with no user.say' (
    [string]$closed.Text -eq ($closeId + ' closed reason=answered in chat') -and
    [string]$closeDecision.state -ceq 'withdrawn' -and
    $null -eq $closeDecision.answerUserSeq -and
    [int]$closeDecision.answerSeq -gt 0 -and [string]$closeDecision.answeredBy -ceq 'cli' -and
    [string]$closeDecision.withdrawReason -ceq 'answered in chat' -and
    $closeUserSay -eq $beforeSay -and $afterCloseEvents.Count -eq ($beforeCloseEvents.Count + 1) -and
    [string]$closeMsg.from -ceq 'system' -and [string]$closeMsg.route -ceq 'ask-answer' -and
    [string]$closeMsg.sourceId -ceq ('ask-answer:' + $closeId) -and
    [string]$closeMsg.text -ceq 'Closed: answered in chat' -and
    [string]$closeMsg.askAnswer.id -ceq $closeId -and
    [string]$closeMsg.askAnswer.choice -ceq 'closed' -and
    [string]$closeMsg.askAnswer.words -ceq 'answered in chat' -and
    [string]$closeMsg.askAnswer.via -ceq 'withdrawn' -and
    $null -eq $closeMsg.askAnswer.userSeq) "text=$($closed.Text) state=$($closeDecision.state) say=$closeUserSay"

$readClosed = Invoke-Ask @('-Read', $closeId)
Check 'read on a closed card reports closed, the reason and no userSeq' (
    [string]$readClosed.Text -eq ($closeId + ' closed reason=answered in chat') -and
    [string]$readClosed.Data.state -ceq 'withdrawn' -and
    [string]$readClosed.Data.choice -ceq 'closed' -and
    [string]$readClosed.Data.reason -ceq 'answered in chat' -and
    $null -eq $readClosed.Data.userSeq) "text=$($readClosed.Text)"

$defaultAsk = Invoke-Ask @('-Question', 'Default close reason?', '-Options', 'Yes|No')
$defaultId = [string]$defaultAsk.Data.id
$defaultClose = Invoke-Ask @('-Close', $defaultId)
Check 'close uses the default reason when -Reason is omitted' (
    [string]$defaultClose.Text -eq ($defaultId + ' closed reason=answered in chat') -and
    [string]$defaultClose.Data.reason -ceq 'answered in chat') "text=$($defaultClose.Text)"

$serverAsk = Invoke-Ask @('-Question', 'Dismiss on the page?', '-Options', 'Yes|No')
$serverId = [string]$serverAsk.Data.id
$serverClosed = Invoke-OrchServeChatAskClose @{ id = $serverId } $root
$serverDecision = Get-Decision $serverId
$serverMessages = @(Get-Messages 'grandplan')
$serverMsg = $serverMessages[$serverMessages.Count - 1]
Check 'the page close uses actor user-dashboard and the page reason' (
    [bool]$serverClosed.ok -and [string]$serverClosed.action -ceq 'chat-ask-close' -and
    [string]$serverDecision.state -ceq 'withdrawn' -and
    [string]$serverDecision.answeredBy -ceq 'user-dashboard' -and
    [string]$serverDecision.withdrawReason -ceq 'dismissed on the page' -and
    [string]$serverMsg.text -ceq 'Closed: dismissed on the page' -and
    [string]$serverMsg.askAnswer.via -ceq 'withdrawn') "state=$($serverDecision.state) text=$($serverMsg.text)"

$eventCount = @(Get-Events).Count
$null = Invoke-DecideAdd (New-OrchServeParsed @('plain-close') @{ question = 'Plain close?'; options = 'Yes|No' }) $root 'cli'
$unknownClose = Invoke-ExpectError { Invoke-Ask @('-Close', 'no-such-card') }
$unknownCloseText = $script:lastError
$notAsk = Invoke-ExpectError { Invoke-Ask @('-Close', 'plain-close') }
$notAskText = $script:lastError
$answeredClose = Invoke-ExpectError { Invoke-Ask @('-Close', $firstId) }
$closedClose = Invoke-ExpectError { Invoke-Ask @('-Close', $closeId) }
Check 'close refuses unknown, not-chat-ask, answered and already closed ids with exit 2' (
    $unknownClose -eq 2 -and $unknownCloseText -match 'unknown decision' -and
    $notAsk -eq 2 -and $notAskText -match 'was not asked by chat ask' -and
    $answeredClose -eq 2 -and $closedClose -eq 2 -and
    @(Get-Events).Count -eq ($eventCount + 1)) "codes=$unknownClose/$notAsk/$answeredClose/$closedClose text=$unknownCloseText | $notAskText"

$closedAnswer = Invoke-ExpectError { Invoke-Answer @{ id = $closeId; option = 'Yes' } }
Check 'chat-ask-answer refuses a closed card as already closed' (
    $closedAnswer -eq 2 -and $script:lastError -match 'already closed' -and
    [string](Get-Decision $closeId).state -ceq 'withdrawn') "code=$closedAnswer error=$($script:lastError)"

$closedDecide = Invoke-ExpectError { Invoke-DecideAnswer (New-OrchServeParsed @($closeId) @{ userseq = '1' }) $root 'user-dashboard' }
Check 'decide answer refuses a closed card because it is not open' (
    $closedDecide -eq 2 -and $script:lastError -match 'not open' -and
    [string](Get-Decision $closeId).state -ceq 'withdrawn') "code=$closedDecide error=$($script:lastError)"

$oldRoot = Join-Path $root 'old-replay'
$null = New-Item -ItemType Directory -Path $oldRoot -Force
$oldLines = @(
    (ConvertTo-Json -InputObject ([ordered]@{ seq = 1; utc = '2030-01-01T00:00:00Z'; actor = 'cli'; cmd = 'decide.add'; id = 'old-d'; question = 'Old card?' }) -Compress),
    (ConvertTo-Json -InputObject ([ordered]@{ seq = 2; utc = '2030-01-01T00:00:01Z'; actor = 'user-dashboard'; cmd = 'user.say'; words = 'Yes'; chat = 'decision:old-d' }) -Compress),
    (ConvertTo-Json -InputObject ([ordered]@{ seq = 3; utc = '2030-01-01T00:00:02Z'; actor = 'user-dashboard'; cmd = 'decide.answer'; id = 'old-d'; userSeq = 2 }) -Compress)
)
[IO.File]::WriteAllText((Join-Path $oldRoot 'events.jsonl'), ($oldLines -join "`n") + "`n", (New-Object Text.UTF8Encoding($false)))
$oldDecision = $null
foreach ($d in @((Get-OrchReadState $oldRoot).State.decisions)) { if ([string]$d.id -ceq 'old-d') { $oldDecision = $d } }
Check 'an old event log replays unchanged: answered with its userSeq and no withdrawReason' (
    $null -ne $oldDecision -and [string]$oldDecision.state -ceq 'answered' -and
    [int]$oldDecision.answerSeq -eq 3 -and [int]$oldDecision.answerUserSeq -eq 2 -and
    [string]$oldDecision.answeredBy -ceq 'user-dashboard' -and
    -not ($oldDecision.PSObject.Properties.Name -contains 'withdrawReason')) "decision=$($oldDecision | ConvertTo-Json -Compress)"

$eventCount = @(Get-Events).Count
$messageCount = @(Get-Messages 'grandplan').Count
$four = Invoke-ExpectError { Invoke-Ask @('-Question', 'Four?', '-Options', 'A|B|C|D') }
$long = Invoke-ExpectError { Invoke-Ask @('-Question', ('x' * 301), '-Options', 'Yes|No') }
$badFrom = Invoke-ExpectError { Invoke-Ask @('-Question', 'From?', '-Options', 'Yes|No', '-From', 'bad/name') }
$badId = Invoke-ExpectError { Invoke-Ask @('-Question', 'Id?', '-Options', 'Yes|No', '-Id', 'bad id!') }
Check 'invalid ask input is refused and writes nothing' (
    $four -eq 3 -and $long -eq 3 -and $badFrom -eq 3 -and $badId -eq 3 -and
    @(Get-Events).Count -eq $eventCount -and
    @(Get-Messages 'grandplan').Count -eq $messageCount) "codes=$four/$long/$badFrom/$badId"

$httpText = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\orch\OrchServeHttp.ps1'))
$allowedLine = @($httpText -split "`n" | Where-Object { $_ -match '\$action -notin' })
Check 'chat-ask-answer and chat-ask-close are on the /api/action allowed list' (
    $allowedLine.Count -eq 1 -and $allowedLine[0] -match "'chat-ask-answer'" -and
    $allowedLine[0] -match "'chat-ask-close'") "line=$($allowedLine -join ' ')"

$null = Invoke-DecideAdd (New-OrchServeParsed @('plain-d1') @{ question = 'Plain decision?'; options = 'Yes|No' }) $root 'cli'
$plainSay = Invoke-UserSay (New-OrchServeParsed @() @{ words = 'only after the backup finishes'; chat = 'dashboard-decisions' }) $root 'user-dashboard'
$plainCode = Invoke-ExpectError { Invoke-DecideAnswer (New-OrchServeParsed @('plain-d1') @{ userseq = [string]$plainSay.Data.seq }) $root 'user-dashboard' }
Check 'plain decide answer still refuses words that do not name the id or an option' (
    $plainCode -eq 2 -and $script:lastError -match 'does not name' -and
    [string](Get-Decision 'plain-d1').state -ceq 'open') "code=$plainCode error=$($script:lastError)"

Remove-Item Function:\Invoke-OrchChatAskCommand -ErrorAction SilentlyContinue
$dispatch = Invoke-OrchDispatch -Noun 'chat' -Verb 'ask' -Tokens @('-Thread', 'dispatchask', '-Question', 'Route through dispatch?', '-Options', 'Yes|No') -Root $root -Actor 'cli'
$dispatchId = [string]$dispatch.Data.id
$dispatchMessages = @(Get-Messages 'dispatchask')
$dispatchRead = Invoke-OrchDispatch -Noun 'chat' -Verb 'ask' -Tokens @('-Read', $dispatchId) -Root $root -Actor 'cli'
Check 'the dispatcher routes chat ask for ask and read and auto-loads the command' (
    [bool]$dispatch.Data.added -and $dispatchMessages.Count -eq 1 -and
    [string]$dispatchMessages[0].route -ceq 'ask' -and
    [string]$dispatchRead.Text -eq ($dispatchId + ' open')) "text=$($dispatch.Text) read=$($dispatchRead.Text)"

# --- Unit B timing: 2,000-line (~1 MB) thread and 2,000-event log --------------
. (Join-Path $labRoot 'scripts\orch\OrchChatAsk.ps1')
$timingRoot = Join-Path $root 'timing'
$threadDir = Get-OrchThreadDir $timingRoot 'grandplan'
$null = New-Item -ItemType Directory -Path $threadDir -Force
$padding = ('synthetic thread line padding ' * 14)
$threadText = New-Object Text.StringBuilder
for ($i = 1; $i -le 2000; $i++) {
    $line = [ordered]@{
        id = ('m-' + $i); utc = '2030-01-01T00:00:00Z'; from = 'system'; route = 'none'
        text = ('message ' + $i + ' ' + $padding); runDir = ''; sessionId = ''
        status = 'done'; ref = ''; sourceId = ('s:' + $i)
    }
    $null = $threadText.AppendLine((ConvertTo-Json -InputObject $line -Compress -Depth 5))
}
[IO.File]::WriteAllText((Join-Path $threadDir 'thread.jsonl'), $threadText.ToString(), (New-Object Text.UTF8Encoding($false)))
$eventText = New-Object Text.StringBuilder
for ($i = 1; $i -le 2000; $i++) {
    $line = [ordered]@{ seq = $i; utc = '2030-01-01T00:00:00Z'; actor = 'cli'; cmd = 'log'; text = ('event ' + $i) }
    $null = $eventText.AppendLine((ConvertTo-Json -InputObject $line -Compress -Depth 5))
}
[IO.File]::WriteAllText((Join-Path $timingRoot 'events.jsonl'), $eventText.ToString(), (New-Object Text.UTF8Encoding($false)))
Write-Host ('  timing fixture: thread=' + (Get-Item (Join-Path $threadDir 'thread.jsonl')).Length +
    ' bytes, events=' + (Get-Item (Join-Path $timingRoot 'events.jsonl')).Length + ' bytes')

$null = Invoke-OrchChatAskCommand -Tokens @('-Id', 'perf-1', '-Question', 'Ship it?', '-Options', 'Yes|No') -Root $timingRoot -Actor 'cli'
$watch = [Diagnostics.Stopwatch]::StartNew()
$null = Invoke-OrchServeChatAskAnswer @{ id = 'perf-1'; option = 'Yes' } $timingRoot
$watch.Stop()
$answerMs = $watch.Elapsed.TotalMilliseconds
Write-Host ('  timing Invoke-OrchServeChatAskAnswer (whole) = {0:N0} ms' -f $answerMs)

$null = Invoke-OrchChatAskCommand -Tokens @('-Id', 'perf-2', '-Question', 'Ship it?', '-Options', 'Yes|No') -Root $timingRoot -Actor 'cli'
$watch = [Diagnostics.Stopwatch]::StartNew(); $null = Get-OrchReadState $timingRoot; $watch.Stop()
$readStateMs = $watch.Elapsed.TotalMilliseconds
$watch = [Diagnostics.Stopwatch]::StartNew()
$perfSay = Invoke-UserSay (New-OrchServeParsed @() @{ words = 'Yes'; chat = 'decision:perf-2' }) $timingRoot 'user-dashboard'
$watch.Stop(); $userSayMs = $watch.Elapsed.TotalMilliseconds
$watch = [Diagnostics.Stopwatch]::StartNew()
$null = Invoke-DecideAnswer (New-OrchServeParsed @('perf-2') @{ userseq = [string]$perfSay.Data.seq }) $timingRoot 'user-dashboard'
$watch.Stop(); $decideMs = $watch.Elapsed.TotalMilliseconds
$watch = [Diagnostics.Stopwatch]::StartNew()
$null = Add-OrchThreadMessage -Root $timingRoot -Name 'grandplan' -From 'system' -Route 'ask-answer' `
    -Status 'done' -SourceId 'ask-answer:perf-2' -Text 'Answered: Yes' `
    -Extra @{ askAnswer = [ordered]@{ id = 'perf-2'; choice = 'Yes'; words = 'Yes'; via = 'button'; userSeq = [int]$perfSay.Data.seq } } -DedupeLast 400
$watch.Stop(); $appendMs = $watch.Elapsed.TotalMilliseconds
$watch = [Diagnostics.Stopwatch]::StartNew()
$null = Get-OrchServeThreadPayload -Root $timingRoot -Query @{ name = 'grandplan'; last = '80' }
$watch.Stop(); $threadColdMs = $watch.Elapsed.TotalMilliseconds
$watch = [Diagnostics.Stopwatch]::StartNew()
$null = Get-OrchServeThreadPayload -Root $timingRoot -Query @{ name = 'grandplan'; last = '80' }
$watch.Stop(); $threadWarmMs = $watch.Elapsed.TotalMilliseconds
Write-Host ('  timing steps: Get-OrchReadState={0:N0} ms, Invoke-UserSay={1:N0} ms, Invoke-DecideAnswer={2:N0} ms, Add-OrchThreadMessage(DedupeLast 400)={3:N0} ms' -f `
    $readStateMs, $userSayMs, $decideMs, $appendMs)
Write-Host ('  timing GET /api/thread last=80: cold={0:N0} ms, warm={1:N0} ms' -f $threadColdMs, $threadWarmMs)

# Loose bounds only: this is a regression tripwire, not the 1 s target.
Check 'the answer action completes within a loose 60 s bound' ($answerMs -lt 60000) "ms=$([int]$answerMs)"
Check 'the /api/thread payload completes within a loose 60 s bound' ($threadColdMs -lt 60000) "ms=$([int]$threadColdMs)"

Write-Host "chat ask: passes=$($script:passes) failures=$($script:failures). Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
