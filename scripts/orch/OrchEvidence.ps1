# OrchEvidence.ps1 - `orch evidence`: one compact debug pack (files + summary.md) for an agent.
# Parts wrap what exists: the Editor.log tail is read here (it has no timestamps), jobs files are
# copied, and console/shot/probe delegate to Invoke-OrchRecipe.ps1 and Run-UnityJob.ps1 as child
# processes, so their own gates stay authoritative. Windows PowerShell 5.1 only.
if (-not (Test-Path function:Get-OrchUtc)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Invoke-OrchCapturedProcess)) { . (Join-Path $PSScriptRoot 'OrchGateCommands.ps1') }
if (-not (Test-Path function:New-OrchOutput)) { . (Join-Path $PSScriptRoot 'OrchCommands.ps1') }
$script:OrchEvidencePartNames = @('log', 'jobs', 'console', 'shot', 'probe')
$script:OrchEvidenceLiveLabRoot = 'A:\ZomberaTemp\orch-evidence'
$script:OrchEvidenceDefaultPattern = 'error|exception|warning|CS\d{4}|failed|NullReference'
$script:OrchEvidenceUtf8 = New-Object System.Text.UTF8Encoding($false)

function ConvertTo-OrchEvidenceOptions {
    param([string[]] $Tokens)
    $options = @{}
    $values = @('slot', 'parts', 'probe', 'shot', 'pattern', 'context', 'maxlines', 'tailmb', 'tokencap', 'editorlog', 'jobsdir', 'probesdir', 'outroot')
    $i = 0
    while ($i -lt @($Tokens).Count) {
        $token = [string]$Tokens[$i]
        if ($token -notmatch '^-([A-Za-z][A-Za-z0-9]*)$') { Throw-Orch 3 "usage: unexpected evidence argument '$token'" }
        $name = $matches[1].ToLowerInvariant()
        if ($name -eq 'sincecursor') { $options[$name] = $true; $i++; continue }
        if ($values -notcontains $name) { Throw-Orch 3 "usage: unknown evidence option '-$name'" }
        if ($i + 1 -ge @($Tokens).Count) { Throw-Orch 3 "usage: -$name needs a value" }
        $options[$name] = [string]$Tokens[$i + 1]; $i += 2
    }
    return $options
}

function Get-OrchEvidenceText {
    param($Options, [string] $Name, [string] $Default)
    if ($Options.ContainsKey($Name)) { return [string]$Options[$Name] }
    return $Default
}

function Get-OrchEvidenceInt {
    param($Options, [string] $Name, [int] $Default, [int] $Min, [int] $Max)
    if (-not $Options.ContainsKey($Name)) { return $Default }
    $value = 0
    if (-not [int]::TryParse([string]$Options[$Name], [ref]$value)) { Throw-Orch 3 "-$Name must be an integer" }
    if ($value -lt $Min -or $value -gt $Max) { Throw-Orch 3 "-$Name must be in $Min..$Max" }
    return $value
}

function Get-OrchEvidenceParts {
    param($Options, [string] $Slot, [string] $Probe)
    $parts = New-Object 'System.Collections.Generic.List[string]'
    if ($Options.ContainsKey('parts')) {
        foreach ($item in ([string]$Options['parts'] -split ',')) {
            $name = ([string]$item).Trim().ToLowerInvariant()
            if ($name -eq '') { continue }
            if ($script:OrchEvidencePartNames -notcontains $name) { Throw-Orch 3 "unknown evidence part '$name'; use $($script:OrchEvidencePartNames -join ',')" }
            if (-not $parts.Contains($name)) { $parts.Add($name) }
        }
        if ($parts.Count -eq 0) { Throw-Orch 3 'usage: -Parts needs at least one part' }
    } else {
        $parts.Add('log'); $parts.Add('jobs')
        if (-not [string]::IsNullOrWhiteSpace($Slot)) { $parts.Add('console'); $parts.Add('shot') }
        if (-not [string]::IsNullOrWhiteSpace($Probe)) { $parts.Add('probe') }
    }
    if ($parts.Contains('probe') -and [string]::IsNullOrWhiteSpace($Probe)) { Throw-Orch 3 'usage: -Parts probe needs -Probe <name>' }
    return @($parts.ToArray())
}

function Get-OrchEvidenceTestValue {
    param([string] $Name, [string] $Root)
    if (-not (Test-OrchUnderTestState $Root)) { return '' }
    $value = [string][Environment]::GetEnvironmentVariable($Name)
    if ([string]::IsNullOrWhiteSpace($value) -or -not (Test-OrchUnderTestState $value)) { return '' }
    return $value
}

function New-OrchEvidenceContext {
    param($Options, [string] $Root, [string] $Actor, [string] $PackDir)
    $slot = Get-OrchEvidenceText $Options 'slot' ''; $probe = Get-OrchEvidenceText $Options 'probe' ''
    if ($Options.ContainsKey('slot') -and [string]::IsNullOrWhiteSpace($slot)) { Throw-Orch 3 'usage: -Slot needs a non-empty id' }
    if (-not [string]::IsNullOrWhiteSpace($probe) -and $probe -notmatch '^[A-Za-z0-9_.-]{1,64}$') { Throw-Orch 3 '-Probe must match ^[A-Za-z0-9_.-]{1,64}$' }
    $shot = (Get-OrchEvidenceText $Options 'shot' 'camera').ToLowerInvariant()
    if ($shot -notin @('camera', 'sceneview')) { Throw-Orch 3 '-Shot must be camera or sceneview' }
    $patternText = Get-OrchEvidenceText $Options 'pattern' $script:OrchEvidenceDefaultPattern
    if ([string]::IsNullOrWhiteSpace($patternText)) { Throw-Orch 3 '-Pattern must not be empty' }
    try { $regex = New-Object System.Text.RegularExpressions.Regex -ArgumentList $patternText, ([Text.RegularExpressions.RegexOptions]::IgnoreCase) }
    catch { Throw-Orch 3 "invalid -Pattern regex: $($_.Exception.Message)" }
    $labRoot = $script:OrchEvidenceLiveLabRoot; $testExecutor = ''; $testUnityExe = ''; $projectPath = 'A:\Zombera'
    if (Test-OrchUnderTestState $Root) {
        $labRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
        $testExecutor = Get-OrchEvidenceTestValue 'ORCH_EVIDENCE_TEST_EXECUTOR' $Root
        $testUnityExe = Get-OrchEvidenceTestValue 'ORCH_EVIDENCE_TEST_UNITY_EXE' $Root
        $testLab = Get-OrchEvidenceTestValue 'ORCH_EVIDENCE_TEST_LAB_ROOT' $Root
        if (-not [string]::IsNullOrWhiteSpace($testLab)) { $labRoot = $testLab }
        $projectPath = Get-OrchEvidenceTestValue 'ORCH_EVIDENCE_TEST_PROJECT' $Root
        if ([string]::IsNullOrWhiteSpace($projectPath)) { $projectPath = $Root }
    }
    return [pscustomobject]@{
        Root = $Root; Actor = $Actor; Slot = $slot; Probe = $probe; Shot = $shot; Parts = @(Get-OrchEvidenceParts $Options $slot $probe)
        Pattern = $regex; Context = (Get-OrchEvidenceInt $Options 'context' 1 0 5); MaxLines = (Get-OrchEvidenceInt $Options 'maxlines' 120 1 400)
        TailMB = (Get-OrchEvidenceInt $Options 'tailmb' 4 1 16); SinceCursor = $Options.ContainsKey('sincecursor')
        TokenCap = (Get-OrchEvidenceInt $Options 'tokencap' 2000 200 8000)
        EditorLog = (Get-OrchEvidenceText $Options 'editorlog' (Join-Path $env:LOCALAPPDATA 'Unity\Editor\Editor.log'))
        JobsDir = (Get-OrchEvidenceText $Options 'jobsdir' (Join-Path (Get-OrchLiveRepoRoot) 'artifacts\jobs'))
        ProbesDir = (Get-OrchEvidenceText $Options 'probesdir' (Join-Path (Get-OrchLiveRepoRoot) 'artifacts\probes'))
        OutRoot = (Get-OrchEvidenceText $Options 'outroot' (Join-Path $Root 'evidence'))
        PackDir = $PackDir; LabRoot = $labRoot; TestExecutor = $testExecutor; TestUnityExe = $testUnityExe; ProjectPath = $projectPath
    }
}

function New-OrchEvidencePackDir {
    param([string] $OutRoot)
    if (-not [IO.Directory]::Exists($OutRoot)) { $null = New-Item -ItemType Directory -Path $OutRoot -Force }
    for ($i = 0; $i -lt 10; $i++) {
        $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture)
        $dir = Join-Path $OutRoot ($stamp + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
        if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force; return $dir }
    }
    Throw-Orch 1 "could not create a unique evidence pack under $OutRoot"
}

function New-OrchEvidencePart {
    param([string] $Name, [string] $Status, [string] $Reason, [string[]] $Files, $Counts, [int] $Ms, [string[]] $Detail, [string] $HeaderNote = '')
    if ([string]::IsNullOrWhiteSpace($HeaderNote)) { $HeaderNote = $Reason }
    return [pscustomobject]@{ Name = $Name; Status = $Status; Reason = $Reason; Files = @($Files); Counts = $Counts; Ms = $Ms; Detail = @($Detail); HeaderNote = $HeaderNote }
}

function Get-OrchEvidenceHead {
    param([string] $Text, [int] $Max = 200)
    $flat = (([string]$Text -replace "`r?`n", ' ')).Trim()
    if ($flat.Length -le $Max) { return $flat }
    return $flat.Substring(0, $Max)
}

function ConvertFrom-OrchEvidenceJson {
    param([string] $Text)
    $trimmed = ([string]$Text).Trim()
    if ($trimmed.Length -gt 0 -and [int]$trimmed[0] -eq 0xFEFF) { $trimmed = $trimmed.Substring(1) }
    if ($trimmed -eq '') { return $null }
    try { return (ConvertFrom-Json -InputObject $trimmed) } catch { }
    $first = $trimmed.IndexOf('{'); $last = $trimmed.LastIndexOf('}')
    if ($first -ge 0 -and $last -gt $first) { try { return (ConvertFrom-Json -InputObject $trimmed.Substring($first, $last - $first + 1)) } catch { } }
    return $null
}

function Read-OrchEvidenceTextCapped {
    param([string] $Path, [int] $MaxBytes)
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $length = $stream.Length; $take = [int][Math]::Min([long]$MaxBytes, $length); $bytes = New-Object 'System.Byte[]' $take; $read = 0
        while ($read -lt $take) { $count = $stream.Read($bytes, $read, $take - $read); if ($count -le 0) { break }; $read += $count }
    } finally { $stream.Dispose() }
    return [pscustomobject]@{ Text = [Text.Encoding]::UTF8.GetString($bytes, 0, $read); Bytes = [long]$length; Read = $read; Truncated = ([long]$length -gt [long]$MaxBytes) }
}

function Read-OrchEvidenceLogWindow {
    param($Context)
    $stream = [IO.File]::Open($Context.EditorLog, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $length = $stream.Length; $start = [long]0; $previous = [long]-1; $restarted = $false
        if ($Context.SinceCursor) {
            $cursorPath = Join-Path $Context.OutRoot 'editor-log-cursor.txt'
            if ([IO.File]::Exists($cursorPath)) { $null = [long]::TryParse([IO.File]::ReadAllText($cursorPath, [Text.Encoding]::UTF8).Trim(), [ref]$previous) }
            if ($previous -lt 0) { $start = 0 } elseif ($previous -gt $length) { $start = 0; $restarted = $true } else { $start = $previous }
        } else { $window = [long]$Context.TailMB * 1MB; if ($length -gt $window) { $start = $length - $window } }
        $dropFirst = $false
        if ($start -gt 0 -and $start -lt $length) {
            $null = $stream.Seek($start - 1, [IO.SeekOrigin]::Begin); $previousByte = $stream.ReadByte()
            if ($previousByte -ne 10 -and $previousByte -ne 13) { $dropFirst = $true }
        }
        $end = $length; $count = [int]($end - $start); $bytes = New-Object 'System.Byte[]' $count; $read = 0
        if ($count -gt 0) {
            $null = $stream.Seek($start, [IO.SeekOrigin]::Begin)
            while ($read -lt $count) { $got = $stream.Read($bytes, $read, $count - $read); if ($got -le 0) { break }; $read += $got }
        }
    } finally { $stream.Dispose() }
    $text = [Text.Encoding]::UTF8.GetString($bytes, 0, $read)
    if ($dropFirst) { $newline = $text.IndexOf("`n"); if ($newline -ge 0) { $text = $text.Substring($newline + 1) } else { $text = '' } }
    return [pscustomobject]@{ Start = $start; End = $end; Read = $read; Text = $text; Restarted = $restarted; Previous = $previous }
}

function Get-OrchEvidenceLogSelection {
    param([string[]] $Lines, $Regex, [int] $Context, [int] $MaxLines)
    $picked = New-Object 'System.Collections.Generic.SortedSet[int]'; $matched = 0
    for ($i = 0; $i -lt $Lines.Count; $i++) {
        if (-not $Regex.IsMatch([string]$Lines[$i])) { continue }
        $matched++; $from = [Math]::Max(0, $i - $Context); $to = [Math]::Min($Lines.Count - 1, $i + $Context)
        for ($j = $from; $j -le $to; $j++) { [void]$picked.Add($j) }
    }
    $collapsed = New-Object 'System.Collections.Generic.List[string]'; $previous = $null; $run = 0
    foreach ($index in $picked) {
        $line = [string]$Lines[$index]
        if ($null -ne $previous -and $line -ceq $previous) { $run++; continue }
        if ($run -gt 1) { $collapsed.Add($previous + ' (x' + $run + ')') } elseif ($null -ne $previous) { $collapsed.Add($previous) }
        $previous = $line; $run = 1
    }
    if ($null -ne $previous) { if ($run -gt 1) { $collapsed.Add($previous + ' (x' + $run + ')') } else { $collapsed.Add($previous) } }
    $dropped = 0
    if ($collapsed.Count -gt $MaxLines) { $dropped = $collapsed.Count - $MaxLines; $collapsed = $collapsed.GetRange($collapsed.Count - $MaxLines, $MaxLines) }
    return [pscustomobject]@{ Matched = $matched; Lines = @($collapsed); Dropped = $dropped; Selected = $picked.Count }
}

function Invoke-OrchEvidenceLogPart {
    param($Context)
    $clock = [Diagnostics.Stopwatch]::StartNew(); $detail = New-Object 'System.Collections.Generic.List[string]'
    if (-not [IO.File]::Exists($Context.EditorLog)) {
        return (New-OrchEvidencePart -Name 'log' -Status 'skipped' -Reason "editor log not found: $($Context.EditorLog)" -Files @() -Counts ([ordered]@{}) -Ms ([int]$clock.ElapsedMilliseconds) -Detail @('skipped: editor log not found'))
    }
    try {
        $window = Read-OrchEvidenceLogWindow $Context
        [IO.File]::WriteAllText((Join-Path $Context.OutRoot 'editor-log-cursor.txt'), [string]$window.End, $script:OrchEvidenceUtf8)
        $lines = New-Object 'System.Collections.Generic.List[string]'
        foreach ($line in ($window.Text -split "`r?`n")) { $lines.Add([string]$line) }
        if ($lines.Count -gt 0 -and $lines[$lines.Count - 1] -eq '') { $lines.RemoveAt($lines.Count - 1) }
        $selection = Get-OrchEvidenceLogSelection -Lines @($lines.ToArray()) -Regex $Context.Pattern -Context $Context.Context -MaxLines $Context.MaxLines
    } catch {
        return (New-OrchEvidencePart -Name 'log' -Status 'failed' -Reason $_.Exception.Message -Files @() -Counts ([ordered]@{}) -Ms ([int]$clock.ElapsedMilliseconds) -Detail @($_.Exception.Message))
    }
    $body = (@($selection.Lines) -join [Environment]::NewLine); if ($body.Length -gt 0) { $body += [Environment]::NewLine }
    [IO.File]::WriteAllText((Join-Path $Context.PackDir 'editor-log.txt'), $body, $script:OrchEvidenceUtf8)
    $kept = @($selection.Lines).Count
    $counts = [ordered]@{ windowStart = [long]$window.Start; windowEnd = [long]$window.End; readBytes = [int]$window.Read; matched = [int]$selection.Matched; kept = [int]$kept; dropped = [int]$selection.Dropped; restartedFromZero = [bool]$window.Restarted }
    $detail.Add(('window start={0} end={1} read={2} bytes' -f $window.Start, $window.End, $window.Read))
    $detail.Add(('matched={0} kept={1} dropped={2}' -f $selection.Matched, $kept, $selection.Dropped))
    if ($window.Restarted) { $detail.Add('editor log shrank (editor restart); read from 0') } elseif ($Context.SinceCursor -and $window.Previous -lt 0) { $detail.Add('no saved cursor; read from 0') }
    foreach ($line in @($selection.Lines)) { $detail.Add([string]$line) }
    $note = ('matched={0} kept={1} dropped={2} window={3}..{4}' -f $selection.Matched, $kept, $selection.Dropped, $window.Start, $window.End)
    return (New-OrchEvidencePart -Name 'log' -Status 'ok' -Reason '' -Files @('editor-log.txt') -Counts $counts -Ms ([int]$clock.ElapsedMilliseconds) -Detail @($detail.ToArray()) -HeaderNote $note)
}

function Invoke-OrchEvidenceJobsPart {
    param($Context)
    $clock = [Diagnostics.Stopwatch]::StartNew(); $detail = New-Object 'System.Collections.Generic.List[string]'
    $files = New-Object 'System.Collections.Generic.List[string]'; $truncated = New-Object 'System.Collections.Generic.List[string]'
    $counts = [ordered]@{ running = ''; ok = ''; error = ''; truncated = @() }; $jobText = ''
    $candidates = @(@{ Source = (Join-Path $Context.JobsDir 'last-job.txt'); Name = 'last-job.txt' }, @{ Source = (Join-Path $Context.JobsDir 'last-step.json'); Name = 'last-step.json' })
    try {
        foreach ($item in $candidates) {
            if (-not [IO.File]::Exists([string]$item.Source)) { continue }
            $read = Read-OrchEvidenceTextCapped -Path ([string]$item.Source) -MaxBytes 65536
            [IO.File]::WriteAllText((Join-Path $Context.PackDir ([string]$item.Name)), $read.Text, $script:OrchEvidenceUtf8)
            $files.Add([string]$item.Name); if ($item.Name -eq 'last-job.txt') { $jobText = $read.Text }; if ($read.Truncated) { $truncated.Add([string]$item.Name) }
            $detail.Add(('{0}: bytes={1} truncated={2}' -f $item.Name, $read.Bytes, $read.Truncated))
        }
    } catch {
        return (New-OrchEvidencePart -Name 'jobs' -Status 'failed' -Reason $_.Exception.Message -Files @($files.ToArray()) -Counts $counts -Ms ([int]$clock.ElapsedMilliseconds) -Detail @($_.Exception.Message))
    }
    if ($jobText -ne '') {
        foreach ($field in @('running', 'ok', 'error')) {
            $match = [regex]::Match($jobText, '(?im)^\s*' + $field + '\s*=(.*)$'); if ($match.Success) { $counts[$field] = $match.Groups[1].Value.Trim() }
        }
        $detail.Insert(0, ('running={0} ok={1} error={2}' -f $counts.running, $counts.ok, $counts.error))
    }
    $counts.truncated = @($truncated.ToArray())
    if ($files.Count -eq 0) { return (New-OrchEvidencePart -Name 'jobs' -Status 'skipped' -Reason 'no job files' -Files @() -Counts $counts -Ms ([int]$clock.ElapsedMilliseconds) -Detail @('skipped: no job files')) }
    $note = ('running={0} ok={1} error={2}' -f $counts.running, $counts.ok, $counts.error); if ($truncated.Count -gt 0) { $note += ' truncated=' + (@($truncated) -join ',') }
    return (New-OrchEvidencePart -Name 'jobs' -Status 'ok' -Reason '' -Files @($files.ToArray()) -Counts $counts -Ms ([int]$clock.ElapsedMilliseconds) -Detail @($detail.ToArray()) -HeaderNote $note)
}

function New-OrchEvidenceLabRoot {
    param($Context)
    if (Test-OrchUnderTestState $Context.Root) { return }
    if (-not [IO.Directory]::Exists($Context.LabRoot)) { $null = New-Item -ItemType Directory -Path $Context.LabRoot -Force }
}

function Invoke-OrchEvidenceRecipe {
    param($Context, [string] $RecipeId)
    New-OrchEvidenceLabRoot $Context
    $arguments = New-Object 'System.Collections.Generic.List[string]'
    foreach ($value in @('Run', '-Recipe', $RecipeId, '-Slot', $Context.Slot, '-StateRoot', $Context.Root, '-LabRoot', $Context.LabRoot, '-Json')) { $arguments.Add([string]$value) }
    if (-not [string]::IsNullOrWhiteSpace($Context.TestExecutor)) { $arguments.Add('-TestExecutorPath'); $arguments.Add($Context.TestExecutor) }
    $call = Invoke-OrchCapturedProcess -Exe (Join-Path $PSScriptRoot 'Invoke-OrchRecipe.ps1') -Arguments @($arguments.ToArray())
    $document = ConvertFrom-OrchEvidenceJson $call.Stdout; $runDir = ''; $errorCode = ''
    if ($null -ne $document -and $null -ne $document.artifacts) { $runDir = [string]$document.artifacts.runDir }
    if ($null -ne $document) { $errorCode = [string]$document.errorCode }
    return [pscustomobject]@{ Exit = [int]$call.ExitCode; Document = $document; RunDir = $runDir; ErrorCode = $errorCode; Stdout = [string]$call.Stdout; Stderr = [string]$call.Stderr }
}

function Copy-OrchEvidenceRunResult {
    param($Context, $Call, [string] $Name)
    if ([string]::IsNullOrWhiteSpace($Call.RunDir)) { return $false }
    $source = Join-Path $Call.RunDir 'result.json'
    if (-not [IO.File]::Exists($source)) { return $false }
    [IO.File]::Copy($source, (Join-Path $Context.PackDir $Name), $true); return $true
}

function Get-OrchEvidenceRecipeFailure {
    param($Context, $Call, [string] $Name, [string] $ResultName)
    $files = New-Object 'System.Collections.Generic.List[string]'; if (Copy-OrchEvidenceRunResult $Context $Call $ResultName) { $files.Add($ResultName) }
    $reason = "exit $($Call.Exit)"; if ($Call.ErrorCode -ne '') { $reason += " ($($Call.ErrorCode))" }; if ($Call.Stderr -ne '') { $reason += ': ' + (Get-OrchEvidenceHead $Call.Stderr) }
    $status = 'failed'; if ($Call.Exit -eq 6) { $status = 'blocked' }
    return (New-OrchEvidencePart -Name $Name -Status $status -Reason $reason -Files @($files.ToArray()) -Counts ([ordered]@{ exit = [int]$Call.Exit }) -Ms 0 -Detail @($Name + ': ' + $reason))
}

function Read-OrchEvidenceConsoleCounts {
    param($Context)
    $counts = [ordered]@{ errors = 0; warnings = 0; returned = 0; cursor = ''; errorLines = 0 }
    $delta = $null; $deltaPath = Join-Path $Context.PackDir 'console-delta.json'
    if ([IO.File]::Exists($deltaPath)) { $delta = ConvertFrom-OrchEvidenceJson ([IO.File]::ReadAllText($deltaPath, [Text.Encoding]::UTF8)) }
    if ($null -ne $delta) { $counts.errors = [int]$delta.errors; $counts.warnings = [int]$delta.warnings; $counts.returned = [int]$delta.returned; $counts.cursor = [string]$delta.cursor }
    return [pscustomobject]@{ Counts = $counts; Delta = $delta }
}

function Get-OrchEvidenceConsoleErrors {
    param($Context, $Delta)
    $errorLines = New-Object 'System.Collections.Generic.List[string]'
    $txtPath = Join-Path $Context.PackDir 'console-delta.txt'
    if ([IO.File]::Exists($txtPath)) {
        foreach ($line in [IO.File]::ReadAllLines($txtPath, [Text.Encoding]::UTF8)) { if ($line -match '^\[(error|exception|assert)\]' -and $errorLines.Count -lt 20) { $errorLines.Add($line) } }
    } elseif ($null -ne $Delta) {
        foreach ($entry in @($Delta.entries)) { if ([string]$entry.level -match '(?i)^(error|exception|assert)' -and $errorLines.Count -lt 20) { $errorLines.Add('[' + [string]$entry.level + '] ' + [string]$entry.message) } }
    }
    return @($errorLines.ToArray())
}

function Invoke-OrchEvidenceConsolePart {
    param($Context)
    if ([string]::IsNullOrWhiteSpace($Context.Slot)) { return (New-OrchEvidencePart -Name 'console' -Status 'skipped' -Reason 'no slot' -Files @() -Counts ([ordered]@{}) -Ms 0 -Detail @('skipped: no slot')) }
    $clock = [Diagnostics.Stopwatch]::StartNew(); $call = Invoke-OrchEvidenceRecipe $Context 'unity.console-delta'
    if ($call.Exit -ne 0 -or [string]::IsNullOrWhiteSpace($call.RunDir)) { $part = Get-OrchEvidenceRecipeFailure $Context $call 'console' 'console-result.json'; if ($call.Exit -eq 0) { $part.Status = 'failed'; $part.Reason = 'recipe run directory missing'; $part.HeaderNote = $part.Reason }; $part.Ms = [int]$clock.ElapsedMilliseconds; return $part }
    $files = New-Object 'System.Collections.Generic.List[string]'
    foreach ($name in @('console-delta.txt', 'console-delta.json')) {
        $source = Join-Path $call.RunDir $name
        if ([IO.File]::Exists($source)) { [IO.File]::Copy($source, (Join-Path $Context.PackDir $name), $true); $files.Add($name) }
    }
    if (Copy-OrchEvidenceRunResult $Context $call 'console-result.json') { $files.Add('console-result.json') }
    if ($files.Count -lt 2) { $part = Get-OrchEvidenceRecipeFailure $Context $call 'console' 'console-result.json'; $part.Reason = 'console delta output missing'; $part.HeaderNote = $part.Reason; $part.Files = @($files.ToArray()); $part.Ms = [int]$clock.ElapsedMilliseconds; return $part }
    $read = Read-OrchEvidenceConsoleCounts $Context; $counts = $read.Counts
    $errorLines = @(Get-OrchEvidenceConsoleErrors $Context $read.Delta); $counts.errorLines = $errorLines.Count
    $detail = New-Object 'System.Collections.Generic.List[string]'
    $detail.Add(('errors={0} warnings={1} returned={2} cursor={3}' -f $counts.errors, $counts.warnings, $counts.returned, $counts.cursor))
    foreach ($line in $errorLines) { $detail.Add([string]$line) }
    $note = ('errors={0} warnings={1}' -f $counts.errors, $counts.warnings)
    return (New-OrchEvidencePart -Name 'console' -Status 'ok' -Reason '' -Files @($files.ToArray()) -Counts $counts -Ms ([int]$clock.ElapsedMilliseconds) -Detail @($detail.ToArray()) -HeaderNote $note)
}

function Invoke-OrchEvidenceShotPart {
    param($Context)
    if ([string]::IsNullOrWhiteSpace($Context.Slot)) { return (New-OrchEvidencePart -Name 'shot' -Status 'skipped' -Reason 'no slot' -Files @() -Counts ([ordered]@{}) -Ms 0 -Detail @('skipped: no slot')) }
    $clock = [Diagnostics.Stopwatch]::StartNew(); $recipe = 'unity.screenshot-camera'; $pngName = 'screenshot-camera.png'
    if ($Context.Shot -eq 'sceneview') { $recipe = 'unity.screenshot-sceneview'; $pngName = 'screenshot-sceneview.png' }
    $call = Invoke-OrchEvidenceRecipe $Context $recipe
    if ($call.Exit -ne 0) { $part = Get-OrchEvidenceRecipeFailure $Context $call 'shot' 'shot-result.json'; $part.Ms = [int]$clock.ElapsedMilliseconds; return $part }
    $files = New-Object 'System.Collections.Generic.List[string]'; if (Copy-OrchEvidenceRunResult $Context $call 'shot-result.json') { $files.Add('shot-result.json') }
    $source = ''; if (-not [string]::IsNullOrWhiteSpace($call.RunDir)) { $source = Join-Path $call.RunDir $pngName }
    if ($source -eq '' -or -not [IO.File]::Exists($source)) { $part = Get-OrchEvidenceRecipeFailure $Context $call 'shot' 'shot-result.json'; $part.Reason = "screenshot output missing: $pngName"; $part.HeaderNote = $part.Reason; $part.Ms = [int]$clock.ElapsedMilliseconds; return $part }
    $dest = Join-Path $Context.PackDir $pngName; [IO.File]::Copy($source, $dest, $true); $files.Add($pngName)
    $size = (Get-Item -LiteralPath $dest -Force).Length; $width = 0; $height = 0
    $stream = [IO.File]::Open($dest, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try { $pngBytes = New-Object 'System.Byte[]' 24; $pngRead = $stream.Read($pngBytes, 0, 24) } finally { $stream.Dispose() }
    if ($pngRead -ge 24 -and $pngBytes[0] -eq 137 -and $pngBytes[1] -eq 80 -and $pngBytes[2] -eq 78 -and $pngBytes[3] -eq 71) {
        $width = ([int]$pngBytes[16] -shl 24) -bor ([int]$pngBytes[17] -shl 16) -bor ([int]$pngBytes[18] -shl 8) -bor [int]$pngBytes[19]
        $height = ([int]$pngBytes[20] -shl 24) -bor ([int]$pngBytes[21] -shl 16) -bor ([int]$pngBytes[22] -shl 8) -bor [int]$pngBytes[23]
    }
    $counts = [ordered]@{ bytes = [long]$size; width = [int]$width; height = [int]$height }; $detail = @(('file={0} bytes={1} {2}x{3}' -f $pngName, $size, $width, $height))
    $note = ('{0}x{1} bytes={2}' -f $width, $height, $size)
    $part = New-OrchEvidencePart -Name 'shot' -Status 'ok' -Reason '' -Files @($files.ToArray()) -Counts $counts -Ms ([int]$clock.ElapsedMilliseconds) -Detail $detail -HeaderNote $note
    if ($width -le 0 -or $height -le 0) { $part.Status = 'failed'; $part.Reason = 'PNG dimensions could not be read'; $part.HeaderNote = $part.Reason }
    return $part
}

function Invoke-OrchEvidenceProbePart {
    param($Context)
    if ([string]::IsNullOrWhiteSpace($Context.Slot)) { return (New-OrchEvidencePart -Name 'probe' -Status 'skipped' -Reason 'no slot' -Files @() -Counts ([ordered]@{}) -Ms 0 -Detail @('skipped: no slot')) }
    $clock = [Diagnostics.Stopwatch]::StartNew(); $probeFile = Join-Path $Context.PackDir 'queue-probe.cs'
    [IO.File]::WriteAllText($probeFile, 'return Zombera.Editor.WorldProbeRunner.QueueProbe("' + $Context.Probe + '");' + [Environment]::NewLine, $script:OrchEvidenceUtf8)
    $arguments = New-Object 'System.Collections.Generic.List[string]'
    foreach ($value in @('-EvalFile', $probeFile, '-Slot', $Context.Slot, '-StateRoot', $Context.Root, '-OrchRoot', $Context.Root, '-ProjectPath', $Context.ProjectPath)) { $arguments.Add([string]$value) }
    if (-not [string]::IsNullOrWhiteSpace($Context.TestUnityExe)) { $arguments.Add('-UnityExe'); $arguments.Add($Context.TestUnityExe) }
    $call = Invoke-OrchCapturedProcess -Exe (Join-Path (Split-Path $PSScriptRoot -Parent) 'Run-UnityJob.ps1') -Arguments @($arguments.ToArray())
    if ($call.ExitCode -ne 0) {
        $reason = "exit $($call.ExitCode)"; if ($call.Stderr -ne '') { $reason += ': ' + (Get-OrchEvidenceHead $call.Stderr) }
        $status = 'failed'; if ($call.ExitCode -eq 6) { $status = 'blocked' }
        return (New-OrchEvidencePart -Name 'probe' -Status $status -Reason $reason -Files @('queue-probe.cs') -Counts ([ordered]@{ exit = [int]$call.ExitCode }) -Ms ([int]$clock.ElapsedMilliseconds) -Detail @('probe: ' + $reason))
    }
    $report = Join-Path $Context.ProbesDir ($Context.Probe + '.txt')
    if (-not [IO.File]::Exists($report)) { return (New-OrchEvidencePart -Name 'probe' -Status 'failed' -Reason "probe report not found: $report" -Files @('queue-probe.cs') -Counts ([ordered]@{ exit = 0 }) -Ms ([int]$clock.ElapsedMilliseconds) -Detail @("probe: report not found: $report")) }
    $read = Read-OrchEvidenceTextCapped -Path $report -MaxBytes 65536; $destName = $Context.Probe + '.txt'
    [IO.File]::WriteAllText((Join-Path $Context.PackDir $destName), $read.Text, $script:OrchEvidenceUtf8)
    $counts = [ordered]@{ bytes = [long]$read.Bytes; truncated = [bool]$read.Truncated; exit = 0 }; $note = ('name={0} bytes={1}' -f $Context.Probe, $read.Bytes)
    if ($read.Truncated) { $note += ' truncated' }
    return (New-OrchEvidencePart -Name 'probe' -Status 'ok' -Reason '' -Files @('queue-probe.cs', $destName) -Counts $counts -Ms ([int]$clock.ElapsedMilliseconds) -Detail @(('report={0} bytes={1} truncated={2}' -f $destName, $read.Bytes, $read.Truncated)) -HeaderNote $note)
}

function Get-OrchEvidenceSummaryText {
    param([string[]] $Header, [object[]] $Sections, [string] $Footer)
    $builder = New-Object System.Text.StringBuilder
    foreach ($line in $Header) { [void]$builder.AppendLine($line) }
    foreach ($section in $Sections) {
        [void]$builder.AppendLine(''); [void]$builder.AppendLine('## ' + $section.Title)
        foreach ($line in $section.Lines) { [void]$builder.AppendLine([string]$line) }
    }
    if (-not [string]::IsNullOrEmpty($Footer)) { [void]$builder.AppendLine($Footer) }
    return $builder.ToString()
}

function Remove-OrchEvidenceLongestSection {
    param([object[]] $Sections)
    $target = $null; $longest = 0
    foreach ($section in $Sections) {
        $length = 0; foreach ($line in $section.Lines) { $length += ([string]$line).Length + 1 }
        if ($length -gt $longest) { $longest = $length; $target = $section }
    }
    if ($null -eq $target -or $longest -le 0) { return $false }
    $remove = [Math]::Max(1, [int][Math]::Ceiling($target.Lines.Count / 2))
    if ($remove -ge $target.Lines.Count) { $target.Lines.Clear() } else { $target.Lines.RemoveRange($target.Lines.Count - $remove, $remove) }
    return $true
}

function Write-OrchEvidenceSummary {
    param([string] $Path, [object[]] $Results, [int] $TokenCap, [string] $PackDir)
    $header = @()
    foreach ($result in $Results) {
        $note = [string]$result.HeaderNote; if ([string]::IsNullOrWhiteSpace($note)) { $note = [string]$result.Reason }
        if ([string]::IsNullOrWhiteSpace($note)) { $line = "$($result.Name): $($result.Status)" } else { $line = "$($result.Name): $($result.Status) ($note)" }
        if ($line.Length -gt 100) { $line = $line.Substring(0, 97) + '...' }
        $header += $line
    }
    $sections = @()
    foreach ($result in $Results) {
        $lines = New-Object 'System.Collections.Generic.List[string]'; foreach ($line in @($result.Detail)) { $lines.Add([string]$line) }
        $sections += [pscustomobject]@{ Title = $result.Name; Lines = $lines }
    }
    $text = Get-OrchEvidenceSummaryText -Header $header -Sections $sections -Footer ''
    if ([int][Math]::Ceiling($text.Length / 4.0) -le $TokenCap) { [IO.File]::WriteAllText($Path, $text, $script:OrchEvidenceUtf8); return }
    $footer = "(trimmed to $TokenCap tokens; full files in $PackDir)"
    while ([int][Math]::Ceiling(($text + [Environment]::NewLine + $footer + [Environment]::NewLine).Length / 4.0) -gt $TokenCap) {
        if (-not (Remove-OrchEvidenceLongestSection $sections)) { break }
        $text = Get-OrchEvidenceSummaryText -Header $header -Sections $sections -Footer ''
    }
    [IO.File]::WriteAllText($Path, (Get-OrchEvidenceSummaryText -Header $header -Sections $sections -Footer $footer), $script:OrchEvidenceUtf8)
}

function Invoke-OrchEvidenceCollect {
    param([string[]] $Tokens, [string] $Root, [string] $Actor)
    $options = ConvertTo-OrchEvidenceOptions $Tokens
    $context = New-OrchEvidenceContext -Options $options -Root $Root -Actor $Actor -PackDir ''
    $packDir = New-OrchEvidencePackDir $context.OutRoot; $context.PackDir = $packDir
    $results = New-Object 'System.Collections.Generic.List[object]'
    foreach ($name in @($context.Parts)) {
        try {
            if ($name -eq 'log') { $part = Invoke-OrchEvidenceLogPart $context }
            elseif ($name -eq 'jobs') { $part = Invoke-OrchEvidenceJobsPart $context }
            elseif ($name -eq 'console') { $part = Invoke-OrchEvidenceConsolePart $context }
            elseif ($name -eq 'shot') { $part = Invoke-OrchEvidenceShotPart $context }
            elseif ($name -eq 'probe') { $part = Invoke-OrchEvidenceProbePart $context }
            else { $part = New-OrchEvidencePart -Name $name -Status 'failed' -Reason 'unknown part' -Files @() -Counts ([ordered]@{}) -Ms 0 -Detail @('unknown part') }
        } catch { $part = New-OrchEvidencePart -Name $name -Status 'failed' -Reason $_.Exception.Message -Files @() -Counts ([ordered]@{}) -Ms 0 -Detail @($_.Exception.Message) }
        $results.Add($part)
    }
    $resultArray = @($results.ToArray()); $rows = @()
    foreach ($result in $resultArray) { $rows += [ordered]@{ name = [string]$result.Name; status = [string]$result.Status; reason = [string]$result.Reason; files = @($result.Files); counts = $result.Counts; ms = [int]$result.Ms } }
    $document = [ordered]@{ schema = 'orch.evidence/1'; utc = (Get-OrchUtc); slot = [string]$context.Slot; pack = $packDir; tokenCap = [int]$context.TokenCap; parts = @($rows) }
    [IO.File]::WriteAllText((Join-Path $packDir 'evidence.json'), ($document | ConvertTo-Json -Depth 8), $script:OrchEvidenceUtf8)
    Write-OrchEvidenceSummary -Path (Join-Path $packDir 'summary.md') -Results $resultArray -TokenCap $context.TokenCap -PackDir $packDir
    $code = 0
    if (@($resultArray | Where-Object { $_.Status -eq 'blocked' }).Count -gt 0) { $code = 6 } elseif (@($resultArray | Where-Object { $_.Status -eq 'failed' }).Count -gt 0) { $code = 1 }
    $script:OrchResultExit = $code; $summaryPath = Join-Path $packDir 'summary.md'
    return (New-OrchOutput @("pack: $packDir", "summary: $summaryPath") ([ordered]@{ pack = $packDir; summary = $summaryPath; exit = [int]$code; parts = $resultArray }))
}

function Invoke-OrchEvidenceLast {
    param([string[]] $Tokens, [string] $Root)
    $options = ConvertTo-OrchEvidenceOptions $Tokens
    foreach ($key in @($options.Keys)) { if ($key -ne 'outroot') { Throw-Orch 3 "orch evidence last does not take -$key" } }
    $outRoot = Get-OrchEvidenceText $options 'outroot' (Join-Path $Root 'evidence')
    if (-not [IO.Directory]::Exists($outRoot)) { Throw-Orch 1 "no evidence packs under $outRoot" }
    $packs = @(Get-ChildItem -LiteralPath $outRoot -Directory -Force | Where-Object { $_.Name -match '^\d{8}-\d{6}-[0-9a-f]{6}$' } |
        Sort-Object @{ Expression = { $_.LastWriteTimeUtc }; Descending = $true }, @{ Expression = { $_.Name }; Descending = $true })
    if ($packs.Count -eq 0) { Throw-Orch 1 "no evidence packs under $outRoot" }
    $summaryPath = Join-Path $packs[0].FullName 'summary.md'
    if (-not [IO.File]::Exists($summaryPath)) { Throw-Orch 1 "newest evidence pack has no summary.md: $($packs[0].FullName)" }
    return (New-OrchOutput @([IO.File]::ReadAllText($summaryPath, [Text.Encoding]::UTF8) -split "`r?`n") ([ordered]@{ pack = [string]$packs[0].FullName; summary = $summaryPath }))
}

function Invoke-OrchEvidenceCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root, [string] $Actor, [bool] $Explicit = $true)
    $name = ([string]$Verb).ToLowerInvariant()
    if ($name -eq '' -or $name -eq 'collect') { return (Invoke-OrchEvidenceCollect -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($name -eq 'last') { return (Invoke-OrchEvidenceLast -Tokens $Tokens -Root $Root) }
    Throw-Orch 3 "usage: unknown evidence command '$Verb'; use collect|last"
}
