# OrchDispatchCommands.ps1 - `orch dispatch suggest|send|compare|history`.
# Windows PowerShell 5.1 only.
# suggest/history write nothing; send writes only inside Send-OrchDispatch.
# The compare CLI lives in OrchDispatchCompare.ps1 (same -Parsed/-Root shape); this file
# only supplies a guarded stub so a missing compare file fails with a clear refusal.
# `orch dispatch compare -Rebuild` rebuilds the summary from existing per-task files and
# makes no ranker call; it takes neither -Tasks nor -Max.

function Get-OrchDispatchCommandField {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $prop = $Object.PSObject.Properties[$Name]
    if ($null -ne $prop) { return $prop.Value }
    return $Default
}

function Set-OrchDispatchCommandField {
    param($Object, [string] $Name, $Value)
    if ($null -eq $Object) { return }
    if ($Object -is [System.Collections.IDictionary]) { $Object[$Name] = $Value; return }
    $null = $Object | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
}

function Get-OrchDispatchCommandName {
    param($Value)
    if ($null -eq $Value) { return '' }
    if ($Value -is [string]) { return $Value }
    $name = [string](Get-OrchDispatchCommandField $Value 'name' '')
    if (-not [string]::IsNullOrWhiteSpace($name)) { return $name }
    return [string]$Value
}

function Get-OrchDispatchCommandTargetProfile {
    param($Match)
    $target = Get-OrchDispatchCommandField $Match 'target'
    if ($null -ne $target -and $target -isnot [string]) { return $target }
    foreach ($name in @('targetProfile', 'profile')) {
        $candidate = Get-OrchDispatchCommandField $Match $name
        if ($null -ne $candidate -and $candidate -isnot [string]) { return $candidate }
    }
    return $null
}

function Format-OrchDispatchCommandNumber {
    param($Value)
    if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { return '0' }
    $number = 0.0
    if ([double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) {
        if ($number -eq [math]::Floor($number)) {
            return ([long]$number).ToString([Globalization.CultureInfo]::InvariantCulture)
        }
        return $number.ToString('0.##', [Globalization.CultureInfo]::InvariantCulture)
    }
    return [string]$Value
}

function Format-OrchDispatchCommandOneLine {
    param($Value)
    if ($null -eq $Value) { return '' }
    return ([regex]::Replace([string]$Value, '\s+', ' ')).Trim()
}

function Format-OrchDispatchMatchText {
    param($Match, [string] $Task)
    $lines = @('dispatch suggest')
    $lines += ('task: ' + (Format-OrchDispatchCommandOneLine $Task))

    $profile = Get-OrchDispatchCommandTargetProfile $Match
    $target = Get-OrchDispatchCommandField $Match 'target'
    $name = Get-OrchDispatchCommandName $target
    if ([string]::IsNullOrWhiteSpace($name)) { $name = '(none)' }
    $carrier = [string](Get-OrchDispatchCommandField $profile 'carrier' '')
    if ([string]::IsNullOrWhiteSpace($carrier)) { $carrier = [string](Get-OrchDispatchCommandField $Match 'carrier' '') }
    if ([string]::IsNullOrWhiteSpace($carrier)) { $carrier = '-' }
    $state = [string](Get-OrchDispatchCommandField $profile 'state' '')
    if ([string]::IsNullOrWhiteSpace($state)) { $state = [string](Get-OrchDispatchCommandField $Match 'state' '') }
    if ([string]::IsNullOrWhiteSpace($state)) { $state = '-' }
    $lines += "target: $name ($carrier, $state)"
    $lines += ('score: ' + (Format-OrchDispatchCommandNumber (Get-OrchDispatchCommandField $Match 'score' 0)))

    $reason = Format-OrchDispatchCommandOneLine (Get-OrchDispatchCommandField $Match 'reason' '')
    if ([string]::IsNullOrWhiteSpace($reason)) { $reason = '-' }
    $lines += "reason: $reason"

    $runner = Get-OrchDispatchCommandField $Match 'runnerUp'
    $runnerName = Get-OrchDispatchCommandName $runner
    if ([string]::IsNullOrWhiteSpace($runnerName)) { $runnerName = '(none)' }
    $runnerScore = Get-OrchDispatchCommandField $Match 'runnerUpScore'
    if ($null -eq $runnerScore -and $null -ne $runner -and $runner -isnot [string]) {
        $runnerScore = Get-OrchDispatchCommandField $runner 'score' 0
    }
    $lines += "runner-up: $runnerName score=$(Format-OrchDispatchCommandNumber $runnerScore)"

    $decision = [string](Get-OrchDispatchCommandField $Match 'decision' '')
    if ([string]::IsNullOrWhiteSpace($decision)) { $decision = '-' }
    $lines += "decision: $decision"

    $ranker = [string](Get-OrchDispatchCommandField $Match 'rankedBy' '')
    if ([string]::IsNullOrWhiteSpace($ranker)) { $ranker = [string](Get-OrchDispatchCommandField $Match 'ranker' '') }
    if ([string]::IsNullOrWhiteSpace($ranker)) { $ranker = 'code' }
    $lines += "ranker: $ranker"

    $lines += 'candidates:'
    $candidates = @(Get-OrchDispatchCommandField $Match 'candidates' @())
    if ($candidates.Count -eq 0) { $candidates = @(Get-OrchDispatchCommandField $Match 'codeTop5' @()) }
    $count = 0
    foreach ($candidate in $candidates) {
        if ($count -ge 5) { break }
        $count++
        $candidateName = Get-OrchDispatchCommandName $candidate
        if ([string]::IsNullOrWhiteSpace($candidateName)) { $candidateName = '(none)' }
        $candidateDecision = [string](Get-OrchDispatchCommandField $candidate 'decision' '')
        if ([string]::IsNullOrWhiteSpace($candidateDecision) -and $candidateName -eq $name) {
            $candidateDecision = $decision
        }
        if ([string]::IsNullOrWhiteSpace($candidateDecision)) { $candidateDecision = '-' }
        $candidateScore = Format-OrchDispatchCommandNumber (Get-OrchDispatchCommandField $candidate 'score' 0)
        $lines += "  $candidateName score=$candidateScore $candidateDecision"
    }
    return $lines
}

function Add-OrchDispatchCommandFileValues {
    param($List, $Seen, [string] $Raw)
    foreach ($part in ($Raw -split '[,;]')) {
        $value = $part.Trim().Trim('"').Trim("'")
        if ([string]::IsNullOrWhiteSpace($value)) { continue }
        if ($Seen.Add($value)) { $List.Add($value) }
    }
}

function Get-OrchDispatchCommandFiles {
    param($Parsed)
    $out = New-Object 'System.Collections.Generic.List[string]'
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    if ($null -ne $Parsed) {
        if ($null -ne $Parsed.Options -and $Parsed.Options.ContainsKey('files')) {
            foreach ($raw in @($Parsed.Options['files'])) {
                Add-OrchDispatchCommandFileValues $out $seen ([string]$raw)
            }
        }
        if ($null -ne $Parsed.Positionals) {
            foreach ($positional in @($Parsed.Positionals)) {
                Add-OrchDispatchCommandFileValues $out $seen ([string]$positional)
            }
        }
    }
    return @($out.ToArray())
}

# ConvertTo-OrchArgs keeps only the last of a repeated option. Fold repeated -Files
# values into one option first, so `-Files a -Files b` and `-Files a,b` both survive.
function Merge-OrchDispatchCommandFileTokens {
    param([string[]] $Tokens)
    if ($null -eq $Tokens -or $Tokens.Count -eq 0) { return @() }
    $out = New-Object 'System.Collections.Generic.List[string]'
    $files = New-Object 'System.Collections.Generic.List[string]'
    $i = 0
    while ($i -lt $Tokens.Count) {
        $token = [string]$Tokens[$i]
        if ($token -match '^-files$' -and ($i + 1) -lt $Tokens.Count) {
            $files.Add([string]$Tokens[$i + 1])
            $i += 2
            continue
        }
        $out.Add($token)
        $i++
    }
    if ($files.Count -gt 0) {
        $out.Insert(0, '-Files')
        $out.Insert(1, ($files -join ','))
    }
    return @($out.ToArray())
}

function Get-OrchDispatchCommandCandidates {
    param($Match)
    $targetName = Get-OrchDispatchCommandName (Get-OrchDispatchCommandField $Match 'target')
    $decision = [string](Get-OrchDispatchCommandField $Match 'decision' '')
    $out = @()
    $candidates = @(Get-OrchDispatchCommandField $Match 'candidates' @())
    if ($candidates.Count -eq 0) { $candidates = @(Get-OrchDispatchCommandField $Match 'codeTop5' @()) }
    foreach ($candidate in $candidates) {
        $name = Get-OrchDispatchCommandName $candidate
        $candidateDecision = [string](Get-OrchDispatchCommandField $candidate 'decision' '')
        if ([string]::IsNullOrWhiteSpace($candidateDecision) -and $name -eq $targetName) {
            $candidateDecision = $decision
        }
        $out += [ordered]@{
            name = $name
            score = (Get-OrchDispatchCommandField $candidate 'score' 0)
            reason = [string](Get-OrchDispatchCommandField $candidate 'reason' '')
            decision = $candidateDecision
        }
    }
    return @($out)
}

function Invoke-OrchDispatchSuggest {
    param($Parsed, [string] $Root)
    $task = [string](Get-OrchOpt $Parsed 'task')
    if ([string]::IsNullOrWhiteSpace($task)) {
        Throw-Orch 3 'usage: dispatch suggest needs -Task <text>'
    }
    $files = @(Get-OrchDispatchCommandFiles $Parsed)
    $config = Get-OrchDispatchConfig -Root $Root
    $find = @{ Task = $task; Root = $Root; Config = $config }
    if ($files.Count -gt 0) { $find.Files = $files }
    $handoffRoot = Get-OrchOpt $Parsed 'handoffroot'
    if (-not [string]::IsNullOrWhiteSpace($handoffRoot)) { $find.HandoffRoot = $handoffRoot }
    $match = Find-OrchDispatchTarget @find
    # The matcher returns the target by name. Resolve needs the profile facts (carrier,
    # state, session), and the text needs carrier/state. Read the profiles once, read-only;
    # never write anything for suggest.
    if ($null -ne $match -and $null -eq (Get-OrchDispatchCommandTargetProfile $match)) {
        $targetName = Get-OrchDispatchCommandName (Get-OrchDispatchCommandField $match 'target')
        if (-not [string]::IsNullOrWhiteSpace($targetName) -and
            (Test-Path function:Get-OrchDispatchProfiles)) {
            try {
                $profileArgs = @{ Root = $Root }
                if (-not [string]::IsNullOrWhiteSpace($handoffRoot)) { $profileArgs.HandoffRoot = $handoffRoot }
                $profiles = @(Get-OrchDispatchProfiles @profileArgs)
                $targetProfile = $null
                foreach ($profile in $profiles) {
                    if ((Get-OrchDispatchCommandName $profile) -ieq $targetName) { $targetProfile = $profile; break }
                }
                if ($null -ne $targetProfile) {
                    Set-OrchDispatchCommandField $match 'targetProfile' $targetProfile
                    Set-OrchDispatchCommandField $match 'target' $targetProfile
                }
            } catch { }
        }
    }
    $match = Resolve-OrchDispatchDecision -Match $match -Config $config -Root $Root
    $lines = Format-OrchDispatchMatchText -Match $match -Task $task
    $data = [ordered]@{
        target = (Get-OrchDispatchCommandName (Get-OrchDispatchCommandField $match 'target'))
        score = (Get-OrchDispatchCommandField $match 'score' 0)
        reason = [string](Get-OrchDispatchCommandField $match 'reason' '')
        runnerUp = (Get-OrchDispatchCommandName (Get-OrchDispatchCommandField $match 'runnerUp'))
        decision = [string](Get-OrchDispatchCommandField $match 'decision' '')
        candidates = @(Get-OrchDispatchCommandCandidates $match)
    }
    return (New-OrchOutput $lines $data)
}

function Invoke-OrchDispatchSend {
    param($Parsed, [string] $Root, [string] $Actor)
    $task = [string](Get-OrchOpt $Parsed 'task')
    if ([string]::IsNullOrWhiteSpace($task)) {
        Throw-Orch 3 'usage: dispatch send needs -Task <text>'
    }
    $rawSeq = Get-OrchOpt $Parsed 'userseq'
    $userSeq = 0
    if ($null -eq $rawSeq -or -not [int]::TryParse($rawSeq, [ref]$userSeq) -or $userSeq -lt 1) {
        Throw-Orch 3 'usage: dispatch send needs -UserSeq <user.say seq>'
    }
    $files = @(Get-OrchDispatchCommandFiles $Parsed)
    $actorName = [string]$Actor
    if ([string]::IsNullOrWhiteSpace($actorName)) { $actorName = [string](Get-OrchOpt $Parsed 'actor') }
    if ([string]::IsNullOrWhiteSpace($actorName)) { $actorName = 'cli' }
    $decision = [string](Get-OrchOpt $Parsed 'decision')

    $send = @{ Root = $Root; Task = $task; UserSeq = $userSeq; Actor = $actorName }
    if ($files.Count -gt 0) { $send.Files = $files }
    $target = [string](Get-OrchOpt $Parsed 'target')
    $command = Get-Command Send-OrchDispatch -ErrorAction SilentlyContinue
    if ($null -ne $command) {
        if (-not [string]::IsNullOrWhiteSpace($target) -and $command.Parameters.ContainsKey('Target')) { $send.Target = $target }
        if (-not [string]::IsNullOrWhiteSpace($decision) -and $command.Parameters.ContainsKey('Decision')) { $send.Decision = $decision }
    }
    $result = Send-OrchDispatch @send

    $status = [string](Get-OrchDispatchCommandField $result 'status' '')
    if ([string]::IsNullOrWhiteSpace($status)) {
        if ([bool](Get-OrchDispatchCommandField $result 'ok' $false)) { $status = 'sent' } else { $status = 'failed' }
    }
    $id = [string](Get-OrchDispatchCommandField $result 'id' '')
    if ([string]::IsNullOrWhiteSpace($id)) { $id = '-' }
    $targetName = Get-OrchDispatchCommandName (Get-OrchDispatchCommandField $result 'target')
    if ([string]::IsNullOrWhiteSpace($targetName)) { $targetName = '-' }
    $resultDecision = [string](Get-OrchDispatchCommandField $result 'decision' '')
    if ([string]::IsNullOrWhiteSpace($resultDecision)) { $resultDecision = '-' }
    $processId = Get-OrchDispatchCommandField $result 'pid'
    $pidText = '-'
    if ($null -ne $processId -and [int]$processId -gt 0) { $pidText = [string]$processId }
    $runDir = [string](Get-OrchDispatchCommandField $result 'runDir' '')
    if ([string]::IsNullOrWhiteSpace($runDir)) { $runDir = '-' }
    $mailId = [string](Get-OrchDispatchCommandField $result 'mailId' '')
    if ([string]::IsNullOrWhiteSpace($mailId)) { $mailId = '-' }
    $messageId = [string](Get-OrchDispatchCommandField $result 'messageId' '')
    if ([string]::IsNullOrWhiteSpace($messageId)) { $messageId = '-' }
    $line = "dispatch $status id=$id target=$targetName decision=$resultDecision pid=$pidText run=$runDir mail=$mailId message=$messageId"
    return (New-OrchOutput $line $result)
}

function Invoke-OrchDispatchCompareCommand {
    param($Parsed, [string] $Root)
    $rebuild = [string](Get-OrchOpt $Parsed 'rebuild')
    $isRebuild = (-not [string]::IsNullOrWhiteSpace($rebuild) -and $rebuild -ine 'false' -and $rebuild -ne '0')
    if (-not $isRebuild) {
        $tasks = [string](Get-OrchOpt $Parsed 'tasks')
        if ([string]::IsNullOrWhiteSpace($tasks)) {
            Throw-Orch 3 'usage: dispatch compare needs -Tasks <file>'
        }
        $max = 20
        $rawMax = Get-OrchOpt $Parsed 'max'
        if (-not [string]::IsNullOrWhiteSpace($rawMax)) {
            if (-not [int]::TryParse($rawMax, [ref]$max) -or $max -lt 1 -or $max -gt 20) {
                Throw-Orch 3 'usage: dispatch compare -Max must be 1..20'
            }
        }
    }
    foreach ($name in @('Invoke-OrchDispatchCompare', 'Invoke-OrchDispatchCompareRun', 'Invoke-OrchDispatchCompareCore')) {
        $command = Get-Command $name -ErrorAction SilentlyContinue
        if ($null -eq $command) { continue }
        # Skip this file's own bridging stub; it calls back into this helper.
        if ($name -eq 'Invoke-OrchDispatchCompare' -and ([string]$command.Definition) -match 'Invoke-OrchDispatchCompareCommand') { continue }
        return (& $name -Parsed $Parsed -Root $Root)
    }
    Throw-Orch 2 'compare: OrchDispatchCompare.ps1 is not loaded'
}

function Invoke-OrchDispatchHistory {
    param($Parsed, [string] $Root)
    $max = 0
    $rawMax = Get-OrchOpt $Parsed 'max'
    if (-not [string]::IsNullOrWhiteSpace($rawMax)) {
        if (-not [int]::TryParse($rawMax, [ref]$max) -or $max -lt 1) {
            Throw-Orch 3 'usage: dispatch history -Max must be a positive integer'
        }
    }
    $records = @(Get-OrchDispatchRecords -Root $Root)
    $rows = @()
    foreach ($record in $records) {
        $whenText = [string](Get-OrchDispatchCommandField $record 'createdUtc' '')
        if ([string]::IsNullOrWhiteSpace($whenText)) { $whenText = [string](Get-OrchDispatchCommandField $record 'utc' '') }
        if ([string]::IsNullOrWhiteSpace($whenText)) { $whenText = [string](Get-OrchDispatchCommandField $record 'at' '') }
        $when = [DateTime]::MinValue
        if (-not [string]::IsNullOrWhiteSpace($whenText)) {
            try {
                $when = [DateTime]::Parse($whenText, [Globalization.CultureInfo]::InvariantCulture,
                    [Globalization.DateTimeStyles]::RoundtripKind)
            } catch { $when = [DateTime]::MinValue }
        }
        $id = [string](Get-OrchDispatchCommandField $record 'id' '')
        if ([string]::IsNullOrWhiteSpace($id)) {
            $path = [string](Get-OrchDispatchCommandField $record 'path' '')
            if (-not [string]::IsNullOrWhiteSpace($path)) { $id = [IO.Path]::GetFileNameWithoutExtension($path) }
        }
        $rows += [pscustomobject]@{ Record = $record; When = $when; Id = $id; WhenText = $whenText }
    }
    $rows = @($rows | Sort-Object -Property @{ Expression = { $_.When }; Descending = $true },
        @{ Expression = { $_.Id }; Descending = $true })
    if ($max -gt 0 -and $rows.Count -gt $max) { $rows = @($rows[0..($max - 1)]) }

    $lines = @()
    if ($rows.Count -eq 0) { $lines += '(no dispatch records)' }
    foreach ($row in $rows) {
        $record = $row.Record
        $target = Get-OrchDispatchCommandName (Get-OrchDispatchCommandField $record 'target')
        if ([string]::IsNullOrWhiteSpace($target)) { $target = '-' }
        $decision = [string](Get-OrchDispatchCommandField $record 'decision' '')
        if ([string]::IsNullOrWhiteSpace($decision)) { $decision = '-' }
        $state = [string](Get-OrchDispatchCommandField $record 'state' '')
        if ([string]::IsNullOrWhiteSpace($state)) { $state = [string](Get-OrchDispatchCommandField $record 'status' '') }
        if ([string]::IsNullOrWhiteSpace($state)) { $state = '-' }
        $line = "id=$($row.Id) utc=$($row.WhenText) target=$target decision=$decision score=$(Format-OrchDispatchCommandNumber (Get-OrchDispatchCommandField $record 'score' 0)) status=$state"
        $lines += $line
    }
    return (New-OrchOutput $lines ([ordered]@{ records = @($rows | ForEach-Object { $_.Record }) }))
}

function Invoke-OrchDispatchCommandNew {
    param([string] $Verb, [string[]] $Tokens, [string] $Root, [string] $Actor)
    $name = ([string]$Verb).ToLowerInvariant()
    if ($name -eq 'list' -or $name -eq 'take') {
        if (Test-Path function:Invoke-OrchDispatchCommand) {
            return (Invoke-OrchDispatchCommand -Verb $Verb -Tokens $Tokens -Root $Root -Actor $Actor)
        }
        Throw-Orch 3 "usage: unknown dispatch command '$Verb'"
    }
    $parsed = ConvertTo-OrchArgs (Merge-OrchDispatchCommandFileTokens $Tokens)
    switch ($name) {
        'suggest' { return (Invoke-OrchDispatchSuggest $parsed $Root) }
        'send' { return (Invoke-OrchDispatchSend $parsed $Root $Actor) }
        'compare' { return (Invoke-OrchDispatchCompare $parsed $Root) }
        'history' { return (Invoke-OrchDispatchHistory $parsed $Root) }
        default { Throw-Orch 3 "usage: unknown dispatch command '$Verb'" }
    }
}

# Unit D owns Invoke-OrchDispatchCompare. Only define a guarded stub when that file is
# not loaded yet; if it is dot-sourced later it replaces this function.
if (-not (Test-Path function:Invoke-OrchDispatchCompare)) {
    function Invoke-OrchDispatchCompare {
        param($Parsed, [string] $Root)
        return (Invoke-OrchDispatchCompareCommand $Parsed $Root)
    }
}
