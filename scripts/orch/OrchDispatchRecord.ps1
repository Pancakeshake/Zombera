# OrchDispatchRecord.ps1 - dispatch records, briefs, attribution and since-handoff.
# Windows PowerShell 5.1 only. Writes only under artifacts\orch\dispatch and the handoff.

if (-not (Test-Path function:Resolve-OrchDispatchDecision)) { . (Join-Path $PSScriptRoot 'OrchDispatchDecide.ps1') }
if (-not (Test-Path function:Write-OrchTextAtomic)) { . (Join-Path $PSScriptRoot 'OrchStoreWrite.ps1') }

function Get-OrchDispatchRootDir {
    param([string] $Root, [string] $Leaf)
    return (Join-Path (Join-Path (Join-Path (Join-Path $Root 'artifacts') 'orch') 'dispatch') $Leaf)
}
function Get-OrchDispatchRecordsDir { param([string] $Root) return (Get-OrchDispatchRootDir $Root 'records') }
function Get-OrchDispatchBriefsDir { param([string] $Root) return (Get-OrchDispatchRootDir $Root 'briefs') }
function Get-OrchDispatchAttributionPath { param([string] $Root) return (Join-Path (Join-Path (Join-Path (Join-Path $Root 'artifacts') 'orch') 'dispatch') 'attribution.json') }

function New-OrchDispatchId {
    param([string] $Root)
    $dir = Get-OrchDispatchRecordsDir $Root
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmssfff', [Globalization.CultureInfo]::InvariantCulture)
    $n = 1
    if ([IO.Directory]::Exists($dir)) {
        foreach ($f in @([IO.Directory]::GetFiles($dir, "$stamp-*.json"))) {
            $base = [IO.Path]::GetFileNameWithoutExtension($f); $dash = $base.LastIndexOf('-')
            if ($dash -lt 0) { continue }
            $parsed = 0
            if ([int]::TryParse($base.Substring($dash + 1), [ref]$parsed) -and $parsed -ge $n) { $n = $parsed + 1 }
        }
    }
    return ($stamp + '-' + [string]$n)
}

function Merge-OrchDispatchFields {
    param($Record, $Fields)
    if ($null -eq $Fields) { return }
    if ($Fields -is [System.Collections.IDictionary]) { foreach ($k in @($Fields.Keys)) { $Record[[string]$k] = $Fields[$k] }; return }
    foreach ($p in @($Fields.PSObject.Properties)) { $Record[[string]$p.Name] = $p.Value }
}

function New-OrchDispatchRecord {
    param([string] $Root, $Match, [string] $Task, [int] $UserSeq = 0, [string] $Actor = '',
        [string] $State = 'recorded', $Launch = $null, $Extra = $null, [string] $Id = '')
    if ([string]::IsNullOrWhiteSpace($Id)) { $Id = New-OrchDispatchId $Root }
    $dir = Get-OrchDispatchRecordsDir $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $score = 0.0
    try { $score = [double](Get-OrchDispatchProp $Match 'score' 0) } catch { $score = 0.0 }
    $rankedBy = [string](Get-OrchDispatchProp $Match 'ranker' '')
    if ([string]::IsNullOrWhiteSpace($rankedBy)) { $rankedBy = [string](Get-OrchDispatchProp $Match 'rankedBy' '') }
    if ([string]::IsNullOrWhiteSpace($rankedBy)) { $rankedBy = 'code' }
    $record = [ordered]@{
        id = $Id; task = [string]$Task; target = (Get-OrchDispatchName (Get-OrchDispatchProp $Match 'target' $null))
        decision = [string](Get-OrchDispatchProp $Match 'decision' ''); score = $score
        reason = [string](Get-OrchDispatchProp $Match 'reason' ''); runnerUp = (Get-OrchDispatchName (Get-OrchDispatchProp $Match 'runnerUp' $null))
        userSeq = [int]$UserSeq; actor = [string]$Actor; state = [string]$State; rankedBy = $rankedBy; createdUtc = (Get-OrchDispatchUtc)
    }
    Merge-OrchDispatchFields $record $Launch
    Merge-OrchDispatchFields $record $Extra
    $record['id'] = $Id
    $path = Join-Path $dir ($Id + '.json')
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $record -Depth 8) + "`n")
    $record['path'] = $path
    return [pscustomobject]$record
}

function Read-OrchDispatchRecord {
    param([string] $Root = '', [Alias('RecordId')] [string] $Id = '', [Alias('RecordPath')] [string] $Path = '')
    if ([string]::IsNullOrWhiteSpace($Path) -and [string]::IsNullOrWhiteSpace($Id) -and
        -not [string]::IsNullOrWhiteSpace($Root) -and $Root -like '*.json' -and [IO.File]::Exists($Root)) { $Path = $Root; $Root = '' }
    if ([string]::IsNullOrWhiteSpace($Path)) {
        if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($Id)) { return $null }
        $leaf = [string]$Id; if (-not $leaf.EndsWith('.json')) { $leaf += '.json' }
        $Path = Join-Path (Get-OrchDispatchRecordsDir $Root) $leaf
    }
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { return $null }
    if ($null -eq $obj -or $obj -is [array]) { return $null }
    $id = [IO.Path]::GetFileNameWithoutExtension($Path)
    $null = $obj | Add-Member -NotePropertyName id -NotePropertyValue $id -Force
    $null = $obj | Add-Member -NotePropertyName path -NotePropertyValue $Path -Force
    return $obj
}

function Get-OrchDispatchRecords {
    param([string] $Root, [string] $State = '', [string] $Target = '')
    $dir = Get-OrchDispatchRecordsDir $Root
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    $out = @()
    foreach ($f in @([IO.Directory]::GetFiles($dir, '*.json') | Sort-Object)) {
        $rec = Read-OrchDispatchRecord -Path $f
        if ($null -eq $rec) { continue }
        if (-not [string]::IsNullOrWhiteSpace($State) -and [string]$rec.state -ne $State) { continue }
        if (-not [string]::IsNullOrWhiteSpace($Target) -and [string]$rec.target -ne $Target) { continue }
        $out += $rec
    }
    return @($out)
}

function Get-OrchDispatchPathKey {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    $p = [string]$Path
    try { $p = [IO.Path]::GetFullPath($p) } catch { }
    return $p.TrimEnd('\', '/').ToLowerInvariant()
}

function Get-OrchDispatchRecordByRun {
    param([string] $Root, [Alias('RunDir', 'Run', 'Path')] [string] $RunPath = '')
    if ([string]::IsNullOrWhiteSpace($RunPath)) { return $null }
    $want = Get-OrchDispatchPathKey $RunPath; $found = $null
    foreach ($rec in @(Get-OrchDispatchRecords $Root)) {
        $run = [string](Get-OrchDispatchProp $rec 'runDir' '')
        if (-not [string]::IsNullOrWhiteSpace($run) -and (Get-OrchDispatchPathKey $run) -eq $want) { $found = $rec }
    }
    return $found
}

function Write-OrchDispatchBrief {
    param([string] $Root, $Match, [string] $Task, [string] $Id = '', [string] $RecordId = '')
    if ([string]::IsNullOrWhiteSpace($Id)) { $Id = $RecordId }
    if ([string]::IsNullOrWhiteSpace($Id)) { $Id = [guid]::NewGuid().ToString('N') }
    $safe = [regex]::Replace($Id, '[^A-Za-z0-9._-]', '-')
    $dir = Get-OrchDispatchBriefsDir $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $handoffPath = [string](Get-OrchDispatchProp $Match 'seedHandoff' '')
    if ([string]::IsNullOrWhiteSpace($handoffPath) -or -not [IO.File]::Exists($handoffPath)) { $handoffPath = Get-OrchDispatchClosestHandoff $Match $Root }
    $handoffText = ''
    if (-not [string]::IsNullOrWhiteSpace($handoffPath) -and [IO.File]::Exists($handoffPath)) {
        try { $handoffText = [IO.File]::ReadAllText($handoffPath, [Text.Encoding]::UTF8) } catch { $handoffText = '' }
    }
    $text = ''
    if (-not [string]::IsNullOrWhiteSpace($handoffText)) {
        $text = $handoffText
        if (-not $text.EndsWith("`n")) { $text += "`r`n" }
        $text += "`r`n"
    }
    $score = 0.0
    try { $score = [double](Get-OrchDispatchProp $Match 'score' 0) } catch { $score = 0.0 }
    $text += "# Dispatch task`r`n`r`n" + [string]$Task + "`r`n`r`n## Dispatch`r`n"
    $text += '- target: ' + (Get-OrchDispatchName (Get-OrchDispatchProp $Match 'target' $null)) + "`r`n"
    $text += '- decision: ' + [string](Get-OrchDispatchProp $Match 'decision' '') + "`r`n"
    $text += '- score: ' + $score.ToString('0.###', [Globalization.CultureInfo]::InvariantCulture) + "`r`n"
    $text += '- reason: ' + [string](Get-OrchDispatchProp $Match 'decisionReason' '') + "`r`n"
    $text += '- runner-up: ' + (Get-OrchDispatchName (Get-OrchDispatchProp $Match 'runnerUp' $null)) + "`r`n"
    if (-not [string]::IsNullOrWhiteSpace($handoffPath)) { $text += '- handoff: ' + $handoffPath + "`r`n" }
    $path = Join-Path $dir ($safe + '.md')
    Write-OrchTextAtomic -Path $path -Text $text
    return [pscustomobject]@{ path = $path; text = $text }
}

function ConvertTo-OrchDispatchMap {
    param($Object)
    $map = @{}
    if ($null -eq $Object) { return $map }
    if ($Object -is [System.Collections.IDictionary]) { foreach ($k in @($Object.Keys)) { $map[[string]$k] = $Object[$k] }; return $map }
    foreach ($p in @($Object.PSObject.Properties)) { $map[[string]$p.Name] = $p.Value }
    return $map
}

function Get-OrchDispatchAttribution {
    param([string] $Root)
    $path = Get-OrchDispatchAttributionPath $Root; $runs = @{}; $records = @{}
    if ([IO.File]::Exists($path)) {
        try { $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { $obj = $null }
        if ($null -ne $obj) {
            $runs = ConvertTo-OrchDispatchMap (Get-OrchDispatchProp $obj 'runs' $null)
            $records = ConvertTo-OrchDispatchMap (Get-OrchDispatchProp $obj 'records' $null)
        }
    }
    return [pscustomobject]@{ path = $path; runs = $runs; records = $records }
}

function Add-OrchDispatchAttribution {
    param([string] $Root, [Alias('RunDir', 'Run')] [string] $RunPath = '', [string] $Chat = '', [string] $RecordId = '')
    $path = Get-OrchDispatchAttributionPath $Root; $runs = @{}; $records = @{}; $other = [ordered]@{}
    if ([IO.File]::Exists($path)) {
        try { $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { $obj = $null }
        if ($null -ne $obj) {
            $runs = ConvertTo-OrchDispatchMap (Get-OrchDispatchProp $obj 'runs' $null)
            $records = ConvertTo-OrchDispatchMap (Get-OrchDispatchProp $obj 'records' $null)
            foreach ($p in @($obj.PSObject.Properties)) { if ([string]$p.Name -notin @('runs', 'records')) { $other[[string]$p.Name] = $p.Value } }
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($RunPath) -and -not [string]::IsNullOrWhiteSpace($Chat)) { $runs[$RunPath] = $Chat }
    if (-not [string]::IsNullOrWhiteSpace($RecordId) -and -not [string]::IsNullOrWhiteSpace($Chat)) { $records[$RecordId] = $Chat }
    $out = [ordered]@{}
    foreach ($k in @($other.Keys)) { $out[$k] = $other[$k] }
    $out['runs'] = $runs; $out['records'] = $records
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $out -Depth 8) + "`n")
    return [pscustomobject]@{ path = $path; runs = $runs; records = $records }
}

function Get-OrchDispatchSummaryField {
    param([string] $Summary, [string] $Kind)
    if ($Kind -eq 'commit') {
        foreach ($pattern in @('(?im)^\s*commit(?:ted)?\s*[:=]?\s*([0-9a-f]{7,40})\b', '(?im)\bcommit(?:ted)?\b[^\r\n]*?\b([0-9a-f]{7,40})\b', '(?im)^\s*([0-9a-f]{7,40})\s+commit\b')) {
            $m = [regex]::Match($Summary, $pattern); if ($m.Success) { return [string]$m.Groups[1].Value }
        }
        return ''
    }
    foreach ($pattern in @('(?im)^\s*(?:files?\s+changed|changed\s+files|files?)\s*[:=]\s*(.+)$', '(?im)^\s*lab changes\s*:\s*(.+)$', '(?ims)^\s*#{1,6}\s*(?:files?\s+changed|changed\s+files)\s*$(.*?)(?=^\s*#{1,6}\s|\z)')) {
        $m = [regex]::Match($Summary, $pattern)
        if ($m.Success) {
            $value = ([string]$m.Groups[1].Value).Trim() -replace '\s*\r?\n\s*', '; '
            if ($value.Length -gt 400) { $value = $value.Substring(0, 400) + '...' }
            return $value
        }
    }
    return ''
}

function Save-OrchDispatchRecord {
    param($Record)
    $json = [ordered]@{}
    foreach ($p in @($Record.PSObject.Properties)) { if ([string]$p.Name -ne 'path') { $json[[string]$p.Name] = $p.Value } }
    Write-OrchTextAtomic -Path ([string]$Record.path) -Text ((ConvertTo-Json -InputObject $json -Depth 8) + "`n")
}

function Update-OrchDispatchRecords {
    param([string] $Root)
    $updated = @(); $skipped = @()
    foreach ($rec in @(Get-OrchDispatchRecords $Root)) {
        $id = [string]$rec.id
        $isLaunched = (ConvertTo-OrchDispatchBool (Get-OrchDispatchProp $rec 'launched' $false)) -or ([string]$rec.state -eq 'launched')
        if (-not $isLaunched) { $skipped += $id; continue }
        if (ConvertTo-OrchDispatchBool (Get-OrchDispatchProp $rec 'sinceHandoff' $false)) { $skipped += $id; continue }
        $runDir = [string](Get-OrchDispatchProp $rec 'runDir' '')
        if ([string]::IsNullOrWhiteSpace($runDir)) { $skipped += $id; continue }
        $summaryPath = Join-Path $runDir 'summary.txt'
        if (-not [IO.File]::Exists($summaryPath)) { $skipped += $id; continue }
        try { $summary = [IO.File]::ReadAllText($summaryPath, [Text.Encoding]::UTF8) } catch { $skipped += $id; continue }
        $exitMatch = [regex]::Match($summary, '(?im)^\s*exit\s*:\s*(-?\d+)')
        if (-not $exitMatch.Success) { $skipped += $id; continue }
        $target = [string](Get-OrchDispatchProp $rec 'target' '')
        if ([string]::IsNullOrWhiteSpace($target)) { $skipped += $id; continue }
        $leaf = [IO.Path]::GetFileName($target); if (-not $leaf.EndsWith('.md')) { $leaf += '.md' }
        $handoffPath = Join-Path (Join-Path $Root 'handoff') $leaf
        if (-not [IO.File]::Exists($handoffPath)) { $skipped += $id; continue }
        try { $handoff = [IO.File]::ReadAllText($handoffPath, [Text.Encoding]::UTF8) } catch { $skipped += $id; continue }
        if ($handoff.IndexOf('## Since handoff', [StringComparison]::OrdinalIgnoreCase) -ge 0 -and $handoff.IndexOf($id, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $rec | Add-Member -NotePropertyName sinceHandoff -NotePropertyValue $true -Force
            $rec | Add-Member -NotePropertyName sinceHandoffUtc -NotePropertyValue (Get-OrchDispatchUtc) -Force
            Save-OrchDispatchRecord $rec; $skipped += $id; continue
        }
        $block = "## Since handoff`r`n- record: $id`r`n- run: $runDir`r`n- result: exit " + [string]$exitMatch.Groups[1].Value + "`r`n"
        $commit = Get-OrchDispatchSummaryField $summary 'commit'
        if (-not [string]::IsNullOrWhiteSpace($commit)) { $block += '- commit: ' + $commit + "`r`n" }
        $files = Get-OrchDispatchSummaryField $summary 'files'
        if (-not [string]::IsNullOrWhiteSpace($files)) { $block += '- files changed: ' + $files + "`r`n" }
        if (-not $handoff.EndsWith("`n")) { $handoff += "`r`n" }
        $handoff += "`r`n" + $block
        Write-OrchTextAtomic -Path $handoffPath -Text $handoff
        $rec | Add-Member -NotePropertyName sinceHandoff -NotePropertyValue $true -Force
        $rec | Add-Member -NotePropertyName sinceHandoffUtc -NotePropertyValue (Get-OrchDispatchUtc) -Force
        Save-OrchDispatchRecord $rec; $updated += $id
    }
    return [pscustomobject]@{ updated = @($updated); skipped = @($skipped) }
}
