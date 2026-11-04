# OrchFleetStart.ps1 - build a worker's stdin header and start the bridge.
# Windows PowerShell 5.1 only. The bridge is always started with -Address and -LabRoot.

if (-not (Get-Command Get-OrchFleetAreaDigestPath -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Get-Command Get-OrchFleetRecentDigests -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchDigest.ps1') }

function Get-OrchFleetWorkerHeader {
    param([string] $Root, [string] $Area, [string] $Lab, [string] $TaskFile)
    $lines = @(
        '# orch fleet worker header',
        "area: $Area",
        "lab: $Lab",
        "area file: $(Get-OrchFleetAreaDigestPath $Root $Area)",
        'ownership globs:'
    )
    $globs = @(Get-OrchAreaGlobs $Root $Area)
    if ($globs.Count -eq 0) { $lines += '- (none)' } else { foreach ($g in $globs) { $lines += "- $g" } }
    $lines += 'recent digest messages (last 3):'
    $digests = @(Get-OrchFleetRecentDigests $Root $Area 3)
    if ($digests.Count -eq 0) { $lines += '(none)' }
    else {
        foreach ($item in $digests) {
            $m = $item.Message
            $lines += "[$($m.id)] from=$($m.from) utc=$($m.utc)"
            $body = ([string]$m.text).Trim()
            if ($body.Length -gt 1200) { $body = $body.Substring(0, 1200) + '...' }
            $lines += $body
            $lines += ''
        }
    }
    $lines += '# Task brief'
    if ([IO.File]::Exists($TaskFile)) { $lines += [IO.File]::ReadAllText($TaskFile, [Text.Encoding]::UTF8) }
    return (($lines -join "`r`n") + "`r`n")
}

function Start-OrchFleetRun {
    param([string] $Root, $Job, [string] $Lab)
    $runDir = Join-Path (Get-OrchFleetDir $Root) 'runs'
    if (-not [IO.Directory]::Exists($runDir)) { $null = [IO.Directory]::CreateDirectory($runDir) }
    $header = Get-OrchFleetWorkerHeader $Root ([string]$Job.area) $Lab ([string]$Job.taskFile)
    $headerPath = Join-Path $runDir ([string]$Job.id + '-task.md')
    Write-OrchTextAtomic -Path $headerPath -Text $header
    $null = Consume-OrchFleetDigestInbox $Root ([string]$Job.area)
    $outPath = Join-Path $runDir ([string]$Job.id + '.out.txt')
    $errPath = Join-Path $runDir ([string]$Job.id + '.err.txt')
    foreach ($p in @($outPath, $errPath)) { try { if ([IO.File]::Exists($p)) { [IO.File]::Delete($p) } } catch { } }
    $bridge = Join-Path (Split-Path $PSScriptRoot -Parent) 'agents\Invoke-DeepSeek.ps1'
    $hostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bridge,
        '-TaskFile', $headerPath, '-Address', [string]$Job.area, '-StateRoot', $Root,
        '-LabRoot', $Lab, '-WorkDir', $Lab, '-ResultJson', '-MaxFinalChars', '600')
    if (@($Job.needs) -contains 'blender') { $hostArgs += '-AllowBlender' }
    $dsh = $env:ORCH_FLEET_DSH_ENTRY
    if (-not [string]::IsNullOrWhiteSpace($dsh)) { $hostArgs += @('-DshEntry', $dsh) }
    $quoted = ($hostArgs | ForEach-Object { ConvertTo-OrchProcessArg ([string]$_) }) -join ' '
    $p = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList $quoted -WorkingDirectory $Lab -PassThru -WindowStyle Hidden -RedirectStandardOutput $outPath -RedirectStandardError $errPath
    if ($null -eq $p -or [int]$p.Id -le 0) { throw 'fleet: the bridge process did not start' }
    return [pscustomobject]@{
        pid = [int]$p.Id; headerPath = $headerPath; stdoutPath = $outPath; stderrPath = $errPath
        runDir = ''; startedUtc = (Get-OrchUtc)
    }
}

function Get-OrchFleetBridgeRecord {
    param([string] $StdoutPath)
    if ([string]::IsNullOrWhiteSpace($StdoutPath) -or -not [IO.File]::Exists($StdoutPath)) { return $null }
    $line = @([IO.File]::ReadLines($StdoutPath) | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1)
    if ($line.Count -eq 0) { return $null }
    try { return (ConvertFrom-Json -InputObject $line[0] -ErrorAction Stop) } catch { return $null }
}
