if (-not (Test-Path function:Get-OrchLiveRepoRoot) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchCheck.ps1 - T1 `orch check`: run capabilities in tier order, stop at the first miss.
# Requirements are data (scripts\orch\requirements.json); agents ask for capabilities, not scripts.

function Test-OrchCheckTestPath {
    param([string] $Path)
    return (Test-OrchUnderTestState $Path)
}

function Test-OrchCheckFlag {
    param($Parsed, [string] $Name)
    return ((Get-OrchOpt $Parsed $Name) -eq 'true')
}

function Read-OrchCheckTable {
    param([string] $File)
    if (-not [IO.File]::Exists($File)) { Throw-Orch 3 "usage: requirements table not found: $File" }
    $json = $null
    try { $json = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($File, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { Throw-Orch 3 "usage: requirements table is invalid: $($_.Exception.Message)" }
    if ($null -eq $json -or -not (Test-OrchProp $json 'requirements')) {
        Throw-Orch 3 'usage: requirements table has no requirements list'
    }
    $list = @()
    $index = 0
    foreach ($entry in @($json.requirements)) {
        $index++
        foreach ($field in @('name', 'tier', 'editor', 'proven', 'kind')) {
            if (-not (Test-OrchProp $entry $field)) { Throw-Orch 3 "usage: requirement entry $index is missing '$field'" }
        }
        $name = [string]$entry.name
        if ([string]::IsNullOrWhiteSpace($name)) { Throw-Orch 3 "usage: requirement entry $index has an empty name" }
        $kind = [string]$entry.kind
        if ($kind -notin @('internal', 'script', 'unity')) { Throw-Orch 3 "usage: requirement '$name' has unknown kind '$kind'" }
        $args = @()
        if (Test-OrchProp $entry 'args' -and $null -ne $entry.args) { $args = @($entry.args | ForEach-Object { [string]$_ }) }
        $parse = $null
        if (Test-OrchProp $entry 'parse' -and $null -ne $entry.parse) {
            if ($entry.parse -is [string]) { $parse = [pscustomobject]@{ Regex = [string]$entry.parse } }
            else {
                if (-not (Test-OrchProp $entry.parse 'regex')) { Throw-Orch 3 "usage: requirement '$name' parse has no regex" }
                $parse = [pscustomobject]@{ Regex = [string]$entry.parse.regex }
            }
        }
        $script = $null
        if (Test-OrchProp $entry 'script') { $script = [string]$entry.script }
        if ($kind -eq 'script' -and [string]::IsNullOrWhiteSpace($script)) {
            Throw-Orch 3 "usage: requirement '$name' has no script"
        }
        $list += [pscustomobject]@{
            Name = $name; Tier = [int]$entry.tier; Editor = [bool]$entry.editor
            Proven = [bool]$entry.proven; Kind = $kind; Script = $script; Args = @($args)
            Parse = $parse; Index = $index
        }
    }
    return @($list)
}

function Get-OrchCheckGitHead {
    param([string] $Repo)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = @(& git -C $Repo rev-parse HEAD 2>$null)
        if ($LASTEXITCODE -ne 0 -or @($out).Count -eq 0) { return '' }
        return ([string]$out[0]).Trim()
    } finally { $ErrorActionPreference = $previous }
}

function Get-OrchCheckGitDirty {
    param([string] $Repo)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = @(& git -C $Repo status --porcelain 2>$null)
        if ($LASTEXITCODE -ne 0) { return 0 }
        return @($out | Where-Object { $null -ne $_ -and ([string]$_).Length -gt 0 }).Count
    } finally { $ErrorActionPreference = $previous }
}

function Get-OrchCheckSha256 {
    param([string] $Path)
    $hash = Get-FileHash -LiteralPath $Path -Algorithm SHA256 -ErrorAction Stop
    return ([string]$hash.Hash).ToLowerInvariant()
}

# SHA-256 over sorted entries of "<repo-relative path>\n<hash-or-MISSING>\n".
function Get-OrchCheckPathsHash {
    param([string] $Repo, [string] $RawPaths)
    if ([string]::IsNullOrWhiteSpace($RawPaths)) { return $null }
    $repoFull = [IO.Path]::GetFullPath($Repo).TrimEnd('\')
    $items = @()
    foreach ($raw in ($RawPaths -split '[,;]')) {
        $text = ([string]$raw).Trim()
        if ([string]::IsNullOrWhiteSpace($text)) { continue }
        if ([IO.Path]::IsPathRooted($text)) { $full = [IO.Path]::GetFullPath($text) }
        else { $full = [IO.Path]::GetFullPath((Join-Path $repoFull $text)) }
        $rel = $full
        if ($full.StartsWith($repoFull + '\', [StringComparison]::OrdinalIgnoreCase)) {
            $rel = $full.Substring($repoFull.Length + 1)
        }
        $rel = $rel.Replace('\', '/')
        $sha = 'MISSING'
        if ([IO.File]::Exists($full)) { $sha = Get-OrchCheckSha256 $full }
        $items += [pscustomobject]@{ Rel = $rel; Sha = $sha }
    }
    $sorted = @($items | Sort-Object @{ Expression = { [string]$_.Rel } })
    $sb = New-Object System.Text.StringBuilder
    foreach ($item in $sorted) {
        [void]$sb.Append([string]$item.Rel)
        [void]$sb.Append("`n")
        [void]$sb.Append([string]$item.Sha)
        [void]$sb.Append("`n")
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes($sb.ToString())
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try { $hash = $sha256.ComputeHash($bytes) } finally { $sha256.Dispose() }
    $out = ''
    foreach ($b in $hash) { $out += $b.ToString('x2') }
    return $out
}

function Quote-OrchCheckArg {
    param([string] $A)
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

# One child process with stdout and stderr captured. stderr is data here, never a
# terminating error, so a failing fixture can print its whole report.
function Invoke-OrchCheckProcess {
    param([string] $Exe, [string[]] $Arguments, [string] $WorkDir)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $argList = @()
    if ($Exe -match '(?i)\.ps1$') {
        $psi.FileName = Join-Path $PSHOME 'powershell.exe'
        $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $Exe) + @($Arguments)
    } elseif ($Exe -match '(?i)\.(cmd|bat)$') {
        $psi.FileName = 'cmd.exe'
        $argList = @('/c', $Exe) + @($Arguments)
    } else {
        $psi.FileName = $Exe
        $argList = @($Arguments)
    }
    $psi.Arguments = (@($argList | ForEach-Object { Quote-OrchCheckArg ([string]$_) }) -join ' ')
    $psi.WorkingDirectory = $WorkDir
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(600000)
    if (-not $exited) { try { $p.Kill() } catch { } }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999
    if ($p.HasExited) { $code = [int]$p.ExitCode }
    $text = $stdout
    if ($stderr.Length -gt 0) { $text += $stderr }
    return [pscustomobject]@{ exit = $code; output = $text; stdout = $stdout; stderr = $stderr }
}

function Write-OrchCheckLog {
    param([string] $Path, [string] $Text)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, [string]$Text, (New-Object System.Text.UTF8Encoding($false)))
}

function Get-OrchCheckParsed {
    param($Entry, [string] $Output)
    $parsed = [pscustomobject]@{ passed = $null; failed = $null; skipped = $null; metrics = $null }
    if ($null -eq $Entry.Parse) { return $parsed }
    $matches = @()
    try { $matches = @([regex]::Matches($Output, [string]$Entry.Parse.Regex)) } catch { return $parsed }
    if ($matches.Count -eq 0) { return $parsed }
    # Last match wins: a summary line repeated later is the final word.
    $m = $matches[$matches.Count - 1]
    foreach ($name in @('passed', 'failed', 'skipped')) {
        if ($m.Groups[$name].Success) {
            $value = 0
            if ([int]::TryParse([string]$m.Groups[$name].Value, [ref]$value)) { $parsed.$name = $value }
        }
    }
    if ($m.Groups['settle'].Success) {
        $seconds = 0.0
        if ([double]::TryParse([string]$m.Groups['settle'].Value, [Globalization.NumberStyles]::Float,
                [Globalization.CultureInfo]::InvariantCulture, [ref]$seconds)) {
            $parsed.metrics = [ordered]@{ settleSeconds = $seconds }
        }
    }
    return $parsed
}

function New-OrchCheckRecord {
    param([string] $RunId, $Entry, [string] $Status, [int] $ExitCode,
        $Parsed, [int] $DurationMs, [string] $LogPath, [string] $Slot, [string] $Agent,
        [string] $Head, [int] $Dirty, $PathsHash, [string] $Reason)
    $record = [ordered]@{
        utc = (Get-OrchUtc); runId = $RunId; requirement = [string]$Entry.Name; status = $Status
        exitCode = [int]$ExitCode; passed = $null; failed = $null; skipped = $null
        durationMs = [int]$DurationMs; logPath = $LogPath; slot = $Slot; agent = $Agent
        head = $Head; dirty = [int]$Dirty; pathsHash = $PathsHash; proven = [bool]$Entry.Proven
        metrics = $null; reason = $Reason; errors = @(); errorsTotal = 0
        known = [ordered]@{}; unclassified = $false
    }
    if ($null -ne $Parsed) {
        $record.passed = $Parsed.passed; $record.failed = $Parsed.failed; $record.skipped = $Parsed.skipped
        $record.metrics = $Parsed.metrics
    }
    return $record
}

function Format-OrchCheckDetail {
    param($Parsed, [int] $DurationMs, [string] $LogPath, [string] $Extra)
    $parts = @()
    if ($null -ne $Parsed -and $null -ne $Parsed.passed) { $parts += "passed=$($Parsed.passed)" }
    if ($null -ne $Parsed -and $null -ne $Parsed.failed) { $parts += "failed=$($Parsed.failed)" }
    if ($null -ne $Parsed -and $null -ne $Parsed.skipped) { $parts += "skipped=$($Parsed.skipped)" }
    if (-not [string]::IsNullOrWhiteSpace($Extra)) { $parts += $Extra }
    $parts += "durationMs=$DurationMs"
    if (-not [string]::IsNullOrWhiteSpace($LogPath)) { $parts += "log=$LogPath" }
    return ($parts -join ' ')
}

function Get-OrchCheckArgs {
    param($Entry, [string] $Repo)
    $out = @()
    foreach ($arg in @($Entry.Args)) { $out += ([string]$arg).Replace('{repo}', $Repo) }
    return @($out)
}

# One requirement. Returns the text line and the ledger record; the caller owns appends.
function Invoke-OrchCheckEntry {
    param($Entry, [string] $RunId, [string] $Root, [string] $Repo, [string] $Slot,
        [string] $UnityExe, [string] $Agent, [string] $Head, [int] $Dirty, $PathsHash,
        [string] $Paths = '')
    $logDir = Join-Path (Join-Path (Join-Path $Root 'results') 'logs') $RunId
    $logPath = Join-Path $logDir ($Entry.Name + '.log')
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $parsed = $null
    $logText = ''
    $status = 'pass'
    $exitCode = 0
    $reason = $null
    $extra = ''
    if ($Entry.Kind -eq 'internal') {
        if ($Entry.Name -eq 'editor_gate_lint') {
            $lint = Invoke-OrchLintEditorCalls -Repo $Repo -ExtraPaths $Paths
            $output = (@($lint.Text) -join "`n") + "`n"
            $logText = $output
            Write-OrchCheckLog $logPath $output
            if ([string]$lint.Data.verdict -ne 'PASS') { $status = 'fail'; $exitCode = 2 }
            $extra = "files=$($lint.Data.files) findings=$($lint.Data.findings) verdict=$($lint.Data.verdict)"
        } else {
            $status = 'fail'; $exitCode = 2; $extra = 'unknown internal requirement'
            $logText = "unknown internal requirement $($Entry.Name)`n"
            Write-OrchCheckLog $logPath $logText
        }
    } elseif ($Entry.Kind -eq 'script') {
        $scriptPath = [string]$Entry.Script
        if (-not [IO.Path]::IsPathRooted($scriptPath)) { $scriptPath = Join-Path $Repo $scriptPath }
        if (-not [IO.File]::Exists($scriptPath)) {
            $status = 'fail'; $exitCode = 2; $extra = "script not found: $scriptPath"
            $logText = $extra
            Write-OrchCheckLog $logPath $extra
        } else {
            $previous = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try {
                $run = Invoke-OrchCheckProcess -Exe $scriptPath -Arguments @(Get-OrchCheckArgs $Entry $Repo) -WorkDir $Repo
            } finally { $ErrorActionPreference = $previous }
            $logText = $run.output
            Write-OrchCheckLog $logPath $run.output
            $parsed = Get-OrchCheckParsed $Entry $run.output
            $exitCode = [int]$run.exit
            if ($exitCode -ne 0) { $status = 'fail' }
        }
    } elseif ($Entry.Kind -eq 'unity') {
        $unityArgs = @(Get-OrchCheckArgs $Entry $Repo)
        $decision = Get-OrchUnityGateDecision -UnityArgs $unityArgs -Slot $Slot -Root $Root -Explicit $true
        if ($decision.Rule) {
            $status = 'refused'; $exitCode = 6; $reason = [string]$decision.Reason
            $logText = "refused: $($decision.Rule) ($($decision.Reason))`n"
            Write-OrchCheckLog $logPath $logText
            $extra = "rule=$($decision.Rule)"
        } else {
            $exe = Resolve-OrchUnityExe -Root $Root -UnityExe $UnityExe
            $previous = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try {
                $run = Invoke-OrchCheckProcess -Exe $exe -Arguments $unityArgs -WorkDir $Repo
            } finally { $ErrorActionPreference = $previous }
            $logText = $run.output
            Write-OrchCheckLog $logPath $run.output
            $parsed = Get-OrchCheckParsed $Entry $run.output
            $exitCode = [int]$run.exit
            if ($exitCode -ne 0) { $status = 'fail' }
        }
    }
    $watch.Stop()
    $duration = [int]$watch.ElapsedMilliseconds
    $detail = Format-OrchCheckDetail $parsed $duration $logPath $extra
    if ($status -eq 'refused') { $detail = "$reason durationMs=$duration log=$logPath" }
    $record = New-OrchCheckRecord -RunId $RunId -Entry $Entry -Status $status -ExitCode $exitCode `
        -Parsed $parsed -DurationMs $duration -LogPath $logPath -Slot $Slot -Agent $Agent `
        -Head $Head -Dirty $Dirty -PathsHash $PathsHash -Reason $reason
    # A failed record carries its locations so the next reader does not have to open
    # logPath. The log text is already in memory, so this costs no extra process.
    $classification = $null
    if ($status -eq 'fail') {
        $classification = Get-OrchFailureErrors -LogText $logText -Repo $Repo
        $record['errors'] = @($classification.errors)
        $record['errorsTotal'] = [int]$classification.errorsTotal
        $record['known'] = $classification.known
        $record['unclassified'] = [bool]$classification.unclassified
    }
    $label = 'PASS'
    if ($status -eq 'fail') { $label = 'FAIL' }
    if ($status -eq 'refused') { $label = 'REFUSED' }
    $text = "$label $($Entry.Name) $detail"
    if ($null -ne $classification) {
        $shown = @($classification.errors)
        $limit = [Math]::Min(3, $shown.Count)
        for ($i = 0; $i -lt $limit; $i++) {
            $text += "`n  " + (Format-OrchClassifyError $shown[$i])
        }
    }
    return [pscustomobject]@{ Text = $text; Record = $record; Status = $status }
}

function Invoke-OrchCheck {
    param([string[]] $Tokens, [string] $Root, [string] $Actor)
    $parsed = ConvertTo-OrchArgs $Tokens
    $rawNames = Require-OrchOpt $parsed 'requirements'
    $names = @($rawNames -split '[,;]' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if ($names.Count -eq 0) { Throw-Orch 3 'usage: -Requirements must name at least one requirement' }
    $tableFile = Get-OrchOpt $parsed 'requirementsfile'
    if ([string]::IsNullOrWhiteSpace($tableFile)) { $tableFile = Join-Path $PSScriptRoot 'requirements.json' }
    else {
        $tableFile = [IO.Path]::GetFullPath($tableFile)
        # Production always uses the checked-in table; this switch is test-only.
        if (-not (Test-OrchCheckTestPath $tableFile)) {
            Throw-Orch 3 'usage: -RequirementsFile is refused outside test-state'
        }
    }
    $table = @(Read-OrchCheckTable $tableFile)
    $byName = @{}
    foreach ($entry in $table) { $byName[[string]$entry.Name] = $entry }
    $selected = @()
    $ordinal = 0
    foreach ($name in $names) {
        if (-not $byName.ContainsKey($name)) { Throw-Orch 3 "usage: unknown requirement '$name'" }
        $ordinal++
        $entry = $byName[$name]
        $selected += [pscustomobject]@{ Entry = $entry; Order = $ordinal }
    }
    $allowUnproven = Test-OrchCheckFlag $parsed 'allowunproven'
    if (-not $allowUnproven) {
        foreach ($item in $selected) {
            if (-not $item.Entry.Proven) {
                Throw-Orch 3 "usage: requirement '$($item.Entry.Name)' is not proven (use -AllowUnproven)"
            }
        }
    }
    $ordered = @($selected | Sort-Object @{ Expression = { [int]$_.Entry.Tier } }, @{ Expression = { [int]$_.Order } })
    $repo = Get-OrchOpt $parsed 'repo'
    if ([string]::IsNullOrWhiteSpace($repo)) { $repo = Get-OrchLiveRepoRoot }
    $repo = [IO.Path]::GetFullPath($repo).TrimEnd('\')
    $slot = Get-OrchOpt $parsed 'slot'
    if ([string]::IsNullOrWhiteSpace($slot)) { $slot = '' }
    $unityExe = Get-OrchOpt $parsed 'unityexe'
    $agent = Get-OrchOpt $parsed 'agent'
    if ([string]::IsNullOrWhiteSpace($agent)) { $agent = $Actor }
    if ([string]::IsNullOrWhiteSpace($agent)) { $agent = 'orch' }
    $paths = Get-OrchOpt $parsed 'paths'
    $pathsHash = Get-OrchCheckPathsHash $repo $paths
    $head = Get-OrchCheckGitHead $repo
    $dirty = Get-OrchCheckGitDirty $repo
    $runId = 'run-' + (Get-Date).ToString('yyyyMMdd-HHmmssfff', [Globalization.CultureInfo]::InvariantCulture) + '-' + $PID
    $lines = @()
    $records = @()
    $stopped = $null
    foreach ($item in $ordered) {
        $entry = $item.Entry
        if ($null -ne $stopped) {
            $reason = "after $($stopped.Name) $($stopped.Status)"
            $record = New-OrchCheckRecord -RunId $runId -Entry $entry -Status 'skipped' -ExitCode 0 `
                -Parsed $null -DurationMs 0 -LogPath '' -Slot $slot -Agent $agent `
                -Head $head -Dirty $dirty -PathsHash $pathsHash -Reason $reason
            Add-OrchResultRecord -Root $Root -Record $record
            $records += $record
            $lines += "SKIP $($entry.Name) $reason"
            continue
        }
        $result = Invoke-OrchCheckEntry -Entry $entry -RunId $runId -Root $Root -Repo $repo -Slot $slot `
            -UnityExe $unityExe -Agent $agent -Head $head -Dirty $dirty -PathsHash $pathsHash -Paths $paths
        Add-OrchResultRecord -Root $Root -Record $result.Record
        $records += $result.Record
        $lines += $result.Text
        if ($result.Status -ne 'pass') {
            $stopped = [pscustomobject]@{ Name = $entry.Name; Status = $result.Status }
        }
    }
    $verdict = 'PASS'
    $exit = 0
    if (@($records | Where-Object { $_.status -eq 'refused' }).Count -gt 0) { $verdict = 'REFUSED'; $exit = 6 }
    elseif (@($records | Where-Object { $_.status -eq 'fail' }).Count -gt 0) { $verdict = 'FAIL'; $exit = 2 }
    $lines += "CHECK run=$runId verdict=$verdict"
    $script:OrchResultExit = $exit
    return (New-OrchOutput $lines ([ordered]@{
        runId = $runId; verdict = $verdict; head = $head; dirty = $dirty
        pathsHash = $pathsHash; requirements = @($records)
    }))
}

function Invoke-CheckCommand {
    param([string[]] $Tokens, [string] $Root, [string] $Actor)
    return (Invoke-OrchCheck -Tokens $Tokens -Root $Root -Actor $Actor)
}
