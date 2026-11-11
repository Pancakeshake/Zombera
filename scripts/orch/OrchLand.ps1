# OrchLand.ps1 - `orch land`: gate tools\Land-OrchToLive.ps1, land a lab, commit only its hunks.
# Windows PowerShell 5.1 only. A dry run is the default; -Apply needs a recorded user.say seq.
# The copy is the existing tool; this file never writes a second copy routine and never pushes.

if (-not (Test-Path function:Read-OrchStore)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Test-OrchUserSay)) { . (Join-Path $PSScriptRoot 'OrchCommands.ps1') }
if (-not (Test-Path function:Invoke-OrchGitText)) { . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1') }
if (-not (Test-Path function:Get-OrchLiveRepoRoot)) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }

function Get-OrchLandFullPath {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    try { return [IO.Path]::GetFullPath($Path).TrimEnd('\') }
    catch { return '' }
}

# True when Path is Root or sits inside it. Case-insensitive, like Windows paths.
function Test-OrchLandInside {
    param([string] $Path, [string] $Root)
    if ($Path -ieq $Root) { return $true }
    return $Path.StartsWith($Root + '\', [StringComparison]::OrdinalIgnoreCase)
}

# The repo root git itself reports. A folder inside another repo is not that repo's lab.
function Get-OrchLandGitTop {
    param([string] $Repo)
    $r = Invoke-OrchGitText $Repo @('rev-parse', '--show-toplevel')
    if ($r.exit -ne 0) { return '' }
    return (Get-OrchLandFullPath $r.out.Trim())
}

function Invoke-OrchLandTool {
    param([string] $Tool, [string[]] $ToolArgs, [string] $WorkingDir)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = (Join-Path $PSHOME 'powershell.exe')
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $Tool) + $ToolArgs |
        ForEach-Object { ConvertTo-OrchProcessArg ([string]$_) }) -join ' '
    $psi.WorkingDirectory = $WorkingDir
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEnd()
    $err = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    return [pscustomobject]@{ Exit = [int]$p.ExitCode; Out = [string]$out; Err = [string]$err }
}

# The first line of git's error, short enough for one output line.
function Get-OrchLandReason {
    param([string] $Text, [string] $Fallback)
    foreach ($line in @($Text -split "`r?`n")) {
        $t = ([string]$line).Trim()
        if ($t) { if ($t.Length -gt 120) { return $t.Substring(0, 120) }; return $t }
    }
    return $Fallback
}

function Invoke-OrchLandCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $script:OrchResultExit = $null
    $usage = 'usage: orch land -Lab <lab root> [-Base <commit>] [-Target <repo root>] ' +
        '[-Apply -UserSeq <n> [-Message <one line> | -MessageFile <file>]]'
    $parsed = ConvertTo-OrchArgs $Tokens
    if ($parsed.Positionals.Count -gt 0) { Throw-Orch 3 $usage }
    $hasMessage = $parsed.Options.ContainsKey('message')
    $hasMessageFile = $parsed.Options.ContainsKey('messagefile')
    if ($hasMessage -and $hasMessageFile) { Throw-Orch 3 'usage: pass only one of -Message or -MessageFile' }
    $apply = $parsed.Options.ContainsKey('apply')
    if (-not $apply -and ($hasMessage -or $hasMessageFile)) {
        Throw-Orch 3 'usage: -Message and -MessageFile need -Apply'
    }

    $labValue = [string](Get-OrchOpt $parsed 'lab')
    if ([string]::IsNullOrWhiteSpace($labValue)) { Throw-Orch 3 $usage }
    $lab = Get-OrchLandFullPath $labValue
    if (-not $lab -or -not [IO.Directory]::Exists($lab)) { Throw-Orch 3 "land: lab does not exist: $labValue" }
    $targetValue = [string](Get-OrchOpt $parsed 'target')
    if ([string]::IsNullOrWhiteSpace($targetValue)) { $targetValue = Get-OrchLiveRepoRoot }
    $target = Get-OrchLandFullPath $targetValue
    if (-not $target -or -not [IO.Directory]::Exists($target)) { Throw-Orch 3 "land: target does not exist: $targetValue" }
    if ((Test-OrchLandInside $lab $target) -or (Test-OrchLandInside $target $lab)) {
        Throw-Orch 3 'land: the lab and the target must be separate folders, one not inside the other'
    }
    if ((Get-OrchLandGitTop $lab) -ine $lab) { Throw-Orch 3 "land: the lab is not a git repository: $lab" }
    if ((Get-OrchLandGitTop $target) -ine $target) { Throw-Orch 3 "land: the target is not a git repository: $target" }

    $base = [string](Get-OrchOpt $parsed 'base')
    if ([string]::IsNullOrWhiteSpace($base)) {
        $roots = @((Invoke-OrchGitText $lab @('rev-list', '--max-parents=0', 'HEAD')).lines |
            ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
        if ($roots.Count -ne 1) { Throw-Orch 3 "land: the lab needs exactly one root commit (found $($roots.Count))" }
        $base = [string]$roots[0]
    }
    $headResult = Invoke-OrchGitText $lab @('rev-parse', 'HEAD')
    if ($headResult.exit -ne 0) { Throw-Orch 3 "land: the lab has no HEAD: $lab" }
    $labHead = $headResult.out.Trim()

    $status = Invoke-OrchGitText $lab @('status', '--porcelain', '--untracked-files=all')
    if ($status.exit -ne 0) { Throw-Orch 3 "land: git status failed in the lab: $($status.out)" }
    foreach ($line in @($status.lines)) {
        if ([string]::IsNullOrWhiteSpace($line) -or $line.Length -lt 4) { continue }
        $code = $line.Substring(0, 2)
        $path = $line.Substring(3).Trim()
        if ($path.StartsWith('"') -and $path.EndsWith('"') -and $path.Length -ge 2) {
            $path = $path.Substring(1, $path.Length - 2)
        }
        if ($code -ne '??') { Throw-Orch 2 'land: commit the lab first' }
        if ($path -match '^scripts[\\/]') { Throw-Orch 2 'land: commit the lab first' }
    }

    $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture)
    $tool = Join-Path $PSScriptRoot 'tools\Land-OrchToLive.ps1'
    if (-not [IO.File]::Exists($tool)) { Throw-Orch 3 "land: the copy tool is missing: $tool" }
    $lines = New-Object 'System.Collections.Generic.List[string]'

    # Always a dry run first: its lines, then the holder and the commit plan.
    $dryArgs = @('-Source', $lab, '-Target', $target, '-Base', $base)
    $dry = Invoke-OrchLandTool $tool $dryArgs $lab
    foreach ($line in @(($dry.Out + $dry.Err) -split "`r?`n")) {
        if ($line -ne '') { $lines.Add([string]$line) }
    }
    if ($dry.Exit -ne 0) {
        $script:OrchResultExit = $dry.Exit
        return (New-OrchOutput (@($lines.ToArray()) -join "`n") ([ordered]@{ lab = $lab; base = $base; target = $target; applied = $false }))
    }

    $store = Read-OrchStore $Root
    $state = ConvertTo-OrchState @($store.Events) $store.Health
    $holder = 'none'
    if ($null -ne $state.holder -and -not [string]::IsNullOrWhiteSpace([string]$state.holder)) {
        $holder = [string]$state.holder
    }
    $lines.Add("holder=$holder")

    $files = @()
    foreach ($line in @($dry.Out -split "`r?`n")) {
        $m = [regex]::Match($line, '^(add|change)\s+(?<path>scripts[\\/].+)$')
        if (-not $m.Success) { continue }
        $rel = ConvertTo-OrchPathKey $m.Groups['path'].Value
        if ($rel -and ($files -notcontains $rel)) { $files += $rel }
    }

    $tempDir = Join-Path ([IO.Path]::GetTempPath()) ('orch-land-' + $PID + '-' + $stamp)
    $null = [IO.Directory]::CreateDirectory($tempDir)
    try {
        $plan = @()
        $index = 0
        foreach ($rel in $files) {
            $index++
            $patch = Join-Path $tempDir ('patch-' + $index + '.diff')
            $outputArg = '--output=' + $patch
            $diff = Invoke-OrchGitText $lab @('diff', '--binary', $base, 'HEAD', $outputArg, '--', $rel)
            if ($diff.exit -ne 0) {
                $plan += [pscustomobject]@{ Path = $rel; Plan = 'skip'; Reason = 'git diff failed'; Patch = $patch }
                continue
            }
            $targetPath = Join-Path $target ($rel -replace '/', '\')
            if ([IO.Directory]::Exists($targetPath)) {
                $plan += [pscustomobject]@{ Path = $rel; Plan = 'skip'; Reason = 'target path is a directory'; Patch = $patch }
                continue
            }
            $tracked = Invoke-OrchGitText $target @('ls-files', '--error-unmatch', '--', $rel)
            if ($tracked.exit -ne 0 -and [IO.File]::Exists($targetPath)) {
                $plan += [pscustomobject]@{ Path = $rel; Plan = 'skip'; Reason = 'untracked in target'; Patch = $patch }
                continue
            }
            $check = Invoke-OrchGitText $target @('apply', '--cached', '--check', $patch)
            if ($check.exit -ne 0) {
                $reason = Get-OrchLandReason $check.out 'patch does not apply'
                $plan += [pscustomobject]@{ Path = $rel; Plan = 'skip'; Reason = $reason; Patch = $patch }
                continue
            }
            $plan += [pscustomobject]@{ Path = $rel; Plan = 'ok'; Reason = ''; Patch = $patch }
        }
        foreach ($p in $plan) {
            if ($p.Plan -eq 'ok') { $lines.Add('commit ok    ' + $p.Path) }
            else { $lines.Add('commit skip  ' + $p.Path + ' (' + $p.Reason + ')') }
        }

        $data = [ordered]@{
            lab = $lab; base = $base; labHead = $labHead; target = $target; holder = $holder
            files = @($plan | ForEach-Object { [ordered]@{ path = $_.Path; plan = $_.Plan; reason = $_.Reason } })
            applied = $false; commit = $null
        }
        if (-not $apply) { return (New-OrchOutput (@($lines.ToArray()) -join "`n") $data) }

        # The user.say gate, then the slot and the index, all before the first write.
        $userSeq = 0
        if (-not $parsed.Options.ContainsKey('userseq')) {
            Throw-Orch 2 'refused: -Apply requires -UserSeq of a recorded user.say event'
        }
        if (-not [int]::TryParse([string]$parsed.Options['userseq'], [ref]$userSeq) -or $userSeq -lt 1) {
            Throw-Orch 3 'usage: -UserSeq must be a positive integer'
        }
        if (-not (Test-OrchUserSay @($store.Events) $userSeq)) {
            Throw-Orch 2 "refused: seq $userSeq is not a user.say event"
        }
        if ($holder -ne 'none') {
            Throw-Orch 6 "land: editor slot held by $holder; no landing during a slot"
        }
        if ($hasMessage -or $hasMessageFile) {
            $staged = Invoke-OrchGitText $target @('diff', '--cached', '--quiet')
            if ($staged.exit -ne 0) { Throw-Orch 2 'land: target index has staged changes' }
        }

        $landRoot = Join-Path $Root 'artifacts\orch\land'
        $backup = Join-Path $landRoot ('backup-' + $stamp)
        $applyArgs = @('-Source', $lab, '-Target', $target, '-Base', $base, '-Apply', '-BackupRoot', $backup)
        $applied = Invoke-OrchLandTool $tool $applyArgs $lab
        foreach ($line in @(($applied.Out + $applied.Err) -split "`r?`n")) {
            if ($line -ne '') { $lines.Add([string]$line) }
        }
        if ($applied.Exit -ne 0) {
            $script:OrchResultExit = $applied.Exit
            return (New-OrchOutput (@($lines.ToArray()) -join "`n") $data)
        }
        $backupSeen = $backup
        foreach ($line in @($applied.Out -split "`r?`n")) {
            $m = [regex]::Match($line, '^backup:\s*(?<path>.+)$')
            if ($m.Success) { $backupSeen = $m.Groups['path'].Value.Trim() }
        }

        $commitHash = $null
        $okFiles = @($plan | Where-Object { $_.Plan -eq 'ok' })
        $skipped = @($plan | Where-Object { $_.Plan -ne 'ok' })
        if ($hasMessage -or $hasMessageFile) {
            if ($okFiles.Count -eq 0) {
                $lines.Add('nothing committed')
            } else {
                $failed = $null
                foreach ($p in $okFiles) {
                    $stage = Invoke-OrchGitText $target @('apply', '--cached', $p.Patch)
                    if ($stage.exit -ne 0) { $failed = $stage; break }
                }
                if ($null -ne $failed) {
                    foreach ($line in @($failed.out -split "`r?`n")) { if ($line) { $lines.Add([string]$line) } }
                    $script:OrchResultExit = $failed.exit
                } else {
                    $messagePath = ''
                    if ($hasMessageFile) {
                        $messagePath = Get-OrchLandFullPath ([string]$parsed.Options['messagefile'])
                    } else {
                        $messagePath = Join-Path $tempDir 'message.txt'
                        $messageText = [string]$parsed.Options['message'] + "`n"
                        [IO.File]::WriteAllText($messagePath, $messageText, (New-Object Text.UTF8Encoding($false)))
                    }
                    $commit = Invoke-OrchGitText $target @('commit', '-F', $messagePath)
                    if ($commit.exit -ne 0) {
                        foreach ($line in @($commit.out -split "`r?`n")) { if ($line) { $lines.Add([string]$line) } }
                        $script:OrchResultExit = $commit.exit
                    } else {
                        $short = (Invoke-OrchGitText $target @('rev-parse', '--short', 'HEAD')).out.Trim()
                        $commitHash = (Invoke-OrchGitText $target @('rev-parse', 'HEAD')).out.Trim()
                        $lines.Add("committed $short files=$($okFiles.Count)")
                    }
                }
            }
            foreach ($p in $skipped) { $lines.Add('left uncommitted: ' + $p.Path) }
        }

        $data.applied = $true
        $data.commit = $commitHash
        if (-not [IO.Directory]::Exists($landRoot)) { $null = [IO.Directory]::CreateDirectory($landRoot) }
        $recordPath = Join-Path $landRoot ('land-' + $stamp + '.json')
        $record = [ordered]@{
            lab = $lab; base = $base; labHead = $labHead; target = $target; userSeq = $userSeq
            files = @($plan | ForEach-Object { [ordered]@{ path = $_.Path; plan = $_.Plan; reason = $_.Reason } })
            backup = $backupSeen; commit = $commitHash
        }
        [IO.File]::WriteAllText($recordPath, ((ConvertTo-Json -InputObject $record -Depth 8) + "`n"),
            (New-Object Text.UTF8Encoding($false)))
        $lines.Add($recordPath)
        return (New-OrchOutput (@($lines.ToArray()) -join "`n") $data)
    } finally {
        try { [IO.Directory]::Delete($tempDir, $true) } catch { }
    }
}
