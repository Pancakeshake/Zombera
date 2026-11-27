# OrchCodexUsage.ps1 - incremental, prompt-free Codex token snapshots and day deltas.

$script:OrchCodexUsageDefaultRoot = 'C:\Users\codyc\.codex\sessions'
$script:OrchCodexUsageBudgetBytes = [long](512 * 1024 * 1024)
$script:OrchCodexUsageFileSliceBytes = [long](32 * 1024 * 1024)
$script:OrchCodexUsageMaxLineBytes = [int](32 * 1024 * 1024)
$script:OrchCodexUsageStateMaxBytes = [long](64 * 1024 * 1024)
$script:OrchCodexUsageCacheMaxBytes = [long](4 * 1024 * 1024)
$script:OrchCodexUsageEntryLimit = 150000
$script:OrchCodexUsageLoadError = ''
$script:OrchCodexUsageFailureNotice = 'Codex usage refresh failed; last good data is shown as stale.'
$script:OrchCodexUsageBytesRead = [long]0
$script:OrchCodexUsageSawReset = $false

function Initialize-OrchCodexUsageScanner {
if (-not ('OrchCodexUsage.StreamResult' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
namespace OrchCodexUsage {
    public sealed class StreamResult {
        public long Bytes; public long NextOffset; public bool More; public bool DroppedLine; public bool DiscardingLine;
        public string[] Lines;
    }
    public static class Scanner {
        static readonly byte[][] Markers = { Encoding.ASCII.GetBytes("\"token_count\""), Encoding.ASCII.GetBytes("\"token_usage_record\""), Encoding.ASCII.GetBytes("\"session_meta\"") };
        static bool RelevantEnding(byte[] b, int n) {
            foreach (byte[] m in Markers) {
                int i = n - m.Length; if (i < 0) continue;
                int j = 0; while (j < m.Length && b[i + j] == m[j]) j++; if (j == m.Length) return true;
            }
            return false;
        }
        public static StreamResult Read(string path, long offset, long budget, int maxLine, bool discarding) {
            var result = new StreamResult { NextOffset = offset, DiscardingLine = discarding };
            var lines = new List<string>(); var line = new byte[Math.Min(maxLine, 65536)]; int count = 0; bool relevant = false;
            if (discarding) result.DroppedLine = true;
            byte[] chunk = new byte[65536]; long startLength = new FileInfo(path).Length;
            long available = Math.Max(0, startLength - offset); long limit = Math.Min(available, budget);
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                fs.Seek(offset, SeekOrigin.Begin);
                while (result.Bytes < limit) {
                    int want = (int)Math.Min(chunk.Length, limit - result.Bytes); int got = fs.Read(chunk, 0, want); if (got <= 0) break;
                    for (int i = 0; i < got; i++) {
                        byte c = chunk[i]; result.Bytes++;
                        if (result.DiscardingLine) { if (c == 10) { result.DiscardingLine = false; count = 0; relevant = false; } continue; }
                        if (c == 10) {
                            if (relevant) { int n = count > 0 && line[count-1] == 13 ? count-1 : count; lines.Add(Encoding.UTF8.GetString(line, 0, n)); }
                            count = 0; relevant = false; continue;
                        }
                        if (count == maxLine) { result.DroppedLine = true; result.DiscardingLine = true; count = 0; relevant = false; continue; }
                        if (count == line.Length) Array.Resize(ref line, Math.Min(maxLine, line.Length * 2));
                        line[count++] = c;
                        if (!relevant && RelevantEnding(line, count)) relevant = true;
                        if (count >= maxLine) { result.DroppedLine = true; result.DiscardingLine = true; count = 0; relevant = false; }
                    }
                }
            }
            // Keep an unfinished, bounded line at its start so a later append can complete it.
            result.NextOffset = offset + result.Bytes - (result.DiscardingLine ? 0 : count);
            result.More = result.NextOffset < startLength;
            result.Lines = lines.ToArray(); return result;
        }
    }
}
'@
}
}

function Get-OrchCodexUsageSessionRoots {
    param([string] $Root)
    if ((Test-Path function:Test-OrchUsageUnderTest) -and (Test-OrchUsageUnderTest $Root)) {
        if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_CODEX_SESSIONS_ROOT)) {
            try { return @([IO.Path]::GetFullPath($env:ORCH_TEST_CODEX_SESSIONS_ROOT)) } catch { return @() }
        }
        return @()
    }
    return @($script:OrchCodexUsageDefaultRoot, (Join-Path (Split-Path -Parent $script:OrchCodexUsageDefaultRoot) 'archived_sessions'))
}

function Get-OrchCodexUsageState {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'codex-usage-state.json'
    $script:OrchCodexUsageLoadError = ''
    if ([IO.File]::Exists($path)) {
        try {
            if (([IO.FileInfo]$path).Length -gt $script:OrchCodexUsageStateMaxBytes) { $script:OrchCodexUsageLoadError='Codex usage state exceeds its size limit.'; return $null }
            $state = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
            if ($state.files -and $state.samples) {
                $files = @{}; foreach ($p in @($state.files.PSObject.Properties)) { $files[$p.Name] = @{ size=[long]$p.Value.size; offset=[long]$p.Value.offset; thread=[string]$p.Value.thread; startUtc=[string]$p.Value.startUtc; preStartUsage=[bool]$p.Value.preStartUsage; forked=[bool]$p.Value.forked; discardingLine=[bool]$p.Value.discardingLine } }
                $samples = @{}; foreach ($p in @($state.samples.PSObject.Properties)) { $samples[$p.Name] = [pscustomobject]@{ thread=[string]$p.Value.thread; utc=[string]$p.Value.utc; kind=[string]$p.Value.kind; responseId=[string]$p.Value.responseId; input=[long]$p.Value.input; cached=[long]$p.Value.cached; cacheWrite=[long]$p.Value.cacheWrite; output=[long]$p.Value.output; thinking=[long]$p.Value.thinking } }
                $responseThreads=@{}; if ($state.responseThreads) { foreach ($p in @($state.responseThreads.PSObject.Properties)) { $responseThreads[$p.Name]=$true } }; foreach ($s in @($samples.Values)) { if ($s.kind -eq 'response') { $responseThreads[[string]$s.thread]=$true } }
                return [pscustomobject]@{ version=1; files=$files; samples=$samples; responseThreads=$responseThreads; nextPath=[string]$state.nextPath; updatedUtc=[string]$state.updatedUtc; catchUp=[bool]$state.catchUp; partial=[bool]$state.partial; limitReached=[bool]$state.limitReached }
            }
        } catch { }
    }
    return [pscustomobject]@{ version = 1; files = @{}; samples = @{}; responseThreads=@{}; nextPath=''; updatedUtc = ''; partial = $false; catchUp = $false; limitReached=$false }
}

function Get-OrchCodexUsageFiles {
    param([string[]] $SessionsRoots)
    $result = New-Object 'System.Collections.Generic.List[object]'
    $pending = New-Object 'System.Collections.Generic.Stack[string]'
    foreach ($root in $SessionsRoots) { if ([IO.Directory]::Exists($root)) { $pending.Push($root) } }
    while ($pending.Count -gt 0) {
        $dir = $pending.Pop()
        try {
            $info = New-Object IO.DirectoryInfo($dir)
            if (($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
            foreach ($sub in $info.GetDirectories()) {
                if (($sub.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) { $pending.Push($sub.FullName) }
            }
            foreach ($file in $info.GetFiles('rollout-*.jsonl', [IO.SearchOption]::TopDirectoryOnly)) {
                if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) { $result.Add($file) }
            }
        } catch { }
    }
    return $result.ToArray()
}

function Get-OrchCodexUsageCounter {
    param($Value, [string] $Name)
    if ($null -eq $Value -or $null -eq $Value.PSObject.Properties[$Name] -or $Value.$Name -is [bool]) { return $null }
    try {
        $n = [decimal]::Parse([string]$Value.$Name, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture)
        if ($n -lt 0 -or [decimal]::Truncate($n) -ne $n -or $n -gt [long]::MaxValue) { return $null }
        return [long]$n
    } catch { return $null }
}

function Read-OrchCodexUsageAppend {
    param([string] $Path, $FileRec, $Budget)
    $result = [pscustomobject]@{ Lines=(New-Object 'System.Collections.Generic.List[string]'); Bytes=[long]0; Reset=$false; More=$false; DroppedLine=$false }
    if (-not [IO.File]::Exists($Path)) { return $result }
    $length = ([IO.FileInfo]$Path).Length
    if ($length -lt [long]$FileRec.size) { $FileRec.offset=[long]0; $result.Reset=$true }
    $FileRec.size = $length
    $available = $length - [long]$FileRec.offset
    if ($available -le 0) { return $result }
    if ($Budget.Remaining -le 0) { $result.More=$true; return $result }
    Initialize-OrchCodexUsageScanner
    $take=[Math]::Min([long]$available,[long]$Budget.Remaining)
    $lineLimit=[long]$Budget.Remaining
    if ($Budget -is [System.Collections.IDictionary] -and $Budget.Contains('MaxLineBytes')) { $lineLimit=[long]$Budget['MaxLineBytes'] }
    if ($lineLimit -le 0) { $lineLimit=[long]$script:OrchCodexUsageMaxLineBytes }
    $scanned=[OrchCodexUsage.Scanner]::Read($Path,[long]$FileRec.offset,$take,[int][Math]::Min($lineLimit,$script:OrchCodexUsageMaxLineBytes),[bool]$FileRec.discardingLine)
    $result.Bytes=[long]$scanned.Bytes; $Budget.Remaining=[long]$Budget.Remaining-$result.Bytes
    $result.More=[bool]$scanned.More; $result.DroppedLine=[bool]$scanned.DroppedLine
    $FileRec.offset=[long]$scanned.NextOffset; $FileRec.discardingLine=[bool]$scanned.DiscardingLine
    foreach ($line in $scanned.Lines) { $result.Lines.Add([string]$line) }
    return $result
}

function Add-OrchCodexUsageLine {
    param($State, [string] $Path, [string] $Line)
    if ($Line.IndexOf('"token_count"', [StringComparison]::Ordinal) -lt 0 -and
        $Line.IndexOf('"token_usage_record"', [StringComparison]::Ordinal) -lt 0 -and
        $Line.IndexOf('"session_meta"', [StringComparison]::Ordinal) -lt 0) { return }
    try { $event = ConvertFrom-Json -InputObject $Line -ErrorAction Stop } catch { return }
    $type = [string]$event.type
    if ($type -eq 'session_meta') {
        $id = [string]$event.payload.id
        if (-not [string]::IsNullOrWhiteSpace($id)) { $State.files[$Path].thread = $id }
        $State.files[$Path].forked = -not [string]::IsNullOrWhiteSpace([string]$event.payload.forked_from_id)
        if ($State.files[$Path].forked) { $State.partial=$true }
        try { $State.files[$Path].startUtc = ([DateTime]::Parse([string]$event.timestamp, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)).ToUniversalTime().ToString('o') } catch { $State.files[$Path].preStartUsage=$true; $State.partial=$true }
        return
    }
    $usage = $null; $kind = 'counter'; $responseId = ''
    if ($type -eq 'event_msg' -and [string]$event.payload.type -eq 'token_count') {
        $usage = $event.payload.info.total_token_usage
    } elseif ($type -eq 'token_usage_record') {
        $usage = $event.payload.usage
        if ($null -ne $usage) { $kind='response'; $responseId=[string]$event.payload.response_id }
        else { $usage = $event.payload.thread_token_usage; if ($null -ne $usage) { $kind='thread' } }
        if ($null -eq $usage -or ($kind -eq 'response' -and [string]::IsNullOrWhiteSpace($responseId))) { $State.partial = $true; return }
    }
    if ($null -eq $usage) { return }
    $thread = [string]$State.files[$Path].thread
    if ($kind -eq 'response' -and -not [string]::IsNullOrWhiteSpace([string]$event.payload.thread_id)) { $thread=[string]$event.payload.thread_id }
    if ([string]::IsNullOrWhiteSpace($thread)) { $State.partial=$true; return }
    try { $stamp = [DateTime]::Parse([string]$event.timestamp, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() } catch { return }
    if (-not [string]::IsNullOrWhiteSpace([string]$State.files[$Path].startUtc)) {
        try { if ($stamp -lt [DateTime]::Parse([string]$State.files[$Path].startUtc).ToUniversalTime()) { $State.files[$Path].preStartUsage=$true; $State.partial=$true; return } } catch { }
    }
    if ([bool]$State.files[$Path].preStartUsage -and $kind -ne 'response') { $State.partial=$true; return }
    if ([bool]$State.files[$Path].forked -and $kind -ne 'response') { $State.partial=$true; return }
    $counts = @((Get-OrchCodexUsageCounter $usage 'input_tokens'),(Get-OrchCodexUsageCounter $usage 'cached_input_tokens'),(Get-OrchCodexUsageCounter $usage 'output_tokens'),(Get-OrchCodexUsageCounter $usage 'reasoning_output_tokens'))
    $cacheWrite = Get-OrchCodexUsageCounter $usage 'cache_write_input_tokens'
    if ($null -eq $counts[3]) { $counts[3] = [long]0 }
    if ($null -eq $cacheWrite) { $cacheWrite = [long]0 }
    if (@($counts | Where-Object { $null -eq $_ }).Count -gt 0) { $State.partial=$true; return }
    $s = [pscustomobject]@{ thread=$thread; utc=$stamp.ToString('yyyy-MM-ddTHH:mm:ss.fffffffZ', [Globalization.CultureInfo]::InvariantCulture); kind=$kind; responseId=$responseId; input=$counts[0]; cached=$counts[1]; cacheWrite=$cacheWrite; output=$counts[2]; thinking=$counts[3] }
    if ($s.cached -gt $s.input -or $s.cacheWrite -gt $s.input -or ($kind -eq 'response' -and ($s.cached + $s.cacheWrite) -gt $s.input)) { $State.partial=$true; return }
    $key = $(if ($kind -eq 'response') { 'response|' + $responseId } else { $thread + '|' + $kind + '|' + $s.utc + '|' + $s.input + '|' + $s.cached + '|' + $s.cacheWrite + '|' + $s.output + '|' + $s.thinking })
    if ($kind -ne 'response' -and $State.responseThreads.ContainsKey($thread)) { return }
    if ($kind -eq 'response') {
        if (-not $State.responseThreads.ContainsKey($thread)) {
            $State.responseThreads[$thread]=$true
            foreach ($oldKey in @($State.samples.Keys)) { $old=$State.samples[$oldKey]; if ($old.kind -ne 'response' -and [string]$old.thread -eq $thread) { $null=$State.samples.Remove($oldKey) } }
        }
    }
    if (-not $State.samples.ContainsKey($key) -and $State.samples.Count -ge $script:OrchCodexUsageEntryLimit) { $State.limitReached=$true; $State.partial=$true; return }
    if (-not $State.samples.ContainsKey($key)) { $State.samples[$key] = $s }
    elseif ($kind -eq 'response' -and ($State.samples[$key].input -ne $s.input -or $State.samples[$key].cached -ne $s.cached -or $State.samples[$key].cacheWrite -ne $s.cacheWrite -or $State.samples[$key].output -ne $s.output -or $State.samples[$key].thinking -ne $s.thinking)) { $State.partial=$true }
}

function Get-OrchCodexUsageDailyRows {
    param($Samples)
    $groups = @{}
    $threads = @{}
    foreach ($sample in @($Samples.Values)) {
        $thread = [string]$sample.thread
        if (-not $threads.ContainsKey($thread)) { $threads[$thread] = New-Object 'System.Collections.Generic.List[object]' }
        $threads[$thread].Add($sample)
    }
    foreach ($thread in @($threads.Keys)) {
        $all = @($threads[$thread].ToArray())
        $responses = @($all | Where-Object { $_.kind -eq 'response' })
        if ($responses.Count -gt 0) {
            foreach ($s in $responses) {
                $stamp = [DateTime]::Parse([string]$s.utc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)
                $day = $stamp.ToLocalTime().ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
                if (-not $groups.ContainsKey($day)) { $groups[$day] = @{ date=$day; provider='codex'; input=[long]0; cacheWrite=[long]0; cacheRead=[long]0; output=[long]0; thinking=[long]0; total=[long]0; messages=[long]0 } }
                $row=$groups[$day]; $cached=[Math]::Min([long]$s.input,[long]$s.cached); $written=[Math]::Min(([long]$s.input-$cached),[long]$s.cacheWrite)
                $row.input += [long]$s.input-$cached-$written; $row.cacheRead += $cached; $row.cacheWrite += $written
                $row.output += [long]$s.output; $row.thinking += [long]$s.thinking; $row.total += [long]$s.input+[long]$s.output; $row.messages++
            }
            continue
        }
        $threadTotals = @($all | Where-Object { $_.kind -eq 'thread' })
        if ($threadTotals.Count -gt 0) {
            if (@($all | Where-Object { $_.kind -eq 'counter' }).Count -gt 0) { $script:OrchCodexUsageSawReset=$true }
            $all=$threadTotals
        }
        $ordered = @($all | Sort-Object -Property utc)
        $prev = $null
        foreach ($s in $ordered) {
            $stamp = [DateTime]::Parse([string]$s.utc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)
            $day = $stamp.ToLocalTime().ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
            if (-not $groups.ContainsKey($day)) { $groups[$day] = @{ date=$day; provider='codex'; input=[long]0; cacheWrite=[long]0; cacheRead=[long]0; output=[long]0; thinking=[long]0; total=[long]0; messages=[long]0 } }
            $row = $groups[$day]
            if ($null -eq $prev) {
                $din=[long]$s.input; $dcache=[long]$s.cached; $dout=[long]$s.output; $dthink=[long]$s.thinking
            } else {
                if ([long]$s.input -lt [long]$prev.input -or [long]$s.cached -lt [long]$prev.cached -or [long]$s.cacheWrite -lt [long]$prev.cacheWrite -or [long]$s.output -lt [long]$prev.output -or [long]$s.thinking -lt [long]$prev.thinking) { $script:OrchCodexUsageSawReset = $true }
                $din = [long]$s.input - [long]$prev.input; $dcache = [long]$s.cached - [long]$prev.cached
                $dout = [long]$s.output - [long]$prev.output; $dthink = [long]$s.thinking - [long]$prev.thinking
                if ($din -lt 0 -or $dcache -lt 0 -or $dout -lt 0 -or $dthink -lt 0 -or [long]$s.cacheWrite -lt [long]$prev.cacheWrite) { $prev=$s; continue }
            }
            $cachedDelta = [Math]::Min($din, $dcache)
            $cacheWriteDelta=[long]0
            if ($null -ne $s.PSObject.Properties['cacheWrite']) { $cacheWriteDelta=[Math]::Max([long]0,([long]$s.cacheWrite-[long]$prev.cacheWrite)); if ($null -eq $prev) { $cacheWriteDelta=[long]$s.cacheWrite } }
            $newInput=[Math]::Max([long]0,($din-$cachedDelta-$cacheWriteDelta))
            $row.input += $newInput; $row.cacheRead += $cachedDelta; $row.cacheWrite += $cacheWriteDelta; $row.output += $dout; $row.thinking += $dthink
            $row.total += $din + $dout; $row.messages++
            $prev = $s
        }
    }
    return @($groups.Values | ForEach-Object { [pscustomobject]$_ } | Sort-Object -Property date)
}

function Remove-OrchCodexUsageShadowedSamples {
    param($Samples)
    $responseThreads=@{}
    foreach ($sample in @($Samples.Values)) { if ($sample.kind -eq 'response') { $responseThreads[[string]$sample.thread]=$true } }
    foreach ($key in @($Samples.Keys)) {
        $sample=$Samples[$key]
        if ($sample.kind -ne 'response' -and $responseThreads.ContainsKey([string]$sample.thread)) { $null=$Samples.Remove($key) }
    }
}

function Write-OrchCodexUsageState {
    param([string] $Path, $Value, [long] $MaxBytes)
    $tmp = $Path + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    $json = ConvertTo-Json -InputObject $Value -Depth 12 -Compress
    if ([long](New-Object Text.UTF8Encoding($false)).GetByteCount($json) -gt $MaxBytes) { throw 'Codex usage cache exceeds its size limit.' }
    [IO.File]::WriteAllText($tmp, $json + "`n", (New-Object Text.UTF8Encoding($false)))
    if ([IO.File]::Exists($Path)) { [IO.File]::Replace($tmp, $Path, [NullString]::Value) }
    else { [IO.File]::Move($tmp, $Path) }
}

function Set-OrchCodexUsageFailure {
    param([string] $Root, [string] $Message, $LastGood)
    $status = [ordered]@{ error=$Message; asOfUtc=[DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture); pid=$PID }
    try { Write-OrchCodexUsageState (Join-Path (Join-Path $Root 'usage') 'codex-usage-status.json') $status 4096 } catch { }
    if ($null -eq $LastGood) { $LastGood=[pscustomobject]@{ available=$false; days=@(); asOfUtc=''; latestUsageUtc=''; collectionAsOfUtc=''; stale=$true; partial=$true; catchingUp=$false; scope=''; notice='Codex usage cache is unavailable.' } }
    $LastGood.stale=$true; $LastGood.partial=$true; $LastGood.notice=$Message
    return $LastGood
}

function Update-OrchCodexUsageCore {
    param([string] $Root, [DateTime] $NowUtc = ([DateTime]::MinValue))
    $hasExplicitNow = ($NowUtc -ne [DateTime]::MinValue)
    $dir = Join-Path $Root 'usage'; if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $lastGoodNow = if ($hasExplicitNow) { $NowUtc } else { [DateTime]::UtcNow }
    $lastGood = Get-OrchCodexUsage $Root -NowUtc $lastGoodNow
    $state = Get-OrchCodexUsageState $Root
    if ($null -eq $state) { return (Set-OrchCodexUsageFailure $Root $script:OrchCodexUsageLoadError $lastGood) }
    if ($null -eq $state.responseThreads) { $state | Add-Member -NotePropertyName responseThreads -NotePropertyValue @{} }
    $script:OrchCodexUsageBytesRead = [long]0
    $sessions = Get-OrchCodexUsageSessionRoots $Root
    $budget = @{ Remaining = [long]$script:OrchCodexUsageBudgetBytes }
    $files = @(Get-OrchCodexUsageFiles $sessions | Sort-Object -Property @{ Expression='LastWriteTimeUtc'; Descending=$true }, FullName)
    $startAt=0
    if (-not [string]::IsNullOrWhiteSpace([string]$state.nextPath)) {
        for ($i=0; $i -lt $files.Count; $i++) { if ([string]::Equals([string]$files[$i].FullName,[string]$state.nextPath,[StringComparison]::OrdinalIgnoreCase)) { $startAt=($i+1) % $files.Count; break } }
    }
    if ($files.Count -gt 0 -and $startAt -gt 0) { $files=@($files[$startAt..($files.Count-1)] + $files[0..($startAt-1)]) }
    $catchingUp = $false; $scannedFiles=0; $lastVisited=''
    foreach ($file in $files) {
        $path = $file.FullName
        if (-not $state.files.ContainsKey($path)) { $state.files[$path] = @{ size=[long]0; offset=[long]0; thread=''; startUtc=''; preStartUsage=$false; forked=$false; discardingLine=$false } }
        $rec = $state.files[$path]
        if ([long]$file.Length -lt [long]$rec.size) {
            $state.partial = $true
            $rec.size = [long]0; $rec.offset = [long]0; $rec.thread = ''; $rec.startUtc=''; $rec.preStartUsage=$false; $rec.forked=$false; $rec.discardingLine=$false
        }
        if ([long]$file.Length -le [long]$rec.offset) { continue }
        if ($budget.Remaining -le 0) { $catchingUp = $true; continue }
        # Incomplete rollout bytes stay on disk; the cursor never stores their contents.
        $sliceBudget=@{ Remaining=[Math]::Min([long]$budget.Remaining,[long]$script:OrchCodexUsageFileSliceBytes); MaxLineBytes=[long][Math]::Min($script:OrchCodexUsageMaxLineBytes,$script:OrchCodexUsageBudgetBytes) }
        $chunk = Read-OrchCodexUsageAppend -Path $path -FileRec $rec -Budget $sliceBudget
        $budget.Remaining -= [long]$chunk.Bytes; $lastVisited=$path; $scannedFiles++
        $script:OrchCodexUsageBytesRead += [long]$chunk.Bytes
        if ($chunk.DroppedLine) { $state.partial=$true }
        if ($chunk.Reset) { $rec.thread = '' }
        foreach ($line in @($chunk.Lines)) { Add-OrchCodexUsageLine $state $path $line }
        if ($chunk.More) { $catchingUp = $true }
    }
    if (-not [string]::IsNullOrWhiteSpace($lastVisited)) { $state.nextPath=$lastVisited }
    $backlogBytes=[long]0; $pendingFiles=0
    foreach ($file in $files) {
        $path=$file.FullName; $rec=$state.files[$path]; $length=([IO.FileInfo]$path).Length
        if ($length -gt [long]$rec.offset) { $pendingFiles++; $backlogBytes += $length-[long]$rec.offset }
    }
    $catchingUp=($catchingUp -or $pendingFiles -gt 0)
    if (-not $hasExplicitNow) { $NowUtc = [DateTime]::UtcNow }
    $state.updatedUtc = $NowUtc.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
    $state.catchUp = $catchingUp
    $script:OrchCodexUsageSawReset = $false
    $days = Get-OrchCodexUsageDailyRows $state.samples
    if ($script:OrchCodexUsageSawReset) { $state.partial = $true }
    Remove-OrchCodexUsageShadowedSamples $state.samples
    $latest = ''; foreach ($sample in @($state.samples.Values)) { if ([string]$sample.utc -gt $latest) { $latest=[string]$sample.utc } }
    $latestUtc = [DateTime]::MinValue; try { $latestUtc=[DateTime]::Parse($latest,[Globalization.CultureInfo]::InvariantCulture,[Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() } catch { }
    $ageHours=($NowUtc.ToUniversalTime()-$latestUtc).TotalHours
    $stale=($latestUtc -eq [DateTime]::MinValue -or $ageHours -gt 6 -or $ageHours -lt (-1.0 / 60.0))
    $partial=([bool]$state.partial -or $catchingUp -or $state.samples.Count -eq 0)
    $view = [ordered]@{ available = ($state.samples.Count -gt 0); days = $days; asOfUtc = $state.updatedUtc; collectionAsOfUtc=$state.updatedUtc; asOfLabel='collection as of'; latestUsageUtc=$latest; stale=$stale; partial=$partial; catchingUp=$catchingUp; backlogBytes=$backlogBytes; pendingFiles=$pendingFiles; bytesRead=[long]$script:OrchCodexUsageBytesRead; scope='active and archived Codex rollout token snapshots'; notice = $(if ($catchingUp) { 'Codex usage collection is catching up; totals may be partial.' } elseif ($state.partial) { 'Codex totals are partial because rollout resets, invalid counters, or cumulative decreases prevent complete attribution.' } elseif ($state.samples.Count -gt 0) { 'The first observed cumulative snapshot is attributed at its timestamp; earlier missing history may be incomplete.' } else { 'No token snapshots were found.' }) }
    if ($state.limitReached -or $state.samples.Count -gt $script:OrchCodexUsageEntryLimit -or $state.files.Count -gt $script:OrchCodexUsageEntryLimit) { return (Set-OrchCodexUsageFailure $Root 'Codex usage state exceeds its entry limit; last good data is shown as stale.' $lastGood) }
    try {
        # State must publish before the cache: a failed state replacement leaves both
        # prior files intact and is reported as stale instead of escaping this call.
        Write-OrchCodexUsageState (Join-Path $dir 'codex-usage-state.json') $state $script:OrchCodexUsageStateMaxBytes
        Write-OrchCodexUsageState (Join-Path $dir 'codex-usage.json') $view $script:OrchCodexUsageCacheMaxBytes
        Write-OrchCodexUsageState (Join-Path $dir 'codex-usage-status.json') ([ordered]@{error='';asOfUtc=$state.updatedUtc;pid=$PID}) 4096
        return $view
    } catch { return (Set-OrchCodexUsageFailure $Root $script:OrchCodexUsageFailureNotice $lastGood) }
}

function Update-OrchCodexUsage {
    param([string] $Root, [DateTime] $NowUtc = ([DateTime]::MinValue), [switch] $Force)
    # The dedicated Codex worker rewrites this cache every ~30 s. A refresh child that sees
    # another process's write inside 60 s reads it instead of rescanning every rollout.
    # The worker itself passes -Force so it always treats its own pass as the writer.
    # shortcut: reuse window is 60 s, shorten it if a refresh must see new rollout bytes sooner.
    $cachePath = Join-Path (Join-Path $Root 'usage') 'codex-usage.json'
    if (-not $Force -and [IO.File]::Exists($cachePath)) {
        try {
            $age = ([DateTime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($cachePath)).TotalSeconds
            $statusPath = Join-Path (Join-Path $Root 'usage') 'codex-usage-status.json'
            $writer = 0
            if ([IO.File]::Exists($statusPath) -and ([IO.FileInfo]$statusPath).Length -le 4096) {
                $status = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($statusPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
                if ($null -ne $status.PSObject.Properties['pid']) { $null = [int]::TryParse([string]$status.pid, [ref]$writer) }
            }
            if ($age -ge 0 -and $age -lt 60 -and $writer -gt 0 -and $writer -ne $PID) {
                return (Get-OrchCodexUsage -Root $Root -NowUtc $(if ($NowUtc -eq [DateTime]::MinValue) { [DateTime]::UtcNow } else { $NowUtc }))
            }
        } catch { }
    }
    $canonical=[IO.Path]::GetFullPath($Root).TrimEnd('\').ToLowerInvariant()
    $hash=[Convert]::ToBase64String([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($canonical))).TrimEnd('=').Replace('/','_').Replace('+','-')
    $mutex=New-Object Threading.Mutex($false,('Local\OrchCodexUsage_' + $hash))
    $held=$false
    try {
        try { $held=$mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held=$true }
        if (-not $held) { return (Get-OrchCodexUsage -Root $Root -NowUtc $(if ($NowUtc -eq [DateTime]::MinValue) { [DateTime]::UtcNow } else { $NowUtc })) }
        return (Update-OrchCodexUsageCore -Root $Root -NowUtc $NowUtc)
    } finally { if ($held) { $mutex.ReleaseMutex() }; $mutex.Dispose() }
}

function Get-OrchCodexUsage {
    param([string] $Root, [DateTime] $NowUtc = ([DateTime]::UtcNow))
    $path = Join-Path (Join-Path $Root 'usage') 'codex-usage.json'
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]@{ available=$false; days=@(); asOfUtc=''; latestUsageUtc=''; collectionAsOfUtc=''; stale=$true; partial=$true; catchingUp=$false; scope=''; notice='Codex usage has not been collected.' } }
    try {
        if (([IO.FileInfo]$path).Length -gt $script:OrchCodexUsageCacheMaxBytes) { throw 'Codex usage cache exceeds its size limit.' }
        $view = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        $latest = [DateTime]::MinValue
        try { $latest = [DateTime]::Parse([string]$view.latestUsageUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() } catch { }
        $age = ($NowUtc.ToUniversalTime() - $latest).TotalHours
        $view.stale = ($latest -eq [DateTime]::MinValue -or $age -gt 6 -or $age -lt (-1.0 / 60.0))
        if ($null -eq $view.PSObject.Properties['partial']) { $view | Add-Member -NotePropertyName partial -NotePropertyValue ([bool]$view.catchingUp) }
        $statusPath=Join-Path (Join-Path $Root 'usage') 'codex-usage-status.json'
        if ([IO.File]::Exists($statusPath)) {
            if (([IO.FileInfo]$statusPath).Length -gt 4096) { throw 'Codex usage status exceeds its size limit.' }
            $status=ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($statusPath,[Text.Encoding]::UTF8)) -ErrorAction Stop
            if (-not [string]::IsNullOrWhiteSpace([string]$status.error)) { $view.stale=$true; $view.partial=$true; $view.notice=[string]$status.error }
        }
        return $view
    }
    catch { return [pscustomobject]@{ available=$false; days=@(); asOfUtc=''; latestUsageUtc=''; collectionAsOfUtc=''; stale=$true; partial=$true; catchingUp=$false; scope=''; notice='Cached Codex usage could not be read or exceeds its size limit.' } }
}
