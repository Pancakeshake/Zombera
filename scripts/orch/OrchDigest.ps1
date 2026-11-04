# OrchDigest.ps1 - a worker's changed paths, signatures, area file and digest mail.
# Windows PowerShell 5.1 only. A digest carries paths and names, never the diff body.

if (-not (Get-Command Test-OrchGlobMatch -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1') }
if (-not (Get-Command Get-OrchMailUtc -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchMailbox.ps1') }

function ConvertFrom-OrchGitDocument {
    param([string] $Status, [string] $Rest)
    $path = $Rest
    if ($Status -match 'R' -and $Rest -match ' -> ') { $path = ($Rest -split ' -> ')[-1] }
    $path = $path.Trim()
    if ($path.StartsWith('"') -and $path.EndsWith('"') -and $path.Length -ge 2) {
        $path = $path.Substring(1, $path.Length - 2).Replace('\"', '"').Replace('\\', '\')
    }
    return (ConvertTo-OrchPathKey $path)
}

function Get-OrchLabChangedPaths {
    param([string] $Lab)
    $r = Invoke-OrchGitText $Lab @('status', '--porcelain', '--untracked-files=all')
    if ($r.exit -ne 0) { return @() }
    $paths = @()
    foreach ($line in @($r.lines)) {
        if ([string]::IsNullOrWhiteSpace($line) -or $line.Length -lt 4 -or $line[2] -ne ' ') { continue }
        $path = ConvertFrom-OrchGitDocument $line.Substring(0, 2) $line.Substring(3)
        if ([string]::IsNullOrWhiteSpace($path)) { continue }
        if ($path -match '^artifacts/agent-bridge(/|$)') { continue }
        $paths += $path
    }
    return @($paths | Sort-Object -Unique)
}

function Get-OrchPathAddedLines {
    param([string] $Lab, [string] $Path)
    $status = Invoke-OrchGitText $Lab @('status', '--porcelain', '--', $Path)
    $untracked = ($status.out -match '^\?\?' -or $status.out -match '^!!')
    $lines = @()
    if ($untracked) {
        $full = Join-Path $Lab ($Path -replace '/', '\')
        if ([IO.File]::Exists($full)) { $lines = @([IO.File]::ReadAllLines($full)) }
        return @($lines)
    }
    $diff = Invoke-OrchGitText $Lab @('diff', '-U0', '--no-color', 'HEAD', '--', $Path)
    foreach ($line in @($diff.lines)) {
        if ($line.StartsWith('+') -and -not $line.StartsWith('+++')) { $lines += $line.Substring(1) }
    }
    return @($lines)
}

function Get-OrchChangedSignatures {
    param([string] $Lab, [string[]] $Paths)
    $found = @()
    foreach ($path in @($Paths)) {
        $lines = @(Get-OrchPathAddedLines $Lab $path)
        if ($path -match '\.cs$') {
            foreach ($line in $lines) {
                foreach ($m in [regex]::Matches($line, '(?i)\b(public|internal)\s+(?:static\s+|virtual\s+|override\s+|async\s+|sealed\s+|abstract\s+|partial\s+|new\s+|readonly\s+|const\s+)*[A-Za-z0-9_<>,\.\[\]\?]+\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(')) {
                    $found += [string]$m.Groups[2].Value
                }
                foreach ($m in [regex]::Matches($line, '(?i)\b(public|internal)\s+(?:static\s+|readonly\s+|const\s+|virtual\s+|override\s+|sealed\s+|abstract\s+|partial\s+|new\s+)*[A-Za-z0-9_<>,\.\[\]\?]+\s+([A-Za-z_][A-Za-z0-9_]*)\s*[\{;=]')) {
                    $found += [string]$m.Groups[2].Value
                }
                foreach ($m in [regex]::Matches($line, '(?i)\b(public|internal)\s+(?:static\s+|sealed\s+|abstract\s+|partial\s+)*(class|struct|interface|enum|record)\s+([A-Za-z_][A-Za-z0-9_]*)')) {
                    $found += [string]$m.Groups[3].Value
                }
            }
        } elseif ($path -match '\.(ps1|psm1)$') {
            foreach ($line in $lines) {
                $m = [regex]::Match($line, '^\s*function\s+([A-Za-z_][A-Za-z0-9_-]*)')
                if ($m.Success) { $found += [string]$m.Groups[1].Value }
            }
        }
    }
    return @($found | Select-Object -Unique)
}

function Get-OrchAreaGoal {
    param([string] $TaskFile)
    if ([string]::IsNullOrWhiteSpace($TaskFile) -or -not [IO.File]::Exists($TaskFile)) { return '(not recorded)' }
    try { $lines = @([IO.File]::ReadLines($TaskFile) | Select-Object -First 80) } catch { return '(not recorded)' }
    foreach ($line in $lines) {
        $t = ([string]$line).Trim()
        if ($t -match '^#\s+(.+)$') { return $Matches[1].Trim() }
    }
    foreach ($line in $lines) {
        $t = ([string]$line).Trim()
        if (-not [string]::IsNullOrWhiteSpace($t)) { if ($t.Length -gt 120) { $t = $t.Substring(0, 120) }; return $t }
    }
    return '(not recorded)'
}

function Write-OrchFleetAreaDigest {
    param([string] $Root, [string] $Area, [string] $Lab, [string] $TaskFile, [string] $Result, [string] $RunDir, [string[]] $Paths, [string[]] $Signatures, [string] $FinalText = '')
    $lines = @("# Area: $Area", '## Goal', (Get-OrchAreaGoal $TaskFile), '## Last run')
    if ([string]::IsNullOrWhiteSpace($RunDir)) { $lines += '(none)' } else { $lines += $RunDir }
    $lines += '## Result'; $lines += $(if ([string]::IsNullOrWhiteSpace($Result)) { '(none)' } else { $Result })
    $lines += '## Files changed'
    if (@($Paths).Count -eq 0) { $lines += '(no files changed)' } else { foreach ($p in @($Paths)) { $lines += "- $p" } }
    $lines += '## Public signatures'
    if (@($Signatures).Count -eq 0) { $lines += '(none)' } else { foreach ($s in @($Signatures)) { $lines += "- $s" } }
    $lines += '## Open questions'
    $questions = @()
    foreach ($line in @(([string]$FinalText) -split "`r?`n")) {
        if ([string]$line -match '(?i)^\s*(open question|question)\s*[:\-]\s*(.+)$') { $questions += $Matches[2].Trim() }
    }
    if ($questions.Count -eq 0) { $lines += '(none)' } else { foreach ($q in $questions) { $lines += "- $q" } }
    if ($lines.Count -gt 149) { $lines = @($lines[0..146]) + '- (truncated to 150 lines)' }
    $path = Get-OrchFleetAreaDigestPath $Root $Area
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Write-OrchTextAtomic -Path $path -Text (($lines -join "`r`n") + "`r`n")
    return $path
}

function Get-OrchFleetRecentDigests {
    param([string] $Root, [string] $Area, [int] $Max = 3)
    if (-not [IO.Directory]::Exists((Join-Path $Root 'mail'))) { return @() }
    $items = @()
    $items += @(Get-OrchMailFolderItems $Root $Area 'inbox')
    $items += @(Get-OrchMailFolderItems $Root $Area 'delivered')
    $items = @($items | Where-Object { [string]$_.Message.text -match '(?im)^\s*digest\b|(?im)^\s*(result|files|signatures):' })
    $sorted = @($items | Sort-Object { [string]$_.Message.utc }, { [string]$_.Message.id })
    if ($sorted.Count -le $Max) { return $sorted }
    return @($sorted[($sorted.Count - $Max)..($sorted.Count - 1)])
}

# The header is this run's delivery. Move the pending inbox to delivered before the
# bridge starts, so T9g's run-end auto-delivery cannot launch a duplicate resume.
function Consume-OrchFleetDigestInbox {
    param([string] $Root, [string] $Area)
    if (-not [IO.Directory]::Exists((Join-Path $Root 'mail'))) { return 0 }
    $lock = Enter-OrchLock $Root
    $count = 0
    try {
        Repair-OrchMailInbox $Root $Area
        foreach ($item in @(Get-OrchMailFolderItems $Root $Area 'inbox')) {
            if ([string]$item.Message.text -notmatch '(?im)^\s*digest\b|(?im)^\s*(result|files|signatures):') { continue }
            $null = Move-OrchMailMessage $Root $item 'delivered'
            $count++
        }
    } finally { Exit-OrchLock $lock }
    return $count
}

function Send-OrchFleetDigestMail {
    param([string] $Root, [string] $Area, [string] $Result, [string[]] $Paths, [string[]] $Signatures, [string] $RunDir)
    $dependents = @(Get-OrchFleetDependents $Root $Area $Paths)
    if ($dependents.Count -eq 0) { return @() }
    $files = $(if (@($Paths).Count -eq 0) { '(none)' } else { (@($Paths) -join ', ') })
    $sigs = $(if (@($Signatures).Count -eq 0) { '(none)' } else { (@($Signatures) -join ', ') })
    if ($files.Length -gt 5000) { $files = $files.Substring(0, 5000) + '...' }
    if ($sigs.Length -gt 5000) { $sigs = $sigs.Substring(0, 5000) + '...' }
    $text = "digest $Area -> {{to}}`r`nresult: $Result`r`nfiles: $files`r`nsignatures: $sigs`r`nrun: $RunDir"
    if ([Text.Encoding]::UTF8.GetByteCount($text) -gt 16000) { $text = $text.Substring(0, 4000) }
    $ids = @()
    foreach ($to in $dependents) {
        if ($to -eq $Area) { continue }
        if (-not (Test-OrchMailAddress $to)) { continue }
        $id = New-OrchMailId
        $msg = [ordered]@{
            id = $id; utc = (Get-OrchMailUtc); from = $Area; to = $to
            text = $text.Replace('{{to}}', $to); urgent = $false; status = 'pending'
        }
        $null = Initialize-OrchMailAddress $Root $to
        Write-OrchMailMessageFile (Join-Path (Join-Path (Get-OrchMailAddressRoot $Root $to) 'inbox') ($id + '.json')) $msg
        $null = Add-OrchFleetEventRaw $Root 'mail.sent' ([ordered]@{ id = $id; to = $to; from = $Area; urgent = $false })
        $ids += $id
    }
    return @($ids)
}
