# Test-LandBinary.ps1 - offline tests for binary-safe landing in tools\Land-OrchToLive.ps1.
# Proves brief orch-t19a item 1: a PNG lands byte-identical, text keeps its target line
# endings, a corrupted write is caught by the post-apply verify (exit 4), and the verify
# check is effective (a broken copy with verification disabled does not exit 4).
# Every source repo, target repo and backup is under the lab test-state. No network and
# no git command in a target. Must-detects use broken copies of the real tool and its
# shared helper (tools\OrchLandCommon.ps1, per parallel-plan.md), never the real files.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path $testBase ('land-binary-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = [IO.Path]::GetFullPath($StateRoot).TrimEnd('\')
if (-not $StateRoot.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "refusing a state root outside test-state: $StateRoot"
}
$null = [IO.Directory]::CreateDirectory($StateRoot)
$tool = Join-Path $labRoot 'scripts\orch\tools\Land-OrchToLive.ps1'
$common = Join-Path $labRoot 'scripts\orch\tools\OrchLandCommon.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0

# Two real, deterministic 24x24 PNG images. The base PNG (A) is the pre-apply target and
# the head PNG (B) is the git blob the tool must land. Both have invalid-UTF8 lead bytes,
# so any text read/write path corrupts them.
$script:PngBaseB64 = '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'
$script:PngHeadB64 = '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'

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Write-Bytes([string] $Path, [byte[]] $Bytes) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllBytes($Path, $Bytes)
}
function Write-Utf8([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Get-Text([string] $Path) { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) }
function Get-Sha([byte[]] $Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Bytes)) } finally { $sha.Dispose() }
}
function Get-Hashes([string] $Root) {
    $map = @{}
    if (-not [IO.Directory]::Exists($Root)) { return $map }
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        foreach ($f in @([IO.Directory]::GetFiles($Root, '*', [IO.SearchOption]::AllDirectories))) {
            $rel = $f.Substring($Root.Length).TrimStart('\')
            $map[$rel] = [BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($f)))
        }
    } finally { $sha.Dispose() }
    return $map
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
function Invoke-Land($Fixture, [switch] $Apply, [string] $ToolPath = '', [string] $Backup = '') {
    if ([string]::IsNullOrWhiteSpace($ToolPath)) { $ToolPath = $script:tool }
    if ([string]::IsNullOrWhiteSpace($Backup)) { $Backup = $Fixture.Backup }
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $ToolPath,
        '-Source', $Fixture.Source, '-Target', $Fixture.Target, '-Base', $Fixture.Base, '-BackupRoot', $Backup)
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
# Source git repo at a base commit, a changed head commit with real PNG bytes and LF text,
# and a target checked out at -Base whose text files use live (CRLF / LF) line endings.
function New-Fixture([string] $Name) {
    $dir = Join-Path $StateRoot $Name
    $src = Join-Path $dir 'source'
    $tgt = Join-Path $dir 'target'
    $null = [IO.Directory]::CreateDirectory((Join-Path $src 'scripts\orch'))
    Write-Bytes (Join-Path $src 'scripts\orch\icon.png') ([Convert]::FromBase64String($script:PngBaseB64))
    Write-Utf8 (Join-Path $src 'scripts\orch\crlf.ps1') "base crlf`nsecond`n"
    Write-Utf8 (Join-Path $src 'scripts\orch\lf.ps1') "base lf`nsecond`n"
    $null = Git $src 'init -q'
    $null = Git $src 'config user.email land@test'
    $null = Git $src 'config user.name land-test'
    $null = Git $src 'config core.autocrlf false'
    $null = Git $src 'config core.safecrlf false'
    $null = Git $src 'add -A'
    $null = Git $src 'commit -q -m base'
    $base = (Git $src 'rev-parse HEAD').Out.Trim()
    Write-Bytes (Join-Path $src 'scripts\orch\icon.png') ([Convert]::FromBase64String($script:PngHeadB64))
    Write-Utf8 (Join-Path $src 'scripts\orch\crlf.ps1') "head crlf`nsecond changed`n"
    Write-Utf8 (Join-Path $src 'scripts\orch\lf.ps1') "head lf`nsecond changed`n"
    $null = Git $src 'add -A'
    $null = Git $src 'commit -q -m head'
    $null = [IO.Directory]::CreateDirectory((Join-Path $tgt 'scripts\orch'))
    Write-Bytes (Join-Path $tgt 'scripts\orch\icon.png') ([Convert]::FromBase64String($script:PngBaseB64))
    [IO.File]::WriteAllText((Join-Path $tgt 'scripts\orch\crlf.ps1'), "base crlf`r`nsecond`r`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $tgt 'scripts\orch\lf.ps1'), "base lf`nsecond`n", (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]@{
        Dir = $dir; Source = $src; Target = $tgt; Base = $base; Backup = (Join-Path $dir 'backup')
        Before = (Get-Hashes $tgt)
    }
}
# A copy of the real tool (and its shared helper when present) whose marker functions are
# overridden in the copy. The real tool/helper are never modified.
function New-BrokenTool([string] $Name, [string] $Mode) {
    $dir = Join-Path (Join-Path $StateRoot 'tools') $Name
    $null = [IO.Directory]::CreateDirectory($dir)
    $toolCopy = Join-Path $dir 'Land-OrchToLive.ps1'
    [IO.File]::Copy($tool, $toolCopy, $true)
    $commonCopy = $null
    if ([IO.File]::Exists($common)) {
        $commonCopy = Join-Path $dir 'OrchLandCommon.ps1'
        [IO.File]::Copy($common, $commonCopy, $true)
    }
    $overrides = @()
    if ($Mode -eq 'force-text') {
        # Lose binary safety: every classification says "text", so PNGs are read/written as text.
        $overrides += 'function Test-OrchLandBinaryName { param([string] $Path) return $false }'
        $overrides += 'function Test-OrchLandBinaryBytes { param([byte[]] $Bytes) return $false }'
        $overrides += 'function Test-OrchLandBinary { param([string] $Rel, [byte[]] $Bytes) return $false }'
    } elseif ($Mode -eq 'corrupt-text' -or $Mode -eq 'corrupt-text-noverify') {
        # Text write adds bytes the verify should reject.
        $overrides += 'function Write-OrchLandText { param([string] $Path, [string] $Text) $d = [IO.Path]::GetDirectoryName($Path); if (-not [IO.Directory]::Exists($d)) { $null = [IO.Directory]::CreateDirectory($d) }; [IO.File]::WriteAllText($Path, ([string]$Text + ''CORRUPT''), (New-Object Text.UTF8Encoding($false))) }'
    } elseif ($Mode -eq 'corrupt-binary') {
        # Binary write adds one byte the byte-hash verify should reject.
        $overrides += 'function Write-OrchLandBytes { param([string] $Path, [byte[]] $Bytes) $d = [IO.Path]::GetDirectoryName($Path); if (-not [IO.Directory]::Exists($d)) { $null = [IO.Directory]::CreateDirectory($d) }; $all = New-Object byte[] ($Bytes.Length + 1); [Array]::Copy($Bytes, $all, $Bytes.Length); $all[$Bytes.Length] = 65; [IO.File]::WriteAllBytes($Path, $all) }'
    } else { throw "unknown broken-tool mode: $Mode" }
    if ($Mode -eq 'corrupt-text-noverify') {
        $overrides += 'function Test-OrchLandWritten { param($Path, $ExpectedBytes, $IsBinary, $ExpectedText) return $true }'
    }
    $block = ($overrides -join "`r`n")
    if ($null -ne $commonCopy) {
        [IO.File]::AppendAllText($commonCopy, "`r`n$block`r`n", (New-Object Text.UTF8Encoding($false)))
    } else {
        $text = [IO.File]::ReadAllText($toolCopy, [Text.Encoding]::UTF8)
        $anchor = '$ErrorActionPreference = ''Stop'''
        if ($text.IndexOf($anchor) -lt 0) { throw 'broken copy: no anchor to place overrides (shared helper missing)' }
        $text = $text.Replace($anchor, $anchor + "`r`n$block")
        [IO.File]::WriteAllText($toolCopy, $text, (New-Object Text.UTF8Encoding($false)))
    }
    return $toolCopy
}
function Test-PngSignature([byte[]] $Bytes) {
    if ($Bytes.Length -lt 8) { return $false }
    $sig = [byte[]](137, 80, 78, 71, 13, 10, 26, 10)
    for ($i = 0; $i -lt 8; $i++) { if ($Bytes[$i] -ne $sig[$i]) { return $false } }
    return $true
}

Write-Host 'setup: PNG and CRLF/LF text fixtures under test-state'
$basePng = [Convert]::FromBase64String($script:PngBaseB64)
$headPng = [Convert]::FromBase64String($script:PngHeadB64)
Check 'the PNG fixtures are real PNGs and differ from each other' ((Test-PngSignature $basePng) -and (Test-PngSignature $headPng) -and (Get-Sha $basePng) -ne (Get-Sha $headPng))

Write-Host 'a PNG lands byte-identical and the backup is the pre-apply target'
$f = New-Fixture 'binary'
$prePng = [IO.File]::ReadAllBytes((Join-Path $f.Target 'scripts\orch\icon.png'))
$r = Invoke-Land $f -Apply
$afterPng = [IO.File]::ReadAllBytes((Join-Path $f.Target 'scripts\orch\icon.png'))
Check 'exit 0' ($r.Exit -eq 0) "exit=$($r.Exit) $($r.Text)"
Check 'the landed PNG is byte-identical to the source blob' (($afterPng.Length -eq $headPng.Length) -and ((Get-Sha $afterPng) -eq (Get-Sha $headPng))) "landed=$($afterPng.Length) source=$($headPng.Length)"
Check 'the landed PNG is not the corrupt text-read byte stream' (($afterPng.Length -ne $prePng.Length) -or ((Get-Sha $afterPng) -ne (Get-Sha $prePng)))
$backupPng = Join-Path $f.Backup 'scripts\orch\icon.png'
$backupBytes = if ([IO.File]::Exists($backupPng)) { [IO.File]::ReadAllBytes($backupPng) } else { [byte[]]@() }
Check 'the PNG backup exists and is byte-identical to the pre-apply target' (([IO.File]::Exists($backupPng)) -and ($backupBytes.Length -eq $prePng.Length) -and ((Get-Sha $backupBytes) -eq (Get-Sha $prePng))) "backup=$($backupBytes.Length) pre=$($prePng.Length)"

Write-Host 'text keeps the target line-ending style'
$crlf = Get-Text (Join-Path $f.Target 'scripts\orch\crlf.ps1')
$lf = Get-Text (Join-Path $f.Target 'scripts\orch\lf.ps1')
Check 'the CRLF target keeps CRLF after apply' ($crlf.Contains("`r`n") -and -not ($crlf -replace "`r`n", '').Contains("`n") -and $crlf.Contains('head crlf')) $crlf
Check 'the LF target keeps LF after apply' ($lf.Contains("`n") -and -not $lf.Contains("`r") -and $lf.Contains('head lf')) $lf

Write-Host 'a corrupted write is caught by the post-apply verify (exit 4)'
$brokenText = New-BrokenTool 'corrupt-text' 'corrupt-text'
$f = New-Fixture 'corrupt-text'
$r = Invoke-Land $f -ToolPath $brokenText -Apply
Check 'a corrupt text write exits 4' ($r.Exit -eq 4) "exit=$($r.Exit) $($r.Text)"
Check 'the verify names the corrupted file' ($r.Text -match 'crlf\.ps1|lf\.ps1') $r.Text
$brokenPng = New-BrokenTool 'corrupt-binary' 'corrupt-binary'
$f = New-Fixture 'corrupt-binary'
$r = Invoke-Land $f -ToolPath $brokenPng -Apply
Check 'a corrupt binary write exits 4' ($r.Exit -eq 4) "exit=$($r.Exit) $($r.Text)"
Check 'the verify names the corrupted PNG' ($r.Text -match 'icon\.png') $r.Text
$brokenNoVerify = New-BrokenTool 'corrupt-text-noverify' 'corrupt-text-noverify'
$f = New-Fixture 'corrupt-text-noverify'
$r = Invoke-Land $f -ToolPath $brokenNoVerify -Apply
$corruptText = Get-Text (Join-Path $f.Target 'scripts\orch\crlf.ps1')
MustDetect 'with verification disabled the same corrupt write does NOT exit 4' ($r.Exit -ne 4) "exit=$($r.Exit) $($r.Text)"
MustDetect 'the disabled-verify copy really did write the corrupted bytes' ($corruptText.Contains('CORRUPT')) $corruptText

Write-Host 'must-detect: a copy that loses binary safety corrupts the PNG'
$brokenTextMode = New-BrokenTool 'force-text' 'force-text'
$f = New-Fixture 'force-text'
$r = Invoke-Land $f -ToolPath $brokenTextMode -Apply
$corruptPng = [IO.File]::ReadAllBytes((Join-Path $f.Target 'scripts\orch\icon.png'))
MustDetect 'the PNG is no longer byte-identical (different length or hash)' (($corruptPng.Length -ne $headPng.Length) -or ((Get-Sha $corruptPng) -ne (Get-Sha $headPng))) "landed=$($corruptPng.Length)/$(Get-Sha $corruptPng) source=$($headPng.Length)/$(Get-Sha $headPng)"

Write-Host ''
Write-Host "land-binary: $script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0