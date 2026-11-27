# CtxView.ps1 - compact, pattern-redacted views over ctx's retained streams.
# Windows PowerShell 5.1. The view keeps exit code and every error/warning/FAIL signal
# first, then a command-aware body, and always points at the full retained record.

function Get-CtxViewKind {
    param([string] $Command)
    if ($Command -match '(?i)(^|[\\/\s])Test-[A-Za-z0-9_.-]+\.ps1') { return 'suite' }
    if ($Command -match '(?i)^\s*(dir|ls|gci|get-childitem|tree)(\s|$)') { return 'listing' }
    if ($Command -match '(?i)\bgit\b.*\bdiff\b.*--stat') { return 'git-diffstat' }
    if ($Command -match '(?i)\bgit\b.*\bstatus\b') { return 'git-status' }
    if ($Command -match '(?i)\bgit\b.*\blog\b') { return 'git-log' }
    return 'generic'
}

function Get-CtxGenericLines {
    param($Scan)
    $out = New-Object System.Collections.Generic.List[string]
    if ($Scan.Matter.Count -gt 0) {
        [void]$out.Add("--- failures ($($Scan.Matter.Count) unique) ---")
        foreach ($m in @($Scan.Matter)) {
            if ($m.Count -gt 1) { [void]$out.Add($m.Text + '  (x' + $m.Count + ')') }
            else { [void]$out.Add($m.Text) }
        }
    }
    [void]$out.Add('--- first 15 ---')
    foreach ($line in @($Scan.Head)) { [void]$out.Add($line) }
    [void]$out.Add('--- last 15 ---')
    foreach ($line in @($Scan.Tail)) { [void]$out.Add($line) }
    return @($out)
}

function Get-CtxSuiteLines {
    param([string] $Path)
    $summary = New-Object System.Collections.Generic.List[string]
    $fails = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    $inPem = $false
    $reader = New-Object System.IO.StreamReader($Path, (New-CtxUtf8), $false)
    try {
        while ($null -ne ($line = $reader.ReadLine())) {
            $shown = Get-CtxDisplayLine -Line $line -InPem ([ref]$inPem)
            if ($shown -match '(?i)\bFAIL(?:ED|URE)?\b') {
                if (-not $seen.ContainsKey($shown)) { $seen[$shown] = 1; [void]$fails.Add($shown) }
            }
            elseif ($shown -match '(?i)\d+\s+passed.*\d+\s+failed|\d+\s+failed.*\d+\s+passed|must-detects?\b') {
                if (-not $seen.ContainsKey($shown)) { $seen[$shown] = 1; [void]$summary.Add($shown) }
            }
        }
    }
    finally { $reader.Dispose() }
    if ($summary.Count -eq 0 -and $fails.Count -eq 0) { return @() }
    $out = New-Object System.Collections.Generic.List[string]
    [void]$out.Add('--- suite: summary and FAIL lines ---')
    foreach ($line in @($summary)) { [void]$out.Add($line) }
    foreach ($line in @($fails)) { [void]$out.Add($line) }
    return @($out)
}

function Get-CtxListingLines {
    param([string] $Path)
    $first = New-Object System.Collections.Generic.List[string]
    $count = 0
    $inPem = $false
    $reader = New-Object System.IO.StreamReader($Path, (New-CtxUtf8), $false)
    try {
        while ($null -ne ($line = $reader.ReadLine())) {
            $shown = Get-CtxDisplayLine -Line $line -InPem ([ref]$inPem)
            if ([string]::IsNullOrWhiteSpace($shown)) { continue }
            $count++
            if ($first.Count -lt 10) { [void]$first.Add($shown.TrimEnd()) }
        }
    }
    finally { $reader.Dispose() }
    if ($count -eq 0) { return @() }
    $out = New-Object System.Collections.Generic.List[string]
    [void]$out.Add("--- listing: $count entries ---")
    [void]$out.Add('first entries:')
    foreach ($line in @($first)) { [void]$out.Add($line) }
    return @($out)
}

function Get-CtxGitLines {
    param([string] $Path, [string] $Kind)
    $all = New-Object System.Collections.Generic.List[string]
    $inPem = $false
    $reader = New-Object System.IO.StreamReader($Path, (New-CtxUtf8), $false)
    try {
        while ($null -ne ($line = $reader.ReadLine())) {
            $shown = Get-CtxDisplayLine -Line $line -InPem ([ref]$inPem)
            if ($Kind -eq 'git-status' -and ([string]::IsNullOrWhiteSpace($shown) -or $shown.TrimStart().StartsWith('('))) { continue }
            [void]$all.Add($shown)
        }
    }
    finally { $reader.Dispose() }
    if ($all.Count -eq 0) { return @() }
    $out = New-Object System.Collections.Generic.List[string]
    if ($Kind -eq 'git-status') {
        [void]$out.Add("--- git status ($($all.Count) lines) ---")
        $shown = [Math]::Min(25, $all.Count)
        for ($i = 0; $i -lt $shown; $i++) { [void]$out.Add($all[$i]) }
        if ($all.Count -gt $shown) { [void]$out.Add("... $($all.Count - $shown) more line(s)") }
    }
    elseif ($Kind -eq 'git-diffstat') {
        [void]$out.Add("--- git diff --stat (last 20 of $($all.Count) lines) ---")
        $start = [Math]::Max(0, $all.Count - 20)
        for ($i = $start; $i -lt $all.Count; $i++) { [void]$out.Add($all[$i]) }
    }
    else {
        [void]$out.Add("--- git log (first 20 of $($all.Count) lines) ---")
        $shown = [Math]::Min(20, $all.Count)
        for ($i = 0; $i -lt $shown; $i++) { [void]$out.Add($all[$i]) }
        if ($all.Count -gt $shown) { [void]$out.Add("... $($all.Count - $shown) more line(s)") }
    }
    return @($out)
}

function Add-CtxSignalLines {
    param($Out, $StdoutScan, $StderrScan)
    $unique = @{}
    $count = 0
    $overflow = 0
    foreach ($pair in @(
        [pscustomobject]@{ Label = 'out'; Scan = $StdoutScan },
        [pscustomobject]@{ Label = 'err'; Scan = $StderrScan })) {
        foreach ($m in @($pair.Scan.Matter)) {
            $text = ([string]$m.Text).Trim()
            if ([string]::IsNullOrEmpty($text)) { continue }
            if ($unique.ContainsKey($pair.Label + "`n" + $text)) { continue }
            $unique[$pair.Label + "`n" + $text] = $true
            if ($count -lt 100) {
                [void]$Out.Add("[$($pair.Label)] $text")
                $count++
            }
            else { $overflow++ }
        }
        $overflow += [int]$pair.Scan.MatterOverflow
    }
    if ($overflow -gt 0) {
        [void]$Out.Add("... $overflow further signal line(s) are in the retained record")
    }
}

function Get-CtxView {
    param(
        [string] $StdoutPath,
        [string] $StderrPath,
        [string] $Id,
        [string] $Command,
        [int] $ExitCode,
        [int] $Max = 40
    )
    $stdout = Get-CtxScan -Path $StdoutPath
    $stderr = Get-CtxScan -Path $StderrPath
    $hint = "full output: ctx show $Id [-Lines a-b] [-Grep pattern]"
    $retain = "raw records: .ctx\$Id.out.txt and .err.txt (private; may contain secrets)"

    if ($ExitCode -eq 0 -and $stderr.Bytes -eq 0 -and $stdout.Lines -lt $Max -and $stdout.Bytes -le $script:CtxRawBudgetBytes) {
        $shortLines = @(Read-CtxFirstLines -Path $StdoutPath -Count $Max)
        $shortText = ($shortLines -join "`n")
        if (-not (Test-CtxSensitive $shortText)) {
            return [pscustomobject]@{
                Mode = 'raw'; Text = ''; UnsafeText = ''
                RawPath = $StdoutPath; Lines = $stdout.Lines; Bytes = $stdout.Bytes
            }
        }
    }

    $lines = New-Object System.Collections.Generic.List[string]
    [void]$lines.Add("exit code: $ExitCode")
    [void]$lines.Add("stdout: $($stdout.Lines) lines, $($stdout.Bytes) bytes   stderr: $($stderr.Lines) lines, $($stderr.Bytes) bytes")
    [void]$lines.Add("signals: $($stdout.Matter.Count + $stderr.Matter.Count) (stdout $($stdout.Matter.Count), stderr $($stderr.Matter.Count))")
    Add-CtxSignalLines -Out $lines -StdoutScan $stdout -StderrScan $stderr

    if ($stdout.Lines -gt 0) {
        if ($stdout.Lines -lt $Max) {
            foreach ($line in @(Read-CtxFirstLines -Path $StdoutPath -Count $Max -Display)) {
                [void]$lines.Add((Get-CtxClippedLine -Line $line))
            }
        }
        else {
            $kind = Get-CtxViewKind $Command
            $body = @()
            switch ($kind) {
                'suite' { $body = @(Get-CtxSuiteLines $StdoutPath) }
                'listing' { $body = @(Get-CtxListingLines $StdoutPath) }
                'git-status' { $body = @(Get-CtxGitLines $StdoutPath $kind) }
                'git-diffstat' { $body = @(Get-CtxGitLines $StdoutPath $kind) }
                'git-log' { $body = @(Get-CtxGitLines $StdoutPath $kind) }
            }
            if ($body.Count -eq 0) { $body = @(Get-CtxGenericLines $stdout) }
            foreach ($line in @($body)) { [void]$lines.Add((Get-CtxClippedLine -Line ([string]$line))) }
        }
    }

    if ($stderr.Bytes -gt 0) {
        [void]$lines.Add("--- stderr ($($stderr.Lines) lines, $($stderr.Bytes) bytes) ---")
        if ($stderr.Lines -lt $Max) {
            foreach ($line in @(Read-CtxFirstLines -Path $StderrPath -Count $Max -Display)) {
                [void]$lines.Add((Get-CtxClippedLine -Line $line))
            }
        }
        else {
            foreach ($line in @(Get-CtxGenericLines $stderr)) { [void]$lines.Add((Get-CtxClippedLine -Line ([string]$line))) }
        }
    }

    $unsafeJoined = ($lines -join "`r`n")
    $missing = @()
    foreach ($m in @($stdout.Matter) + @($stderr.Matter)) {
        if (-not $unsafeJoined.Contains([string]$m.Text)) { $missing += $m }
    }
    if ($missing.Count -gt 0) {
        [void]$lines.Add('--- errors/warnings not shown above (full text retained) ---')
        foreach ($m in @($missing)) { [void]$lines.Add((Get-CtxClippedLine -Line ([string]$m.Text))) }
    }

    [void]$lines.Add($hint)
    [void]$lines.Add($retain)
    $rawLimited = Limit-CtxViewLines -Lines $lines.ToArray()
    $unsafeText = $rawLimited.Text
    $safeAll = Get-CtxSafeText $unsafeText
    $safeLimited = Limit-CtxViewLines -Lines @($safeAll -split "`r`n")
    $safeText = $safeLimited.Text
    return [pscustomobject]@{
        Mode = 'view'; Text = $safeText; UnsafeText = $unsafeText
        RawPath = ''; Lines = @($safeLimited.Lines).Count
        Bytes = ([Text.Encoding]::UTF8.GetByteCount($safeText) + 2)
    }
}

function Write-CtxView {
    param($View)
    if ($View.Mode -eq 'raw') { Write-CtxRawFile -Path $View.RawPath }
    else { [Console]::Out.WriteLine([string]$View.Text) }
}
