# Test-OrchLand.ps1 - `orch land`: dry-run plan, gates, apply, and committing only the lab's hunks.
# Every lab, target, backup and state root is under the lab test-state. No network, no live path,
# no Unity, no push. Windows PowerShell 5.1 only. Exit 0 means every check passed.
[CmdletBinding()]
param()

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$ErrorActionPreference = 'Stop'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = [IO.Path]::GetFullPath((Join-Path $testBase ('land-cmd-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)))
if (-not $root.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a root outside test-state: $root" }
$null = [IO.Directory]::CreateDirectory($root)
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:baseVars = @{
    ORCH_TEST_DEFAULT_ROOT = (Join-Path $root 'default-store')
    ORCH_ROOT = (Join-Path $root 'default-store')
    ORCH_FLEET_ROOT = (Join-Path $root 'default-fleet')
    ORCH_REPO_ROOT = (Join-Path $root 'no-live')
}

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}
function Invoke-Host([string[]] $HostArgs, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $script:baseVars.Keys) { $psi.EnvironmentVariables[$k] = [string]$script:baseVars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-OrchTestTree $p.Id }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}
function Invoke-OrchCli([string] $State, [string[]] $CliArgs) {
    return Invoke-Host (@($orch) + $CliArgs + @('-StateRoot', $State))
}
function Invoke-Git([string] $Repo, [string[]] $GitArgs) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $text = @(& git -C $Repo @GitArgs 2>&1 | ForEach-Object { [string]$_ }) }
    finally { $ErrorActionPreference = $old }
    return [pscustomobject]@{ exit = $LASTEXITCODE; out = ($text -join "`n"); lines = $text }
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) {
    Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n")
}
function Get-ShaBytes([byte[]] $Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Bytes)) } finally { $sha.Dispose() }
}
function Get-TreeHashes([string] $Dir) {
    $map = @{}
    if (-not [IO.Directory]::Exists($Dir)) { return $map }
    foreach ($f in @([IO.Directory]::GetFiles($Dir, '*', [IO.SearchOption]::AllDirectories))) {
        $rel = $f.Substring($Dir.Length).TrimStart('\')
        if ($rel -match '^\.git(\\|/)') { continue }
        $map[$rel] = Get-ShaBytes ([IO.File]::ReadAllBytes($f))
    }
    return $map
}
function Test-TreeSame([string] $Dir, $Before) {
    $after = Get-TreeHashes $Dir
    if ($after.Count -ne $Before.Count) { return $false }
    foreach ($k in $Before.Keys) {
        if (-not $after.ContainsKey($k) -or [string]$after[$k] -ne [string]$Before[$k]) { return $false }
    }
    return $true
}
function Get-TextOf($Result) { return ([string]$Result.out + "`n" + [string]$Result.err) }
function Get-NormText($Result) { return ((Get-TextOf $Result) -replace '\\', '/') }
function Get-Head([string] $Repo) { return (Invoke-Git $Repo @('rev-parse', 'HEAD')).out.Trim() }
function Test-IndexClean([string] $Repo) { return ((Invoke-Git $Repo @('diff', '--cached', '--quiet')).exit -eq 0) }
function Copy-Tree([string] $Source, [string] $Target) {
    $null = [IO.Directory]::CreateDirectory($Target)
    foreach ($f in @([IO.Directory]::GetFiles($Source, '*', [IO.SearchOption]::AllDirectories))) {
        $rel = $f.Substring($Source.Length).TrimStart('\')
        if ($rel -match '^\.git(\\|/)') { continue }
        $dst = Join-Path $Target $rel
        $dir = [IO.Path]::GetDirectoryName($dst)
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        [IO.File]::Copy($f, $dst, $true)
    }
}
function New-Repo([string] $Dir) {
    $null = [IO.Directory]::CreateDirectory($Dir)
    $null = Invoke-Git $Dir @('init', '-q')
    $null = Invoke-Git $Dir @('config', 'user.email', 'land@test')
    $null = Invoke-Git $Dir @('config', 'user.name', 'land-test')
    $null = Invoke-Git $Dir @('config', 'core.autocrlf', 'false')
}
$baseA = "a01`na02`na03`na04`na05`na06`na07`na08`na09`na10`na11`na12`n"
$labA = "a01`na02`na03`na04`na05`na06`na07`na08`na09`nlab-a10`na11`na12`n"
$farA = "a01`na02`ntheirs-far`na03`na04`na05`na06`na07`na08`na09`na10`na11`na12`n"
$farLab = "a01`na02`ntheirs-far`na03`na04`na05`na06`na07`na08`na09`nlab-a10`na11`na12`n"
$nearA = "a01`na02`na03`na04`na05`ntheirs-near`na06`na07`na08`na09`na10`na11`na12`n"
$nearLab = "a01`na02`na03`na04`na05`ntheirs-near`na06`nlab-a07`na08`na09`na10`na11`na12`n"
function New-Case([string] $Name, [scriptblock] $BeforeLab = $null) {
    $dir = Join-Path $root $Name
    $target = Join-Path $dir 'target'
    $lab = Join-Path $dir 'lab'
    $state = Join-Path $dir 'state'
    $null = [IO.Directory]::CreateDirectory($dir)
    New-Repo $target
    Write-Text (Join-Path $target 'scripts\orch\a.ps1') $baseA
    Write-Text (Join-Path $target 'scripts\orch\b.ps1') "b0`n"
    Write-Text (Join-Path $target 'scripts\orch\nested\c.ps1') "c0`n"
    Write-Text (Join-Path $target 'scripts\agents\d.ps1') "d0`n"
    $null = Invoke-Git $target @('add', '-A')
    $r = Invoke-Git $target @('commit', '-q', '-m', 'base')
    if ($r.exit -ne 0) { throw "target commit failed: $($r.out)" }
    if ($null -ne $BeforeLab) { & $BeforeLab $target }
    New-Repo $lab
    Copy-Tree $target $lab
    $null = Invoke-Git $lab @('add', '-A')
    $r = Invoke-Git $lab @('commit', '-q', '-m', 'lab base')
    if ($r.exit -ne 0) { throw "lab root commit failed: $($r.out)" }
    return [pscustomobject]@{ Name = $Name; Dir = $dir; Target = $target; Lab = $lab; State = $state }
}
function Set-Lab($Case, [hashtable] $Files, [string] $Message = 'lab change') {
    foreach ($k in @($Files.Keys)) { Write-Text (Join-Path $Case.Lab $k) ([string]$Files[$k]) }
    $null = Invoke-Git $Case.Lab @('add', '-A')
    $r = Invoke-Git $Case.Lab @('commit', '-q', '-m', $Message)
    if ($r.exit -ne 0) { throw "lab commit failed: $($r.out)" }
}
function Invoke-Land($Case, [string[]] $Extra = @()) {
    return Invoke-OrchCli $Case.State (@('land', '-Lab', $Case.Lab, '-Target', $Case.Target) + $Extra)
}
function Get-Events([string] $State) {
    $path = Join-Path $State 'events.jsonl'
    $list = @()
    if (-not [IO.File]::Exists($path)) { return @() }
    foreach ($line in @([IO.File]::ReadLines($path))) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $list += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }
    }
    return @($list)
}
function New-Say([string] $State, [string] $Words = 'land it') {
    $r = Invoke-OrchCli $State @('user', 'say', '-Words', $Words, '-Chat', 'land', '-Actor', 'user')
    $seq = 0
    foreach ($e in @(Get-Events $State)) { if ([string]$e.cmd -ceq 'user.say') { $seq = [int]$e.seq } }
    return [pscustomobject]@{ exit = $r.exit; seq = $seq; result = $r }
}
function New-HeldSlot([string] $State) {
    $booking = Join-Path $State 'booking.json'
    Write-Json $booking ([ordered]@{ runner = 'run.ps1'; gates = @('exit-code-0'); kind = 'editor' })
    $b = Invoke-OrchCli $State @('queue', 'book', 'held', '-Owner', 'alice', '-Kind', 'editor', '-Booking', $booking, '-Actor', 'alice')
    if ($b.exit -ne 0) { throw "queue book failed: $(Get-TextOf $b)" }
    $g = Invoke-OrchCli $State @('queue', 'go', 'held', '-Actor', 'alice')
    if ($g.exit -ne 0) { throw "queue go failed: $(Get-TextOf $g)" }
}
function Get-LandDir([string] $State) { return (Join-Path $State 'artifacts\orch\land') }
function Get-Record([string] $State) {
    $dir = Get-LandDir $State
    $files = @(Get-ChildItem -LiteralPath $dir -Filter 'land-*.json' -File -ErrorAction SilentlyContinue | Sort-Object Name)
    if ($files.Count -lt 1) { return $null }
    return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($files[-1].FullName, [Text.Encoding]::UTF8)))
}
function Get-Backup([string] $State) {
    $dir = Get-LandDir $State
    $dirs = @(Get-ChildItem -LiteralPath $dir -Directory -Filter 'backup-*' -ErrorAction SilentlyContinue | Sort-Object Name)
    if ($dirs.Count -lt 1) { return '' }
    return $dirs[-1].FullName
}

Write-Host "land: evidence under $root"

# 1. Dry run: the copy list, holder and commit plan; the target is untouched.
Write-Host "`n[1] dry run"
$c = New-Case 'dry'
Set-Lab $c @{ 'scripts\orch\a.ps1' = $labA; 'scripts\agents\d.ps1' = "d0`nlab-d`n" }
$before = Get-TreeHashes $c.Target
$headBefore = Get-Head $c.Target
$r = Invoke-Land $c
$text = Get-NormText $r
Check 'dry run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'dry run lists both changed files' ($text -match 'change\s+scripts/orch/a\.ps1' -and $text -match 'change\s+scripts/agents/d\.ps1') $text
Check 'dry run prints holder=none' ($text -match '(?m)^holder=none$') $text
Check 'the commit plan is ok for both files' ($text -match 'commit ok\s+scripts/orch/a\.ps1' -and $text -match 'commit ok\s+scripts/agents/d\.ps1') $text
Check 'dry run leaves the target bytes unchanged' (Test-TreeSame $c.Target $before)
Check 'dry run leaves the target index unchanged' (Test-IndexClean $c.Target)
Check 'dry run leaves the target log unchanged' ((Get-Head $c.Target) -eq $headBefore)
Check 'dry run writes no record' (-not (Test-Path -LiteralPath (Get-LandDir $c.State)))

# 2. -Apply without a recorded user.say, then with a seq that is a hold.set.
Write-Host "`n[2] apply without a user.say seq"
$c = New-Case 'no-userseq'
Set-Lab $c @{ 'scripts\orch\a.ps1' = $labA }
$before = Get-TreeHashes $c.Target
$headBefore = Get-Head $c.Target
$r = Invoke-Land $c @('-Apply')
Check 'exit 2 when -Apply has no -UserSeq' ($r.exit -eq 2) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the refusal names -UserSeq/user.say' ((Get-TextOf $r) -match '(?i)userseq|user\.say') (Get-TextOf $r)
Check 'nothing is written without -UserSeq' ((Test-TreeSame $c.Target $before) -and ((Get-Head $c.Target) -eq $headBefore))
$null = New-Say $c.State
$h = Invoke-OrchCli $c.State @('hold', 'set', 'bridge-launch', '-Reason', 'test', '-Actor', 'user')
$seqs = @(Get-Events $c.State)
$holdSeq = 0
foreach ($e in $seqs) { if ([string]$e.cmd -ceq 'hold.set') { $holdSeq = [int]$e.seq } }
$r = Invoke-Land $c @('-Apply', '-UserSeq', [string]$holdSeq)
Check 'a seq that is not user.say exits 2' ($r.exit -eq 2 -and (Get-TextOf $r) -match 'not a user\.say') "exit=$($r.exit) $(Get-TextOf $r)"
Check 'nothing is written for a non-user.say seq' ((Test-TreeSame $c.Target $before) -and ((Get-Head $c.Target) -eq $headBefore))

# 3. A held editor slot refuses with exit 6 before any write.
Write-Host "`n[3] held editor slot"
$c = New-Case 'held'
Set-Lab $c @{ 'scripts\orch\a.ps1' = $labA }
$say = New-Say $c.State
New-HeldSlot $c.State
$before = Get-TreeHashes $c.Target
$headBefore = Get-Head $c.Target
$r = Invoke-Land $c @('-Apply', '-UserSeq', [string]$say.seq)
Check 'a held slot exits 6' ($r.exit -eq 6) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the refusal names the holder' ((Get-TextOf $r) -match 'editor slot held by alice; no landing during a slot') (Get-TextOf $r)
Check 'nothing is written during a held slot' ((Test-TreeSame $c.Target $before) -and ((Get-Head $c.Target) -eq $headBefore))

# 4. Staged changes in the target index refuse a message apply before any write.
Write-Host "`n[4] staged target index"
$c = New-Case 'staged'
Set-Lab $c @{ 'scripts\orch\a.ps1' = $labA }
$say = New-Say $c.State
Write-Text (Join-Path $c.Target 'scripts\orch\staged.ps1') "staged`n"
$null = Invoke-Git $c.Target @('add', '--', 'scripts/orch/staged.ps1')
[IO.File]::Delete((Join-Path $c.Target 'scripts\orch\staged.ps1'))
$before = Get-TreeHashes $c.Target
$headBefore = Get-Head $c.Target
$r = Invoke-Land $c @('-Apply', '-UserSeq', [string]$say.seq, '-Message', 'land it')
Check 'a staged index with -Message exits 2' ($r.exit -eq 2) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the refusal names staged changes' ((Get-TextOf $r) -match 'target index has staged changes') (Get-TextOf $r)
Check 'nothing is written with a staged index' ((Test-TreeSame $c.Target $before) -and ((Get-Head $c.Target) -eq $headBefore))

# 5. An uncommitted lab change is refused.
Write-Host "`n[5] uncommitted lab"
$c = New-Case 'lab-dirty'
Write-Text (Join-Path $c.Lab 'scripts\orch\a.ps1') "uncommitted lab line`n"
$r = Invoke-Land $c
Check 'an uncommitted lab change exits 2' ($r.exit -eq 2) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the refusal says commit the lab first' ((Get-TextOf $r) -match 'commit the lab first') (Get-TextOf $r)

# 6. A target changed since the base passes the tool's exit 2 through.
Write-Host "`n[6] moved target"
$c = New-Case 'moved'
Set-Lab $c @{ 'scripts\orch\a.ps1' = $labA }
Write-Text (Join-Path $c.Target 'scripts\orch\a.ps1') "someone else changed the target`n"
$before = Get-TreeHashes $c.Target
$headBefore = Get-Head $c.Target
$r = Invoke-Land $c
Check 'a moved target exits 2' ($r.exit -eq 2) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the moved file is named' ((Get-NormText $r) -match 'refused: target changed since .*scripts/orch/a\.ps1') (Get-NormText $r)
Check 'the moved target is not overwritten' (Test-TreeSame $c.Target $before)
Check 'the moved target log is unchanged' ((Get-Head $c.Target) -eq $headBefore)

# 7. Apply without a message lands bytes and a backup, and makes no commit.
Write-Host "`n[7] apply without a message"
$c = New-Case 'apply-no-msg'
Set-Lab $c @{ 'scripts\orch\a.ps1' = $labA }
$say = New-Say $c.State
$headBefore = Get-Head $c.Target
$preBytes = [IO.File]::ReadAllBytes((Join-Path $c.Target 'scripts\orch\a.ps1'))
$r = Invoke-Land $c @('-Apply', '-UserSeq', [string]$say.seq)
Check 'apply without a message exits 0' ($r.exit -eq 0) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the lab bytes landed in the target' ([IO.File]::ReadAllText((Join-Path $c.Target 'scripts\orch\a.ps1')) -eq $labA)
$backup = Get-Backup $c.State
Check 'a backup folder exists and holds the pre-apply bytes' ($backup -ne '' -and (Test-Path -LiteralPath (Join-Path $backup 'scripts\orch\a.ps1')) -and ((Get-ShaBytes ([IO.File]::ReadAllBytes((Join-Path $backup 'scripts\orch\a.ps1')))) -eq (Get-ShaBytes $preBytes)))
Check 'apply without a message makes no commit' ((Get-Head $c.Target) -eq $headBefore)
Check 'apply without a message leaves the index unchanged' (Test-IndexClean $c.Target)
Check 'apply prints the backup marker' ((Get-TextOf $r) -match '(?i)backup:') (Get-TextOf $r)
$rec = Get-Record $c.State
Check 'the record exists and has no commit hash' ($null -ne $rec -and $null -eq $rec.commit)

# 8. Apply with -Message commits the lab hunk only, keeping someone else's far uncommitted edit.
Write-Host "`n[8] apply with a message, far uncommitted edit"
$c = New-Case 'far-edit' { param($t) Write-Text (Join-Path $t 'scripts\orch\a.ps1') $farA }
Set-Lab $c @{ 'scripts\orch\a.ps1' = $farLab }
$say = New-Say $c.State
$headBefore = Get-Head $c.Target
$r = Invoke-Land $c @('-Apply', '-UserSeq', [string]$say.seq, '-Message', 'land it')
Check 'message apply exits 0' ($r.exit -eq 0) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the commit line names one file' ((Get-NormText $r) -match 'committed [0-9a-f]+ files=1') (Get-NormText $r)
$headAfter = Get-Head $c.Target
Check 'exactly one new commit was made' ($headAfter -ne $headBefore)
$shown = (Invoke-Git $c.Target @('show', 'HEAD:scripts/orch/a.ps1')).out
Check 'the commit has the lab line and not their edit' (($shown.Contains('lab-a10')) -and (-not $shown.Contains('theirs-far'))) $shown
$work = [IO.File]::ReadAllText((Join-Path $c.Target 'scripts\orch\a.ps1'))
Check 'the working tree has both the lab line and their edit' (($work.Contains('lab-a10')) -and ($work.Contains('theirs-far'))) $work
$diff = (Invoke-Git $c.Target @('diff', '--', 'scripts/orch/a.ps1')).out
Check 'git diff still shows their uncommitted edit' ($diff.Contains('+theirs-far')) $diff
$rec = Get-Record $c.State
Check 'the record exists under the test root' ($null -ne $rec)
Check 'the record names the commit' ($null -ne $rec -and [string]$rec.commit -eq $headAfter) "record=$(if ($null -ne $rec) { $rec.commit }) head=$headAfter"
Check 'the record has one ok file' ($null -ne $rec -and @($rec.files).Count -eq 1 -and [string]@($rec.files)[0].plan -eq 'ok')

# 9. A lab hunk next to someone else's uncommitted edit lands but cannot be committed.
Write-Host "`n[9] adjacent uncommitted edit"
$c = New-Case 'near-edit' { param($t) Write-Text (Join-Path $t 'scripts\orch\a.ps1') $nearA }
Set-Lab $c @{ 'scripts\orch\a.ps1' = $nearLab }
$say = New-Say $c.State
$headBefore = Get-Head $c.Target
$r = Invoke-Land $c @('-Apply', '-UserSeq', [string]$say.seq, '-Message', 'land it')
$text = Get-NormText $r
Check 'a near edit still exits 0 after the apply' ($r.exit -eq 0) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the near file is a commit skip' ($text -match 'commit skip\s+scripts/orch/a\.ps1 \(\w') $text
Check 'the near file is left uncommitted' ($text -match 'left uncommitted: scripts/orch/a\.ps1') $text
Check 'no commit is made with no ok file' (($text -match '(?m)^nothing committed$') -and ((Get-Head $c.Target) -eq $headBefore)) $text
$work = [IO.File]::ReadAllText((Join-Path $c.Target 'scripts\orch\a.ps1'))
Check 'the near lab line is landed in the working tree' ($work.Contains('lab-a07')) $work

# 10. A file untracked in the target lands but is never committed.
Write-Host "`n[10] untracked in target"
$c = New-Case 'untracked' { param($t) Write-Text (Join-Path $t 'scripts\orch\u.ps1') "u0`n" }
Set-Lab $c @{ 'scripts\orch\u.ps1' = "u0`nlab-u`n" }
$say = New-Say $c.State
$headBefore = Get-Head $c.Target
$r = Invoke-Land $c @('-Apply', '-UserSeq', [string]$say.seq, '-Message', 'land it')
$text = Get-NormText $r
Check 'an untracked target file still exits 0' ($r.exit -eq 0) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the untracked file is a skip with the reason' ($text -match 'commit skip\s+scripts/orch/u\.ps1 \(untracked in target\)') $text
Check 'the untracked file lands' ([IO.File]::ReadAllText((Join-Path $c.Target 'scripts\orch\u.ps1')) -eq "u0`nlab-u`n")
Check 'the untracked file is not committed' (($text -match 'left uncommitted: scripts/orch/u\.ps1') -and ((Get-Head $c.Target) -eq $headBefore))

# 11. A brand-new lab file lands and is committed via -MessageFile.
Write-Host "`n[11] new lab file, -MessageFile"
$c = New-Case 'new-file'
Set-Lab $c @{ 'scripts\orch\new.ps1' = "brand new`n" }
$say = New-Say $c.State
$messageFile = Join-Path $c.Dir 'message.txt'
Write-Text $messageFile "land the new file`n"
$r = Invoke-Land $c @('-Apply', '-UserSeq', [string]$say.seq, '-MessageFile', $messageFile)
Check 'a new lab file apply exits 0' ($r.exit -eq 0) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the new file lands in the target' ((([IO.File]::ReadAllText((Join-Path $c.Target 'scripts\orch\new.ps1'))) -replace "`r`n", "`n") -eq "brand new`n")
$shown = (Invoke-Git $c.Target @('show', 'HEAD:scripts/orch/new.ps1')).out
Check 'the new file is in the commit' ($shown.Contains('brand new')) $shown
Check 'the message file is the commit message' (((Invoke-Git $c.Target @('log', '-1', '--format=%s')).out).Trim() -eq 'land the new file')

# 12. Message options need -Apply, and both together are refused.
Write-Host "`n[12] message option errors"
$c = New-Case 'message-args'
Set-Lab $c @{ 'scripts\orch\a.ps1' = $labA }
$say = New-Say $c.State
$before = Get-TreeHashes $c.Target
$headBefore = Get-Head $c.Target
$r = Invoke-Land $c @('-Message', 'x')
Check '-Message without -Apply exits 3' ($r.exit -eq 3) "exit=$($r.exit) $(Get-TextOf $r)"
$msgFile = Join-Path $c.Dir 'both.txt'
Write-Text $msgFile "both`n"
$r = Invoke-Land $c @('-Apply', '-UserSeq', [string]$say.seq, '-Message', 'x', '-MessageFile', $msgFile)
Check '-Message and -MessageFile together exit 3' ($r.exit -eq 3) "exit=$($r.exit) $(Get-TextOf $r)"
Check 'the message errors write nothing' ((Test-TreeSame $c.Target $before) -and ((Get-Head $c.Target) -eq $headBefore))

Write-Host ''
Write-Host "land: $script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
