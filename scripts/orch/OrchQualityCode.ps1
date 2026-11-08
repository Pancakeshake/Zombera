# OrchQualityCode.ps1 - read-only file-size, TODO/HACK and header metrics for the quality snapshot.
# Scans only *.cs under Assets\01_Game, Assets\Editor, Assets\Tests and *.ps1 under scripts.
# Git is invoked read-only (rev-parse, rev-list, show); this module never writes.

function Test-OrchQualityBudgetExhausted {
    param($Budget)
    if ($null -eq $Budget) { return $false }
    if ([bool]$Budget.Exhausted) { return $true }
    if ([DateTime]::UtcNow -ge [DateTime]$Budget.DeadlineUtc) {
        $Budget.Exhausted = $true
        return $true
    }
    return $false
}

function Invoke-OrchQualityGit {
    param([string] $RepoRoot, [string[]] $Arguments)
    try {
        $output = & git -C $RepoRoot @Arguments 2>$null
        if ($LASTEXITCODE -ne 0) { return $null }
        if ($null -eq $output) { return '' }
        return (@($output) -join "`n")
    } catch {
        return $null
    }
}

function Resolve-OrchQualitySince {
    param([string] $RepoRoot, [string] $Since = '')
    if (-not [string]::IsNullOrWhiteSpace($Since)) {
        $sha = Invoke-OrchQualityGit $RepoRoot @('rev-parse', '--verify', ($Since + '^{commit}'))
        if (-not [string]::IsNullOrWhiteSpace($sha)) { return $sha.Trim() }
        return $null
    }
    $sha = Invoke-OrchQualityGit $RepoRoot @('rev-list', '-1', '--before=30 days ago', 'HEAD')
    if ([string]::IsNullOrWhiteSpace($sha)) {
        $sha = Invoke-OrchQualityGit $RepoRoot @('rev-list', '--max-parents=0', 'HEAD')
    }
    if ([string]::IsNullOrWhiteSpace($sha)) { return $null }
    $lines = @($sha -split "`n" | Where-Object { $_.Trim().Length -gt 0 })
    if ($lines.Count -eq 0) { return $null }
    return [string]$lines[$lines.Count - 1]
}

function Get-OrchQualityCommitTime {
    param([string] $RepoRoot, [string] $Rev)
    if ([string]::IsNullOrWhiteSpace($Rev)) { return $null }
    $text = Invoke-OrchQualityGit $RepoRoot @('show', '-s', '--format=%cI', $Rev)
    if ([string]::IsNullOrWhiteSpace($text)) { return $null }
    $stamp = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse($text.Trim(), [ref]$stamp)) { return $null }
    return $stamp.ToUniversalTime()
}

function Get-OrchQualityGitFileText {
    param([string] $RepoRoot, [string] $Rev, [string] $RelPath)
    if ([string]::IsNullOrWhiteSpace($Rev) -or [string]::IsNullOrWhiteSpace($RelPath)) { return $null }
    $spec = $Rev + ':' + ($RelPath -replace '\\', '/')
    return (Invoke-OrchQualityGit $RepoRoot @('-c', 'core.pager=cat', 'show', $spec))
}

function Get-OrchQualityTextLineCount {
    param([string] $Text)
    if ($null -eq $Text) { return $null }
    if ($Text.Length -eq 0) { return 0 }
    $lines = @($Text -split "`n")
    while ($lines.Count -gt 0 -and $lines[$lines.Count - 1].Length -eq 0) {
        if ($lines.Count -eq 1) { return 0 }
        $lines = @($lines[0..($lines.Count - 2)])
    }
    return $lines.Count
}

function Get-OrchQualityBaseLineCount {
    param([string] $RepoRoot, [string] $BaseRev, [string] $RelPath)
    $text = Get-OrchQualityGitFileText $RepoRoot $BaseRev $RelPath
    if ($null -eq $text) { return $null }
    return (Get-OrchQualityTextLineCount $text)
}

function Get-OrchQualityCsharpFilePaths {
    param([string] $RepoRoot)
    $paths = New-Object System.Collections.Generic.List[string]
    foreach ($folder in @('Assets\01_Game', 'Assets\Editor', 'Assets\Tests')) {
        $full = Join-Path $RepoRoot $folder
        if (-not [IO.Directory]::Exists($full)) { continue }
        try {
            foreach ($path in [IO.Directory]::EnumerateFiles($full, '*.cs', [IO.SearchOption]::AllDirectories)) {
                $paths.Add($path)
            }
        } catch { }
    }
    return $paths.ToArray()
}

function Get-OrchQualityPowerShellFilePaths {
    param([string] $RepoRoot)
    $paths = New-Object System.Collections.Generic.List[string]
    $full = Join-Path $RepoRoot 'scripts'
    if (-not [IO.Directory]::Exists($full)) { return $paths.ToArray() }
    try {
        foreach ($path in [IO.Directory]::EnumerateFiles($full, '*.ps1', [IO.SearchOption]::AllDirectories)) {
            $paths.Add($path)
        }
    } catch { }
    return $paths.ToArray()
}

function Get-OrchQualityRelativePath {
    param([string] $RepoRoot, [string] $Path)
    $root = $RepoRoot.TrimEnd('\')
    if ($Path.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($root.Length + 1)
    }
    return $Path
}

function Test-OrchQualityScriptHeader {
    param([string] $Path)
    $reader = $null
    try {
        $reader = New-Object IO.StreamReader($Path, [Text.Encoding]::UTF8, $true)
        for ($i = 0; $i -lt 5; $i++) {
            $line = $reader.ReadLine()
            if ($null -eq $line) { return $false }
            if ($line.Trim().Length -eq 0) { continue }
            return $line.TrimStart().StartsWith('#')
        }
        return $false
    } catch {
        return $false
    } finally {
        if ($null -ne $reader) { $reader.Dispose() }
    }
}

function Get-OrchQualityCodeFileInfo {
    param([string] $Path)
    try {
        $lines = [IO.File]::ReadAllLines($Path)
    } catch {
        return $null
    }
    $text = @($lines) -join "`n"
    return [pscustomobject]@{
        lines = [int]@($lines).Count
        over500 = ([int]@($lines).Count -gt 500)
        todo = ([regex]::Matches($text, '(?i)\b(?:TODO|HACK)\b')).Count
    }
}

function Get-OrchQualityCodeScan {
    param([string] $RepoRoot, [string] $BaseRev = '', $Budget = $null)
    $partial = $false
    $csRecords = New-Object System.Collections.Generic.List[object]
    $psRecords = New-Object System.Collections.Generic.List[object]

    foreach ($path in @(Get-OrchQualityCsharpFilePaths $RepoRoot)) {
        if (Test-OrchQualityBudgetExhausted $Budget) { $partial = $true; break }
        $info = Get-OrchQualityCodeFileInfo $path
        if ($null -eq $info) { $partial = $true; continue }
        $rel = Get-OrchQualityRelativePath $RepoRoot $path
        $newOver = $null
        if ($info.over500) {
            if ([string]::IsNullOrWhiteSpace($BaseRev)) { $newOver = $null }
            else {
                $baseLines = Get-OrchQualityBaseLineCount $RepoRoot $BaseRev $rel
                if ($null -eq $baseLines -or $baseLines -le 500) { $newOver = $true } else { $newOver = $false }
            }
        } else { $newOver = $false }
        $csRecords.Add([pscustomobject]@{
            path = $rel; fullPath = $path; lines = $info.lines
            over500 = $info.over500; newOver500 = $newOver; todo = $info.todo
        })
    }

    foreach ($path in @(Get-OrchQualityPowerShellFilePaths $RepoRoot)) {
        if (Test-OrchQualityBudgetExhausted $Budget) { $partial = $true; break }
        try { $lines = [IO.File]::ReadAllLines($path) } catch { $partial = $true; continue }
        $rel = Get-OrchQualityRelativePath $RepoRoot $path
        $over = (@($lines).Count -gt 500)
        $newOver = $null
        if ($over) {
            if ([string]::IsNullOrWhiteSpace($BaseRev)) { $newOver = $null }
            else {
                $baseLines = Get-OrchQualityBaseLineCount $RepoRoot $BaseRev $rel
                if ($null -eq $baseLines -or $baseLines -le 500) { $newOver = $true } else { $newOver = $false }
            }
        } else { $newOver = $false }
        $psRecords.Add([pscustomobject]@{
            path = $rel; fullPath = $path; lines = [int]@($lines).Count
            over500 = $over; newOver500 = $newOver
            hasHeader = (Test-OrchQualityScriptHeader $path)
        })
    }

    $csOver = @($csRecords | Where-Object { $_.over500 }).Count
    $csNew = $null
    if (-not [string]::IsNullOrWhiteSpace($BaseRev)) { $csNew = @($csRecords | Where-Object { $_.newOver500 -eq $true }).Count }
    $psOver = @($psRecords | Where-Object { $_.over500 }).Count
    $psNew = $null
    if (-not [string]::IsNullOrWhiteSpace($BaseRev)) { $psNew = @($psRecords | Where-Object { $_.newOver500 -eq $true }).Count }
    $todo = 0
    foreach ($record in $csRecords) { $todo += [int]$record.todo }
    $missingHeader = @($psRecords | Where-Object { -not $_.hasHeader }).Count

    return [pscustomobject]@{
        partial = $partial
        cs = $csRecords.ToArray()
        ps = $psRecords.ToArray()
        csOver = $csOver
        csNewOver = $csNew
        psOver = $psOver
        psNewOver = $psNew
        todoHack = $todo
        psMissingHeader = $missingHeader
    }
}
