# OrchUsageReadSources.ps1 - per-source parsers and totals rebuilding for usage.

# Reads only the new complete lines. A file that shrank resets its cursor and aggregate;
# the last line without a newline is deliberately left for the next refresh. Bytes are
# pulled in one large FileStream block, decoded through a StreamReader, and split here so
# the cursor keeps an exact byte offset (a StreamReader over the live file would read ahead).
function Read-OrchUsageAppend {
    param([string] $Path, $FileRec, $Budget)
    $result = [pscustomobject]@{
        Lines = (New-Object 'System.Collections.Generic.List[string]')
        Bytes = [long]0; Reset = $false; More = $false
    }
    if (-not [IO.File]::Exists($Path)) { return $result }
    $length = ([IO.FileInfo]$Path).Length
    if ($length -lt [long]$FileRec.size) {
        $result.Reset = $true
        $FileRec.offset = [long]0
        $FileRec.ids = @()
    }
    if ($length -le [long]$FileRec.offset) {
        $FileRec.size = $length
        return $result
    }
    $available = $length - [long]$FileRec.offset
    if ([long]$Budget.Remaining -le 0) {
        $result.More = $true
        return $result
    }
    $take = $available
    if ($take -gt [long]$Budget.Remaining) { $take = [long]$Budget.Remaining }
    $bytes = New-Object byte[] ([int]$take)
    $read = 0
    $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $null = $fs.Seek([long]$FileRec.offset, [IO.SeekOrigin]::Begin)
        while ($read -lt $take) {
            $n = $fs.Read($bytes, $read, [int]($take - $read))
            if ($n -le 0) { break }
            $read += $n
        }
    } finally { $fs.Dispose() }
    $Budget.Remaining = [long]$Budget.Remaining - $read
    $result.Bytes = $read
    $lastLf = -1
    if ($read -gt 0) { $lastLf = [Array]::LastIndexOf($bytes, [byte]10) }
    if ($lastLf -lt 0) {
        # A single line larger than the budget: make no progress rather than parse half a line.
        $FileRec.size = $length
        $result.More = ($read -lt $available)
        return $result
    }
    $enc = New-Object Text.UTF8Encoding($false)
    $text = ''
    $ms = New-Object IO.MemoryStream($bytes, 0, ($lastLf + 1), $false)
    $sr = New-Object IO.StreamReader($ms, $enc, $false)
    try { $text = $sr.ReadToEnd() } finally { $sr.Dispose() }
    $start = 0
    while ($start -le $lastLf) {
        $idx = $text.IndexOf([char]10, $start)
        if ($idx -lt 0) { break }
        $len = $idx - $start
        if ($len -gt 0 -and $text[$idx - 1] -eq [char]13) { $len-- }
        if ($len -gt 0) { $result.Lines.Add($text.Substring($start, $len)) } else { $result.Lines.Add('') }
        $start = $idx + 1
    }
    $FileRec.offset = [long]$FileRec.offset + $lastLf + 1
    $FileRec.size = $length
    $result.More = (($lastLf + 1) -lt $available)
    return $result
}

# Fast readers for lines that pass the `"usage"` precheck. A regex over JSON can match a
# nested key with the same name (for example a tool result that quotes another transcript),
# so the usage object is anchored to the `"usage":{` that is a DIRECT member of the object
# opened by `"message":`. Balancing groups track brace depth while quoted strings are
# consumed atomically. The test-only unanchored form is the must-trip control.
function New-OrchUsageFastPatterns {
    param([bool] $Unanchored)
    $opts = [Text.RegularExpressions.RegexOptions]::Compiled
    $str = '"(?:[^"\\]|\\.)*"'
    $msgScan = '(?:' + $str + ')|(?<md>\{)|(?<-md>\})|[^{}"]'
    $bodyScan = '(?:' + $str + ')|(?<ud>\{)|(?<-ud>\})|[^{}"]'
    $body = '(?<u>(?:' + $bodyScan + ')*)(?(ud)(?!))'
    if ($Unanchored) {
        $usage = '"message":\{.*?"usage":\{' + $body + '\}'
    } else {
        # Consume through the message object's own closing brace so the tail starts at the
        # root metadata (nested diagnostics types are not mistaken for the root `type`).
        $usage = '"message":\{(?:' + $msgScan + ')*?(?(md)(?!))"usage":\{' + $body + '\}(?:' + $msgScan + ')*?(?(md)(?!))\}'
    }
    $runUsage = '"usage":\{' + $body + '\}'
    return [pscustomobject]@{
        Usage = (New-Object Text.RegularExpressions.Regex($usage, $opts))
        RunUsage = (New-Object Text.RegularExpressions.Regex($runUsage, $opts))
        Id = (New-Object Text.RegularExpressions.Regex('"id"\s*:\s*"((?:[^"\\]|\\.)*)"', $opts))
        Model = (New-Object Text.RegularExpressions.Regex('"model"\s*:\s*"((?:[^"\\]|\\.)*)"', $opts))
        Type = (New-Object Text.RegularExpressions.Regex('"type"\s*:\s*"((?:[^"\\]|\\.)*)"', $opts))
        Timestamp = (New-Object Text.RegularExpressions.Regex('"timestamp"\s*:\s*"((?:[^"\\]|\\.)*)"', $opts))
        Cwd = (New-Object Text.RegularExpressions.Regex('"cwd"\s*:\s*"((?:[^"\\]|\\.)*)"', $opts))
        Branch = (New-Object Text.RegularExpressions.Regex('"gitBranch"\s*:\s*"((?:[^"\\]|\\.)*)"', $opts))
        Input = (New-Object Text.RegularExpressions.Regex('"input_tokens"\s*:\s*(-?\d+)', $opts))
        CacheWrite = (New-Object Text.RegularExpressions.Regex('"cache_creation_input_tokens"\s*:\s*(-?\d+)', $opts))
        CacheRead = (New-Object Text.RegularExpressions.Regex('"cache_read_input_tokens"\s*:\s*(-?\d+)', $opts))
        Output = (New-Object Text.RegularExpressions.Regex('"output_tokens"\s*:\s*(-?\d+)', $opts))
        Thinking = (New-Object Text.RegularExpressions.Regex('"thinking_tokens"\s*:\s*(-?\d+)', $opts))
        RunInput = (New-Object Text.RegularExpressions.Regex('"inputTokens"\s*:\s*(-?\d+)', $opts))
        RunOutput = (New-Object Text.RegularExpressions.Regex('"outputTokens"\s*:\s*(-?\d+)', $opts))
        RunCacheRead = (New-Object Text.RegularExpressions.Regex('"cacheReadTokens"\s*:\s*(-?\d+)', $opts))
        RunCacheWrite = (New-Object Text.RegularExpressions.Regex('"cacheWriteTokens"\s*:\s*(-?\d+)', $opts))
        RunTotal = (New-Object Text.RegularExpressions.Regex('"totalTokens"\s*:\s*(-?\d+)', $opts))
    }
}

function ConvertFrom-OrchUsageJsonString {
    param([string] $Value)
    if ([string]::IsNullOrEmpty($Value)) { return '' }
    if ($Value.IndexOf('\') -lt 0) { return $Value }
    try { return [regex]::Unescape($Value) } catch { return $Value }
}

function Add-OrchUsageTranscriptFast {
    param($Rec, [string] $Line, $Patterns, $Seen, [bool] $NoDedupe, $Contrib = $null)
    $um = $Patterns.Usage.Match($Line)
    if (-not $um.Success) { return $false }
    $msgIndex = $um.Index
    $usageIndex = $um.Groups['u'].Index
    $m = $Patterns.Id.Match($Line, $msgIndex, ($usageIndex - $msgIndex))
    if (-not $m.Success) { return $false }
    $id = $m.Groups[1].Value
    if ($id.Length -eq 0) { return $false }
    if ($id.IndexOf('\') -ge 0) { $id = ConvertFrom-OrchUsageJsonString $id }
    # message.model sits inside the same message object as id/usage; read it from that
    # range so a model named inside a quoted tool result cannot price the wrong row.
    $model = ''
    $m = $Patterns.Model.Match($Line, $msgIndex, ($usageIndex - $msgIndex))
    if ($m.Success) { $model = $m.Groups[1].Value }
    if ($model.IndexOf('\') -ge 0) { $model = ConvertFrom-OrchUsageJsonString $model }
    $u = $um.Groups['u'].Value
    $m = $Patterns.Input.Match($u)
    if (-not $m.Success) { return $false }
    $inTok = [long]$m.Groups[1].Value
    $m = $Patterns.CacheWrite.Match($u)
    if (-not $m.Success) { return $false }
    $cwTok = [long]$m.Groups[1].Value
    $m = $Patterns.CacheRead.Match($u)
    if (-not $m.Success) { return $false }
    $crTok = [long]$m.Groups[1].Value
    $m = $Patterns.Output.Match($u)
    if (-not $m.Success) { return $false }
    $outTok = [long]$m.Groups[1].Value
    $thinkTok = [long]0
    $m = $Patterns.Thinking.Match($u)
    if ($m.Success) { $thinkTok = [long]$m.Groups[1].Value }
    $tailStart = $um.Index + $um.Length
    $m = $Patterns.Type.Match($Line, $tailStart)
    if (-not $m.Success -and $msgIndex -gt 0) { $m = $Patterns.Type.Match($Line, 0, $msgIndex) }
    if (-not $m.Success) { return $false }
    $type = $m.Groups[1].Value
    $stamp = ''
    $m = $Patterns.Timestamp.Match($Line, $tailStart)
    if (-not $m.Success -and $msgIndex -gt 0) { $m = $Patterns.Timestamp.Match($Line, 0, $msgIndex) }
    if ($m.Success) { $stamp = $m.Groups[1].Value }
    $cwd = ''
    $m = $Patterns.Cwd.Match($Line, $tailStart)
    if (-not $m.Success -and $msgIndex -gt 0) { $m = $Patterns.Cwd.Match($Line, 0, $msgIndex) }
    if ($m.Success) { $cwd = $m.Groups[1].Value }
    $branch = ''
    $m = $Patterns.Branch.Match($Line, $tailStart)
    if (-not $m.Success -and $msgIndex -gt 0) { $m = $Patterns.Branch.Match($Line, 0, $msgIndex) }
    if ($m.Success) { $branch = $m.Groups[1].Value }
    if ($cwd.IndexOf('\') -ge 0) { $cwd = ConvertFrom-OrchUsageJsonString $cwd }
    if ($branch.IndexOf('\') -ge 0) { $branch = ConvertFrom-OrchUsageJsonString $branch }
    if ($stamp.IndexOf('\') -ge 0) { $stamp = ConvertFrom-OrchUsageJsonString $stamp }
    Add-OrchUsageTranscriptFields $Rec $type $id $stamp $cwd $branch $inTok $cwTok $crTok $outTok $thinkTok $Seen $NoDedupe $true $Contrib $model
    return $true
}

function Add-OrchUsageRunFast {
    param($Rec, [string] $Line, $Patterns, [string] $Hour = '')
    $um = $Patterns.RunUsage.Match($Line)
    if (-not $um.Success) { return $false }
    $u = $um.Groups['u'].Value
    $m = $Patterns.RunInput.Match($u)
    if (-not $m.Success) { return $false }
    $inTok = [long]$m.Groups[1].Value
    $m = $Patterns.RunOutput.Match($u)
    if (-not $m.Success) { return $false }
    $outTok = [long]$m.Groups[1].Value
    $m = $Patterns.RunCacheRead.Match($u)
    if (-not $m.Success) { return $false }
    $crTok = [long]$m.Groups[1].Value
    $m = $Patterns.RunCacheWrite.Match($u)
    if (-not $m.Success) { return $false }
    $cwTok = [long]$m.Groups[1].Value
    $m = $Patterns.RunTotal.Match($u)
    if (-not $m.Success) { return $false }
    $totTok = [long]$m.Groups[1].Value
    $Rec.run.input = [long]$Rec.run.input + $inTok
    $Rec.run.output = [long]$Rec.run.output + $outTok
    $Rec.run.cacheRead = [long]$Rec.run.cacheRead + $crTok
    $Rec.run.cacheWrite = [long]$Rec.run.cacheWrite + $cwTok
    $Rec.run.total = [long]$Rec.run.total + $totTok
    $Rec.run.steps = [long]$Rec.run.steps + 1
    # events.ndjson carries no per-step timestamp. Attribute a step to its run's start
    # hour (the only real time we have) rather than inventing an hour.
    if (-not [string]::IsNullOrWhiteSpace($Hour)) {
        if (-not $Rec.run.hours.ContainsKey($Hour)) {
            $Rec.run.hours[$Hour] = @{ messages = [long]0; input = [long]0; cacheWrite = [long]0; cacheRead = [long]0; output = [long]0 }
        }
        $Rec.run.hours[$Hour].messages = [long]$Rec.run.hours[$Hour].messages + 1
        $Rec.run.hours[$Hour].input = [long]$Rec.run.hours[$Hour].input + $inTok
        $Rec.run.hours[$Hour].output = [long]$Rec.run.hours[$Hour].output + $outTok
        $Rec.run.hours[$Hour].cacheRead = [long]$Rec.run.hours[$Hour].cacheRead + $crTok
        $Rec.run.hours[$Hour].cacheWrite = [long]$Rec.run.hours[$Hour].cacheWrite + $cwTok
    }
    return $true
}

# Shared by the fast path and the ConvertFrom-Json fallback so both tally identically.
function Add-OrchUsageTranscriptFields {
    param($Rec, [string] $Type, [string] $Id, [string] $Stamp, [string] $Cwd, [string] $Branch,
        [long] $InTok, [long] $CwTok, [long] $CrTok, [long] $OutTok, [long] $ThinkTok,
        $Seen, [bool] $NoDedupe, [bool] $HasUsage = $true, $Contrib = $null, [string] $Model = '')
    $when = [DateTime]::UtcNow
    if (-not [string]::IsNullOrWhiteSpace($Stamp)) {
        try {
            $when = [DateTime]::Parse($Stamp, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind)
            $Stamp = Get-OrchUsageUtcStamp $when
            if ([string]::IsNullOrWhiteSpace([string]$Rec.agg.first) -or $Stamp -lt [string]$Rec.agg.first) {
                $Rec.agg.first = $Stamp
            }
            if ([string]::IsNullOrWhiteSpace([string]$Rec.agg.last) -or $Stamp -gt [string]$Rec.agg.last) {
                $Rec.agg.last = $Stamp
            }
        } catch { $Stamp = '' }
    }
    if (-not [string]::IsNullOrWhiteSpace($Cwd) -and [string]::IsNullOrWhiteSpace([string]$Rec.agg.cwd)) {
        $Rec.agg.cwd = $Cwd
    }
    if (-not [string]::IsNullOrWhiteSpace($Branch) -and [string]::IsNullOrWhiteSpace([string]$Rec.agg.branch)) {
        $Rec.agg.branch = $Branch
    }
    if (-not $HasUsage -or $Type -ne 'assistant') { return }
    if (-not [string]::IsNullOrWhiteSpace($Id)) {
        # A forked or continued chat copies the earlier messages into its new transcript,
        # so the same message.id can sit in two files. One global hash set keeps a message
        # in the first transcript it is read from and counts it exactly once.
        $key = Get-OrchUsageIdHash $Id
        if (-not $NoDedupe -and $Seen.Contains($key)) { return }
        if (-not $Seen.Contains($key)) {
            $null = $Seen.Add($key)
            if ($null -ne $Contrib) { $null = $Contrib.Add($key) }
        }
    }
    $Rec.agg.messages = [long]$Rec.agg.messages + 1
    $Rec.agg.input = [long]$Rec.agg.input + $InTok
    $Rec.agg.cacheWrite = [long]$Rec.agg.cacheWrite + $CwTok
    $Rec.agg.cacheRead = [long]$Rec.agg.cacheRead + $CrTok
    $Rec.agg.output = [long]$Rec.agg.output + $OutTok
    $Rec.agg.thinking = [long]$Rec.agg.thinking + $ThinkTok
    $day = $when.ToLocalTime().ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    if (-not $Rec.agg.days.ContainsKey($day)) {
        $Rec.agg.days[$day] = @{
            messages = [long]0; input = [long]0; cacheWrite = [long]0; cacheRead = [long]0
            output = [long]0; thinking = [long]0
        }
    }
    $d = $Rec.agg.days[$day]
    $d.messages = [long]$d.messages + 1
    $d.input = [long]$d.input + $InTok
    $d.cacheWrite = [long]$d.cacheWrite + $CwTok
    $d.cacheRead = [long]$d.cacheRead + $CrTok
    $d.output = [long]$d.output + $OutTok
    $d.thinking = [long]$d.thinking + $ThinkTok
    $hour = $when.ToLocalTime().ToString('yyyy-MM-ddTHH', [Globalization.CultureInfo]::InvariantCulture)
    if (-not $Rec.agg.hours.ContainsKey($hour)) {
        $Rec.agg.hours[$hour] = @{
            messages = [long]0; input = [long]0; cacheWrite = [long]0; cacheRead = [long]0; output = [long]0
        }
    }
    $h = $Rec.agg.hours[$hour]
    $h.messages = [long]$h.messages + 1
    $h.input = [long]$h.input + $InTok
    $h.cacheWrite = [long]$h.cacheWrite + $CwTok
    $h.cacheRead = [long]$h.cacheRead + $CrTok
    $h.output = [long]$h.output + $OutTok
    $modelName = $Model
    if ([string]::IsNullOrWhiteSpace($modelName)) { $modelName = 'unknown' }
    $dmKey = $day + '|' + $modelName
    if (-not $Rec.agg.dayModels.ContainsKey($dmKey)) {
        $Rec.agg.dayModels[$dmKey] = @{
            messages = [long]0; input = [long]0; cacheWrite = [long]0; cacheRead = [long]0; output = [long]0
        }
    }
    $dm = $Rec.agg.dayModels[$dmKey]
    $dm.messages = [long]$dm.messages + 1
    $dm.input = [long]$dm.input + $InTok
    $dm.cacheWrite = [long]$dm.cacheWrite + $CwTok
    $dm.cacheRead = [long]$dm.cacheRead + $CrTok
    $dm.output = [long]$dm.output + $OutTok
}

function Add-OrchUsageTranscriptLine {
    param($Rec, $Obj, $Seen, [bool] $NoDedupe, $Contrib = $null)
    if ($null -eq $Obj) { return }
    $type = ''
    if (Test-OrchProp $Obj 'type') { $type = [string]$Obj.type }
    $stamp = ''
    if (Test-OrchProp $Obj 'timestamp') { $stamp = [string]$Obj.timestamp }
    $cwd = ''
    if (Test-OrchProp $Obj 'cwd') { $cwd = [string]$Obj.cwd }
    $branch = ''
    if (Test-OrchProp $Obj 'gitBranch') { $branch = [string]$Obj.gitBranch }
    $id = ''
    $model = ''
    $hasUsage = $false
    $inTok = [long]0; $cwTok = [long]0; $crTok = [long]0; $outTok = [long]0; $thinkTok = [long]0
    if ($type -eq 'assistant' -and (Test-OrchProp $Obj 'message')) {
        $message = $Obj.message
        if ($null -ne $message -and (Test-OrchProp $message 'model')) { $model = [string]$message.model }
        if ($null -ne $message -and (Test-OrchProp $message 'usage')) {
            $hasUsage = $true
            if (Test-OrchProp $message 'id') { $id = [string]$message.id }
            $u = $message.usage
            $inTok = Get-OrchUsageLong $u.input_tokens
            $cwTok = Get-OrchUsageLong $u.cache_creation_input_tokens
            $crTok = Get-OrchUsageLong $u.cache_read_input_tokens
            $outTok = Get-OrchUsageLong $u.output_tokens
            if (Test-OrchProp $u 'output_tokens_details') {
                $thinkTok = Get-OrchUsageLong $u.output_tokens_details.thinking_tokens
            }
        }
    }
    Add-OrchUsageTranscriptFields $Rec $type $id $stamp $cwd $branch `
        $inTok $cwTok $crTok $outTok $thinkTok $Seen $NoDedupe $hasUsage $Contrib $model
}

function Add-OrchUsageRunLine {
    param($Rec, $Obj, [string] $Hour = '')
    if ($null -eq $Obj -or -not (Test-OrchProp $Obj 'usage')) { return }
    $u = $Obj.usage
    $inTok = Get-OrchUsageLong $u.inputTokens
    $outTok = Get-OrchUsageLong $u.outputTokens
    $crTok = Get-OrchUsageLong $u.cacheReadTokens
    $cwTok = Get-OrchUsageLong $u.cacheWriteTokens
    $totTok = Get-OrchUsageLong $u.totalTokens
    # Observed on real runs: each event is a per-step report, not a running total.
    # 25826+5760+69=31655, 989+31616+135=32740, 142+32640+157=32939. Sum the steps.
    $Rec.run.input = [long]$Rec.run.input + $inTok
    $Rec.run.output = [long]$Rec.run.output + $outTok
    $Rec.run.cacheRead = [long]$Rec.run.cacheRead + $crTok
    $Rec.run.cacheWrite = [long]$Rec.run.cacheWrite + $cwTok
    $Rec.run.total = [long]$Rec.run.total + $totTok
    $Rec.run.steps = [long]$Rec.run.steps + 1
    if (-not [string]::IsNullOrWhiteSpace($Hour)) {
        if (-not $Rec.run.hours.ContainsKey($Hour)) {
            $Rec.run.hours[$Hour] = @{ messages = [long]0; input = [long]0; cacheWrite = [long]0; cacheRead = [long]0; output = [long]0 }
        }
        $h = $Rec.run.hours[$Hour]
        $h.messages = [long]$h.messages + 1
        $h.input = [long]$h.input + $inTok
        $h.output = [long]$h.output + $outTok
        $h.cacheRead = [long]$h.cacheRead + $crTok
        $h.cacheWrite = [long]$h.cacheWrite + $cwTok
    }
}

