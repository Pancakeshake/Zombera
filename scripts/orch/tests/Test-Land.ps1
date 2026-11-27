# Test-Land.ps1 - offline tests for tools\Land-OrchToLive.ps1.
# Every source repo, target repo and backup is under the lab test-state. No network,
# no git command in a target, and nothing outside test-state is written.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path $testBase ('land-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = [IO.Path]::GetFullPath($StateRoot)
if (-not $StateRoot.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "refusing a state root outside test-state: $StateRoot"
}
$null = [IO.Directory]::CreateDirectory($StateRoot)
$tool = Join-Path $labRoot 'scripts\orch\tools\Land-OrchToLive.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Write-Utf8([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Git([string] $Repo, [string] $Arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.Arguments = '-C "' + $Repo.Replace('"', '\"') + '" ' + $Arguments
    $psi.WorkingDirectory = $Repo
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
function Get-Hashes([string] $Root) {
    $map = @{}
    if (-not [IO.Directory]::Exists($Root)) { return $map }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        foreach ($f in @([IO.Directory]::GetFiles($Root, '*', [IO.SearchOption]::AllDirectories))) {
            $rel = $f.Substring($Root.Length).TrimStart('\')
            $bytes = [IO.File]::ReadAllBytes($f)
            $map[$rel] = [BitConverter]::ToString($sha.ComputeHash($bytes))
        }
    } finally { $sha.Dispose() }
    return $map
}
function New-Fixture([string] $Name) {
    $dir = Join-Path $StateRoot $Name
    $src = Join-Path $dir 'source'
    $tgt = Join-Path $dir 'target'
    $null = [IO.Directory]::CreateDirectory((Join-Path $src 'scripts\orch'))
    $null = [IO.Directory]::CreateDirectory((Join-Path $src 'scripts\agents'))
    Write-Utf8 (Join-Path $src 'scripts\orch\a.ps1') "base a`nline2`n"
    Write-Utf8 (Join-Path $src 'scripts\orch\b.ps1') "base b`n"
    Write-Utf8 (Join-Path $src 'scripts\agents\c.ps1') "base c`n"
    Write-Utf8 (Join-Path $src 'README.txt') "outside`n"
    $null = Git $src 'init -q'
    $null = Git $src 'config user.email land@test'
    $null = Git $src 'config user.name land-test'
    $null = Git $src 'add -A'
    $null = Git $src 'commit -q -m base'
    $base = (Git $src 'rev-parse HEAD').Out.Trim()
    Write-Utf8 (Join-Path $src 'scripts\orch\a.ps1') "head a`nline2 changed`n"
    [IO.File]::Delete((Join-Path $src 'scripts\orch\b.ps1'))
    Write-Utf8 (Join-Path $src 'scripts\orch\d.ps1') "new d`n"
    Write-Utf8 (Join-Path $src 'scripts\agents\c.ps1') "head c`n"
    $null = Git $src 'add -A'
    $null = Git $src 'commit -q -m head'
    # Target starts as -Base with mixed live line endings: a=CRLF, b/c=LF.
    $null = [IO.Directory]::CreateDirectory((Join-Path $tgt 'scripts\orch'))
    $null = [IO.Directory]::CreateDirectory((Join-Path $tgt 'scripts\agents'))
    [IO.File]::WriteAllText((Join-Path $tgt 'scripts\orch\a.ps1'), "base a`r`nline2`r`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $tgt 'scripts\orch\b.ps1'), "base b`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $tgt 'scripts\agents\c.ps1'), "base c`n", (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]@{
        Dir = $dir; Source = $src; Target = $tgt; Base = $base
        Backup = (Join-Path $dir 'backup'); Before = (Get-Hashes $tgt)
    }
}
function Invoke-Land($Fixture, [switch] $Apply, [string] $ToolPath = '', [string] $Backup = '') {
    if ([string]::IsNullOrWhiteSpace($ToolPath)) { $ToolPath = $script:tool }
    if ([string]::IsNullOrWhiteSpace($Backup)) { $Backup = $Fixture.Backup }
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $ToolPath, '-Source', $Fixture.Source, '-Target', $Fixture.Target, '-Base', $Fixture.Base, '-BackupRoot', $Backup)
    if ($Apply) { $all += '-Apply' }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@($all | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' ')
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start(); $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEnd(); $err = $p.StandardError.ReadToEnd(); $p.WaitForExit()
    return [pscustomobject]@{ Exit = [int]$p.ExitCode; Out = [string]$out; Err = [string]$err; Text = [string]$out + [string]$err }
}
function New-Broken([string] $Name, [string] $Old, [string] $New) {
    $text = [IO.File]::ReadAllText($tool, [Text.Encoding]::UTF8)
    if ($text.IndexOf($Old) -lt 0) { throw "broken copy: pattern not found: $Old" }
    $path = Join-Path $StateRoot ($Name + '.ps1')
    [IO.File]::WriteAllText($path, $text.Replace($Old, $New), (New-Object Text.UTF8Encoding($false)))
    return $path
}
function Get-Text([string] $Path) { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) }

Write-Host 'dry run: lists A/M/D and the diffstat, writes nothing'
$f = New-Fixture 'dry'
$r = Invoke-Land $f
$after = Get-Hashes $f.Target
$same = ($after.Count -eq $f.Before.Count)
foreach ($k in $f.Before.Keys) { if (-not $after.ContainsKey($k) -or [string]$after[$k] -ne [string]$f.Before[$k]) { $same = $false } }
Check 'exit 0 and the add/change/delete list is printed' ($r.Exit -eq 0 -and $r.Out -match 'change\s+scripts\\orch\\a\.ps1' -and $r.Out -match 'deleted\s+scripts\\orch\\b\.ps1' -and $r.Out -match 'add\s+scripts\\orch\\d\.ps1') $r.Text
Check 'a one-line diffstat is printed' ($r.Out -match 'diffstat: \d+ files? changed')
Check 'dry run leaves every target byte alone' $same
$broken = New-Broken 'broken-dry' 'if (-not $Apply) {' 'if ($false) {'
$fb = New-Fixture 'dry-broken'
$rb = Invoke-Land $fb -ToolPath $broken
$changed = ((Get-Hashes $fb.Target)['scripts\orch\a.ps1'] -ne $fb.Before['scripts\orch\a.ps1'])
MustDetect 'the dry-run check catches a copy that writes without -Apply' $changed

Write-Host 'a target changed since -Base is refused with exit 2 and the file name'
$f = New-Fixture 'refuse'
Write-Utf8 (Join-Path $f.Target 'scripts\orch\a.ps1') "someone changed live`r`n"
$r = Invoke-Land $f
Check 'exit 2 and the changed file is named' ($r.Exit -eq 2 -and $r.Text -match 'scripts\\orch\\a\.ps1') "exit=$($r.Exit) $($r.Text)"
Check 'the refused file was not overwritten' ((Get-Text (Join-Path $f.Target 'scripts\orch\a.ps1')) -eq "someone changed live`r`n")
$broken = New-Broken 'broken-refuse' 'if ((ConvertTo-Lf $targetText) -cne (ConvertTo-Lf $baseText)) { $refused += $item.Rel }' 'if ($false) { $refused += $item.Rel }'
$fb = New-Fixture 'refuse-broken'
Write-Utf8 (Join-Path $fb.Target 'scripts\orch\a.ps1') "someone changed live`r`n"
$rb = Invoke-Land $fb -ToolPath $broken
MustDetect 'the refusal check catches a copy that skips the -Base comparison' ($rb.Exit -ne 2)

Write-Host 'apply backs up first, then copies, and never deletes'
$f = New-Fixture 'apply'
$r = Invoke-Land $f -Apply
$backupA = Join-Path $f.Backup 'scripts\orch\a.ps1'
$backupC = Join-Path $f.Backup 'scripts\agents\c.ps1'
Check 'exit 0, backup directory and restore.ps1 exist' ($r.Exit -eq 0 -and (Test-Path -LiteralPath $backupA) -and (Test-Path -LiteralPath (Join-Path $f.Backup 'restore.ps1'))) $r.Text
Check 'the backup is the pre-apply target byte-for-byte' ((Get-Text $backupA) -eq "base a`r`nline2`r`n")
$afterA = Get-Text (Join-Path $f.Target 'scripts\orch\a.ps1')
Check 'the changed file was copied' ($afterA.Contains('head a') -and $afterA.Contains('line2 changed'))
Check 'the added file was created' (Test-Path -LiteralPath (Join-Path $f.Target 'scripts\orch\d.ps1'))
Check 'the deleted file is still in the target' (Test-Path -LiteralPath (Join-Path $f.Target 'scripts\orch\b.ps1'))
$broken = New-Broken 'broken-backup' '[IO.File]::Copy($targetPath, $backupPath, $true)' '# no backup'
$fb = New-Fixture 'apply-broken'
$rb = Invoke-Land $fb -ToolPath $broken -Apply
MustDetect 'the backup check catches an apply that copies without a backup' (-not (Test-Path -LiteralPath (Join-Path $fb.Backup 'scripts\orch\a.ps1')))

Write-Host 'restore.ps1 puts the target back byte-for-byte'
$f = New-Fixture 'restore'
$r = Invoke-Land $f -Apply
$before = Get-Hashes $f.Target
$restore = Join-Path $f.Backup 'restore.ps1'
$rp = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $restore 2>&1
$restored = Get-Hashes $f.Target
$same = ($restored.Count -eq $f.Before.Count)
foreach ($k in $f.Before.Keys) { if (-not $restored.ContainsKey($k) -or [string]$restored[$k] -ne [string]$f.Before[$k]) { $same = $false } }
Check 'restore exits 0 and removes the created file' ($LASTEXITCODE -eq 0 -and -not (Test-Path -LiteralPath (Join-Path $f.Target 'scripts\orch\d.ps1')))
Check 'restore matches the pre-apply hashes byte-for-byte' $same
$fb = New-Fixture 'restore-broken'
$rb = Invoke-Land $fb -Apply
$b2 = Join-Path $fb.Backup 'broken-restore.ps1'
[IO.File]::WriteAllText($b2, (Get-Text (Join-Path $fb.Backup 'restore.ps1')).Replace('[IO.File]::Copy($src, $dst, $true)', '[IO.File]::WriteAllText($dst, ''broken'')'), (New-Object Text.UTF8Encoding($false)))
$null = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $b2 2>&1
$brokenHashes = Get-Hashes $fb.Target
$detected = $false
foreach ($k in $fb.Before.Keys) { if ($brokenHashes.ContainsKey($k) -and [string]$brokenHashes[$k] -ne [string]$fb.Before[$k]) { $detected = $true } }
MustDetect 'the restore check catches a restore that writes different bytes' $detected

Write-Host 'line endings are kept (CRLF stays CRLF, LF stays LF, new files CRLF)'
$f = New-Fixture 'eol'
$r = Invoke-Land $f -Apply
$a = Get-Text (Join-Path $f.Target 'scripts\orch\a.ps1')
$c = Get-Text (Join-Path $f.Target 'scripts\agents\c.ps1')
$d = Get-Text (Join-Path $f.Target 'scripts\orch\d.ps1')
Check 'an existing CRLF file stays CRLF' ($a.Contains("`r`n") -and -not ($a -replace "`r`n", '').Contains("`n"))
Check 'an existing LF file stays LF' ($c.Contains("`n") -and -not $c.Contains("`r"))
Check 'a new file is CRLF' ($d.Contains("`r`n") -and -not ($d -replace "`r`n", '').Contains("`n"))
$broken = New-Broken 'broken-eol' '$style = Get-EolStyle $targetPath' '$style = ''lf'''
$fb = New-Fixture 'eol-broken'
$rb = Invoke-Land $fb -ToolPath $broken -Apply
$ba = Get-Text (Join-Path $fb.Target 'scripts\orch\a.ps1')
MustDetect 'the line-ending check catches a copy that always writes LF' ($ba.Contains("`n") -and -not $ba.Contains("`r`n"))

Write-Host ''
Write-Host "land: $script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
