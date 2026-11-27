# Test-Ctx.ps1 - proves ctx captures two streams, retains raw bytes, refuses reparse
# points, never deletes, redacts the compact view, and never replays a command.
# Windows PowerShell 5.1 only. No network, no live store, lab-local temp trees only.
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('ctx-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = [IO.Path]::GetFullPath($StateRoot)
if (-not $StateRoot.StartsWith($labRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "refusing a test root outside the lab: $StateRoot"
}
$null = New-Item -ItemType Directory -Path $StateRoot -Force

$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}

function ConvertTo-CtxArg([string] $Value) {
    if ($null -eq $Value) { return '""' }
    if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }
    return $Value
}

function Invoke-CtxProcess {
    param([string] $FilePath, [string[]] $ArgList, [string] $WorkingDirectory)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = (@($ArgList | ForEach-Object { ConvertTo-CtxArg $_ }) -join ' ')
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $psi.StandardErrorEncoding = New-Object System.Text.UTF8Encoding($false)
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $p.WaitForExit()
    $out = [string]$outTask.Result
    $err = [string]$errTask.Result
    $code = [int]$p.ExitCode
    $p.Dispose()
    return [pscustomobject]@{ exit = $code; out = $out; err = $err }
}

$ctxDir = Join-Path $labRoot 'scripts\agents\ctx'
$runner = Join-Path $ctxDir 'Invoke-Ctx.ps1'
$shim = Join-Path $ctxDir 'ctx.cmd'
$promptHelper = Join-Path $ctxDir 'CtxPrompt.ps1'
$policy = Join-Path $labRoot 'scripts\agents\prompts\ctx.md'
function Invoke-Ctx([string[]] $ArgList, [string] $WorkingDirectory) {
    $full = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runner) + $ArgList
    return Invoke-CtxProcess -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgList $full -WorkingDirectory $WorkingDirectory
}
function Invoke-Fixture([string] $ScriptPath, [string] $WorkingDirectory) {
    return Invoke-CtxProcess -FilePath (Join-Path $PSHOME 'powershell.exe') `
        -ArgList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $ScriptPath) -WorkingDirectory $WorkingDirectory
}
function Get-CtxId([string] $Text) {
    $m = [regex]::Match($Text, 'full output: ctx show ([0-9]{8}-[0-9]{6}-[0-9a-f]{6})')
    if ($m.Success) { return $m.Groups[1].Value }
    return ''
}
function Get-CtxCommand([string] $ScriptPath) {
    return @('run', '--', 'powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $ScriptPath)
}
function Get-CtxLatestId([string] $Store) {
    if (-not (Test-Path -LiteralPath $Store)) { return '' }
    $latest = @(Get-ChildItem -LiteralPath $Store -Filter '*.out.txt' -File | Sort-Object LastWriteTime | Select-Object -Last 1)
    if ($latest.Count -eq 0) { return '' }
    return ($latest[0].BaseName -replace '\.out$', '')
}
function Get-CtxEffectiveId([string] $Id, [string] $Store) {
    if (-not [string]::IsNullOrEmpty($Id)) { return $Id }
    return (Get-CtxLatestId $Store)
}
function Write-Fixture([string] $Name, [string[]] $Lines) {
    $path = Join-Path $fix $Name
    [IO.File]::WriteAllText($path, (($Lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
    return $path
}
function Get-Sha([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return '' }
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

# -- fixtures ---------------------------------------------------------------
$fix = Join-Path $StateRoot 'fix'
$null = New-Item -ItemType Directory -Path $fix -Force

Write-Host "`n[install and static guards]"
Check 'Invoke-Ctx.ps1 exists' ([IO.File]::Exists($runner)) $runner
Check 'ctx.cmd exists' ([IO.File]::Exists($shim)) $shim
Check 'CtxPrompt.ps1 exists' ([IO.File]::Exists($promptHelper)) $promptHelper
Check 'prompts/ctx.md exists' ([IO.File]::Exists($policy)) $policy
$ctxSource = (Get-Content -LiteralPath $runner -Raw) + (Get-Content -LiteralPath (Join-Path $ctxDir 'CtxCore.ps1') -Raw) + (Get-Content -LiteralPath (Join-Path $ctxDir 'CtxView.ps1') -Raw)
Check 'ctx has no deletion path (no Remove-Item)' (-not ($ctxSource -match '(?i)\bRemove-Item\b')) ''
Check 'ctx has no full-file read API' (-not ($ctxSource -match '(?i)ReadAllText|ReadAllLines|ReadAllBytes|ReadToEnd')) ''
Check 'ctx has no kill/stop shortcut' (-not ($ctxSource -match '(?i)Stop-Process|\.Kill\(')) ''
Check 'ctx run copies both streams concurrently' ($ctxSource -match 'CopyToAsync' -and $ctxSource -match 'StandardError') ''
$runnerSource = Get-Content -LiteralPath $runner -Raw
$dotIndex = $runnerSource.IndexOf('. (Join-Path $PSScriptRoot ''CtxCore.ps1'')')
$encIndex = $runnerSource.IndexOf('New-CtxUtf8')
Check 'encoding init follows the helper dot-source' ($dotIndex -ge 0 -and $encIndex -gt $dotIndex) "dot=$dotIndex enc=$encIndex"

$failBody = New-Object System.Collections.Generic.List[string]
for ($i = 1; $i -le 40; $i++) { $failBody.Add("[Console]::Out.WriteLine('filler line $i')") }
$failBody.Add("[Console]::Out.WriteLine('FAIL alpha-case: expected 1 but got 2')")
$failBody.Add("[Console]::Out.WriteLine('another filler between failures')")
$failBody.Add("[Console]::Out.WriteLine('FAIL beta-case: missing fixture')")
$failBody.Add("[Console]::Error.WriteLine('Error: the alpha fixture was not found')")
for ($i = 41; $i -le 55; $i++) { $failBody.Add("[Console]::Out.WriteLine('filler line $i')") }
$failBody.Add('exit 1')
$failPath = Write-Fixture 'fail.ps1' $failBody

$shortPath = Write-Fixture 'short.ps1' @('[Console]::Out.Write("alpha`nbeta`ngamma`n")')
$shortNoNlPath = Write-Fixture 'short-nonl.ps1' @('[Console]::Out.Write("no-newline-at-end")')
$stderrOnlyPath = Write-Fixture 'stderr-only.ps1' @(
    "[Console]::Error.WriteLine('stderr-only-marker')",
    "[Console]::Error.WriteLine('Error: only stderr was written')",
    'exit 3'
)
$multibytePath = Write-Fixture 'multibyte.ps1' @(
    '$text = "caf" + [char]0x00E9 + " " + [char]0x4E16 + [char]0x754C + " " + [char]::ConvertFromUtf32(0x1F600)',
    '$bytes = [Text.Encoding]::UTF8.GetBytes($text)',
    '[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot "multibyte.expected"), $bytes)',
    '$stdout = [Console]::OpenStandardOutput(); $stdout.Write($bytes, 0, $bytes.Length); $stdout.Flush()'
)
$secretPath = Write-Fixture 'secret.ps1' @(
    '$lines = @("normal line", "Authorization: Bearer abcdefghijklmnopqrstuvwxyz012345", "AKIAABCDEFGHIJKLMNOP", "-----BEGIN PRIVATE KEY-----", "MIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7", "-----END PRIVATE KEY-----", "tail line")',
    '$text = ($lines -join "`n")',
    '[IO.File]::WriteAllText((Join-Path $PSScriptRoot "secret.expected"), $text, (New-Object Text.UTF8Encoding($false)))',
    '[Console]::Out.Write($text)'
)
$repeatPath = Write-Fixture 'no-repeat.ps1' @(
    '$p = Join-Path $PSScriptRoot "repeat-count.txt"',
    '$n = 0; if ([IO.File]::Exists($p)) { $n = [int]([IO.File]::ReadAllText($p)) }',
    '[IO.File]::WriteAllText($p, [string]($n + 1))',
    "[Console]::Out.WriteLine('sentinel-ran')"
)
$bigNeedleOut = 'NEEDLE-OUT-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$bigNeedleErr = 'NEEDLE-ERR-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$bigPath = Write-Fixture 'big-streams.ps1' @(
    '[Console]::Out.WriteLine("OUT-START")',
    '[Console]::Error.WriteLine("ERR-START")',
    'for ($i = 0; $i -lt 45000; $i++) { [Console]::Out.WriteLine("OUT-" + $i + "-" + ("o" * 50)); [Console]::Error.WriteLine("ERR-" + $i + "-" + ("e" * 50)) }',
    "[Console]::Out.WriteLine('$bigNeedleOut')",
    "[Console]::Error.WriteLine('$bigNeedleErr')",
    '[Console]::Out.WriteLine("OUT-END")',
    '[Console]::Error.WriteLine("ERR-END")'
)
$hugeNeedle = 'HUGE-JSON-NEEDLE-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$hugeLine = '$s = ''{"data":"'' + (''x'' * 3000000) + ''","needle":"' + $hugeNeedle + '"}'''
$hugeOneLinePath = Write-Fixture 'huge-one-line.ps1' @(
    $hugeLine,
    '$b = [Text.Encoding]::UTF8.GetBytes($s)',
    '[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot "huge-one-line.expected"), $b)',
    '$o = [Console]::OpenStandardOutput(); $o.Write($b, 0, $b.Length); $o.Flush()'
)
$hugeErrorPath = Write-Fixture 'huge-error-line.ps1' @(
    '$s = ''Error: '' + (''E'' * 3000000)',
    '$b = [Text.Encoding]::UTF8.GetBytes($s)',
    '[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot "huge-error-line.expected"), $b)',
    '$e = [Console]::OpenStandardError(); $e.Write($b, 0, $b.Length); $e.Flush()',
    'exit 7'
)
$suiteLines = New-Object System.Collections.Generic.List[string]
for ($i = 1; $i -le 50; $i++) { $suiteLines.Add("[Console]::Out.WriteLine('padding suite line $i')") }
$suiteLines.Add("[Console]::Out.WriteLine('FAIL suite-one: expected pass')")
$suiteLines.Add("[Console]::Out.WriteLine('FAIL suite-two: expected pass')")
$suiteLines.Add("[Console]::Out.WriteLine('fake-suite: 3 passed, 2 failed, 1 must-detect')")
$suiteLines.Add('exit 1')
$suitePath = Write-Fixture 'Test-FakeSuite.ps1' $suiteLines
$longLines = New-Object System.Collections.Generic.List[string]
for ($i = 1; $i -le 80; $i++) { $longLines.Add("[Console]::Out.WriteLine('generic long line $i')") }
$longPath = Write-Fixture 'long.ps1' $longLines
$needle = 'NEEDLE-MIDDLE-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$needleLines = New-Object System.Collections.Generic.List[string]
for ($i = 1; $i -le 80; $i++) {
    if ($i -eq 40) { $needleLines.Add("[Console]::Out.WriteLine('$needle')") }
    else { $needleLines.Add("[Console]::Out.WriteLine('needle padding line $i')") }
}
$needlePath = Write-Fixture 'needle.ps1' $needleLines

Write-Host "`n[MD1 failing command: exit code first, FAIL and stderr visible]"
$before = $script:failures
$r = Invoke-Ctx (Get-CtxCommand $failPath) $fix
$firstLine = @($r.out -split "`r?`n")[0]
MustDetect 'a non-zero exit is the first line of the view' ($r.exit -eq 1 -and $firstLine -eq 'exit code: 1') "exit=$($r.exit) first=<$firstLine>"
MustDetect 'every FAIL line survives the compact view' ($r.out.Contains('FAIL alpha-case: expected 1 but got 2') -and $r.out.Contains('FAIL beta-case: missing fixture')) $r.out
MustDetect 'the stderr error line survives the compact view' ($r.out.Contains('Error: the alpha fixture was not found')) $r.out
$idFail = Get-CtxId $r.out
MustDetect 'the failing run prints the show hint' (-not [string]::IsNullOrEmpty($idFail)) $r.out
$failOut = Join-Path (Join-Path $fix '.ctx') ($idFail + '.out.txt')
$failErr = Join-Path (Join-Path $fix '.ctx') ($idFail + '.err.txt')
Check 'stdout and stderr are retained in separate files' (([IO.File]::Exists($failOut)) -and ([IO.File]::Exists($failErr))) "$failOut $failErr"
Check 'stderr is not duplicated into the stdout record' (([IO.File]::ReadAllText($failOut)) -notmatch 'alpha fixture was not found') ''
Check 'the stderr record keeps the error text' ((([IO.File]::ReadAllText($failErr))) -match 'alpha fixture was not found') ''
Write-Host "`n[MD2 short output passes through byte-identical]"
$direct = Invoke-Fixture $shortPath $fix
$r = Invoke-Ctx (Get-CtxCommand $shortPath) $fix
$same = ([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($direct.out)) -ceq [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($r.out)))
MustDetect 'under -Max succeeds with identical bytes' ($r.exit -eq 0 -and $same) ("direct=<$($direct.out)> ctx=<$($r.out)>")
$direct2 = Invoke-Fixture $shortNoNlPath $fix
$r2 = Invoke-Ctx (Get-CtxCommand $shortNoNlPath) $fix
$same2 = ([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($direct2.out)) -ceq [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($r2.out)))
MustDetect 'a missing trailing newline is preserved exactly' ($r2.exit -eq 0 -and $same2) ("direct=<$($direct2.out)> ctx=<$($r2.out)>")
$explicitMax = Invoke-Ctx @('run', '-Max', '100', '--', 'powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $shortPath) $fix
Check '-Max above the line count still passes through' ($explicitMax.exit -eq 0 -and $explicitMax.out -ceq $direct.out) $explicitMax.out
Write-Host "`n[MD3 show -Grep reaches a line the view hid]"
$r = Invoke-Ctx (Get-CtxCommand $needlePath) $fix
$idNeedle = Get-CtxId $r.out
$viewHid = -not $r.out.Contains($needle)
$show = Invoke-Ctx @('show', $idNeedle, '-Grep', $needle) $fix
MustDetect 'the compact view hid the middle needle' ($viewHid -and -not [string]::IsNullOrEmpty($idNeedle)) $r.out
MustDetect 'ctx show -Grep finds a line only the full file has' ($show.exit -eq 0 -and $show.out.Contains($needle)) ("exit=$($show.exit) out=<$($show.out)>")
$range = Invoke-Ctx @('show', $idNeedle, '-Lines', '40-40') $fix
Check 'ctx show -Lines a-b returns that line' ($range.exit -eq 0 -and $range.out.Trim() -ceq $needle) $range.out
Write-Host "`n[MD4 .ctx lands in the cwd]"
$loc = Join-Path $StateRoot 'loc'
$null = New-Item -ItemType Directory -Path $loc -Force
$labCtxBefore = Test-Path -LiteralPath (Join-Path $labRoot '.ctx')
$r = Invoke-Ctx (Get-CtxCommand $shortPath) $loc
$idLoc = Get-CtxId $r.out
$idLoc = Get-CtxEffectiveId $idLoc (Join-Path $loc '.ctx')
$locStore = Join-Path (Join-Path $loc '.ctx') ($idLoc + '.out.txt')
$locMeta = Join-Path (Join-Path $loc '.ctx') ($idLoc + '.meta.json')
$parentCtx = Test-Path -LiteralPath (Join-Path $StateRoot '.ctx')
$labCtxAfter = Test-Path -LiteralPath (Join-Path $labRoot '.ctx')
MustDetect 'the full stdout is in <cwd>\.ctx\<id>.out.txt' ([IO.File]::Exists($locStore)) $locStore
MustDetect 'a sidecar keeps the command and size' ([IO.File]::Exists($locMeta)) $locMeta
MustDetect 'no .ctx appears in the parent or the lab root' ((-not $parentCtx) -and ($labCtxAfter -eq $labCtxBefore)) "parent=$parentCtx labBefore=$labCtxBefore labAfter=$labCtxAfter"
Check 'the stored short text is the command output' (([IO.File]::ReadAllText($locStore)) -ceq $direct.out) ''
$list = Invoke-Ctx @('list') $loc
Check 'ctx list names the id and the command' ($list.exit -eq 0 -and $list.out.Contains($idLoc) -and $list.out -match 'short\.ps1') $list.out
Write-Host "`n[MD5 5 MB over two simultaneous streams is stored and viewed]"
$r = Invoke-Ctx (@('run', '-Max', '40', '--', 'powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bigPath)) $fix
$idBig = Get-CtxId $r.out
$bigOut = Join-Path (Join-Path $fix '.ctx') ($idBig + '.out.txt')
$bigErr = Join-Path (Join-Path $fix '.ctx') ($idBig + '.err.txt')
$bigBytes = 0
if ([IO.File]::Exists($bigOut)) { $bigBytes += (Get-Item -LiteralPath $bigOut).Length }
if ([IO.File]::Exists($bigErr)) { $bigBytes += (Get-Item -LiteralPath $bigErr).Length }
$viewLines = @($r.out -split "`r?`n").Count
MustDetect 'both large streams are fully on disk (>=5 MB)' ($bigBytes -ge 5000000) "bytes=$bigBytes id=$idBig"
MustDetect 'the view of two large streams stays compact' ($viewLines -le 100) "viewLines=$viewLines"
MustDetect 'the view keeps stdout and stderr first/last lines' ($r.out.Contains('OUT-START') -and $r.out.Contains('OUT-END') -and $r.out.Contains('ERR-START') -and $r.out.Contains('ERR-END')) $r.out
MustDetect 'the runner has no full-file read API (streams the store)' (-not ($ctxSource -match '(?i)ReadAllText|ReadAllLines|ReadAllBytes|ReadToEnd')) ''
$bigShowOut = Invoke-Ctx @('show', $idBig, '-Grep', $bigNeedleOut) $fix
$bigShowErr = Invoke-Ctx @('show', $idBig, '-Grep', $bigNeedleErr) $fix
MustDetect 'both 5 MB middle lines are reachable with show -Grep' ($bigShowOut.exit -eq 0 -and $bigShowOut.out.Contains($bigNeedleOut) -and $bigShowErr.exit -eq 0 -and $bigShowErr.out.Contains($bigNeedleErr)) ''
Write-Host "`n[bounded display: huge one-line JSON and huge single error line]"
$r = Invoke-Ctx (Get-CtxCommand $hugeOneLinePath) $fix
$idHuge = Get-CtxId $r.out
$hugeViewBytes = [Text.Encoding]::UTF8.GetByteCount($r.out)
$hugeRaw = Join-Path (Join-Path $fix '.ctx') ($idHuge + '.out.txt')
$hugeExpected = Join-Path $fix 'huge-one-line.expected'
MustDetect 'a huge one-line success is not raw-passthrough' (-not [string]::IsNullOrEmpty($idHuge) -and $r.out -match 'line clipped|display line\(s\) omitted') $r.out
MustDetect 'the huge one-line view is under the 8192-byte outer cap' ($hugeViewBytes -le 8192) "viewBytes=$hugeViewBytes"
MustDetect 'the huge one-line view keeps an explicit retrieval hint' ($r.out.Contains('ctx show') -and $r.out.Contains('full text in retained record')) ''
Check 'the huge one-line raw stdout hash is unchanged' ((Get-Sha $hugeRaw) -eq (Get-Sha $hugeExpected) -and (Get-Sha $hugeRaw) -ne '') ("stored=$(Get-Sha $hugeRaw) expected=$(Get-Sha $hugeExpected)")
$showHuge = Invoke-Ctx @('show', $idHuge, '-Lines', '1-1') $fix
$showHugeBytes = [Text.Encoding]::UTF8.GetByteCount($showHuge.out)
Check 'show -Lines clips a huge line with an explicit marker and stays bounded' ($showHuge.exit -eq 0 -and $showHugeBytes -le 8192 -and $showHuge.out -match 'line clipped') "bytes=$showHugeBytes"
$grepHuge = Invoke-Ctx @('show', $idHuge, '-Grep', $hugeNeedle) $fix
$grepHugeBytes = [Text.Encoding]::UTF8.GetByteCount($grepHuge.out)
Check 'show -Grep on a huge line stays bounded and reports the match' ($grepHuge.exit -eq 0 -and $grepHugeBytes -le 8192 -and $grepHuge.out -match 'line clipped') "exit=$($grepHuge.exit) bytes=$grepHugeBytes"
$r = Invoke-Ctx (Get-CtxCommand $hugeErrorPath) $fix
$idHugeErr = Get-CtxId $r.out
$hugeErrViewBytes = [Text.Encoding]::UTF8.GetByteCount($r.out)
$hugeErrRaw = Join-Path (Join-Path $fix '.ctx') ($idHugeErr + '.err.txt')
$hugeErrExpected = Join-Path $fix 'huge-error-line.expected'
$hugeErrFirst = @($r.out -split "`r?`n")[0]
MustDetect 'a huge single error line keeps exit 7 and the error count' ($r.exit -eq 7 -and $hugeErrFirst -eq 'exit code: 7' -and $r.out -match 'signals: 1') $r.out
MustDetect 'the huge single error line view is bounded and explicit' ($hugeErrViewBytes -le 8192 -and $r.out -match 'line clipped' -and $r.out.Contains('ctx show')) "viewBytes=$hugeErrViewBytes"
Check 'the huge error raw stderr hash is unchanged' ((Get-Sha $hugeErrRaw) -eq (Get-Sha $hugeErrExpected) -and (Get-Sha $hugeErrRaw) -ne '') ("stored=$(Get-Sha $hugeErrRaw) expected=$(Get-Sha $hugeErrExpected)")

Write-Host "`n[stderr-only, nonzero, multibyte and no final newline]"
$r = Invoke-Ctx (Get-CtxCommand $stderrOnlyPath) $fix
$idErr = Get-CtxId $r.out
$errOnlyOut = Join-Path (Join-Path $fix '.ctx') ($idErr + '.out.txt')
$errOnlyErr = Join-Path (Join-Path $fix '.ctx') ($idErr + '.err.txt')
Check 'stderr-only command keeps exit 3 and shows the marker' ($r.exit -eq 3 -and $r.out.Contains('stderr-only-marker') -and $r.out.Contains('Error: only stderr was written')) $r.out
Check 'stderr-only command wrote zero stdout bytes' (([IO.File]::Exists($errOnlyOut)) -and ((Get-Item -LiteralPath $errOnlyOut).Length -eq 0)) ''
Check 'stderr-only command wrote its stderr record' (([IO.File]::Exists($errOnlyErr)) -and ((Get-Item -LiteralPath $errOnlyErr).Length -gt 0)) ''
$showErr = Invoke-Ctx @('show', $idErr, '-Grep', 'stderr-only-marker') $fix
Check 'show -Grep reaches a stderr-only line' ($showErr.exit -eq 0 -and $showErr.out.Contains('stderr-only-marker')) $showErr.out
$r = Invoke-Ctx (Get-CtxCommand $multibytePath) $fix
$idMb = Get-CtxId $r.out
$idMb = Get-CtxEffectiveId $idMb (Join-Path $fix '.ctx')
$mbOut = Join-Path (Join-Path $fix '.ctx') ($idMb + '.out.txt')
$mbExpected = Join-Path $fix 'multibyte.expected'
Check 'multibyte output is retained byte-for-byte' ((Get-Sha $mbOut) -eq (Get-Sha $mbExpected) -and (Get-Sha $mbOut) -ne '') ("stored=$(Get-Sha $mbOut) expected=$(Get-Sha $mbExpected)")

Write-Host "`n[secret compact redaction, raw private bytes unchanged]"
$r = Invoke-Ctx (Get-CtxCommand $secretPath) $fix
$idSecret = Get-CtxId $r.out
$secretOut = Join-Path (Join-Path $fix '.ctx') ($idSecret + '.out.txt')
$secretExpected = Join-Path $fix 'secret.expected'
Check 'the compact view redacts Bearer, AWS and private-key patterns' ($r.out.Contains('[REDACTED') -and -not $r.out.Contains('abcdefghijklmnopqrstuvwxyz012345') -and -not $r.out.Contains('AKIAABCDEFGHIJKLMNOP') -and -not $r.out.Contains('MIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7')) $r.out
Check 'the raw stdout record keeps the private bytes unchanged' ((Get-Sha $secretOut) -eq (Get-Sha $secretExpected) -and (Get-Sha $secretOut) -ne '') ("stored=$(Get-Sha $secretOut) expected=$(Get-Sha $secretExpected)")
$showSecret = Invoke-Ctx @('show', $idSecret) $fix
Check 'show also redacts known patterns' (-not $showSecret.out.Contains('abcdefghijklmnopqrstuvwxyz012345') -and -not $showSecret.out.Contains('AKIAABCDEFGHIJKLMNOP')) $showSecret.out
$secretMetaId = '20200101-000000-beef01'
$secretMeta = '{"id":"' + $secretMetaId + '","command":"tool --token Bearer abcdefghijklmnopqrstuvwxyz012345","exitCode":0,"startedUtc":"2020-01-01T00:00:00Z","stdoutBytes":0,"stderrBytes":0,"stdoutLines":0,"stderrLines":0,"cwd":"x"}'
[IO.File]::WriteAllText((Join-Path (Join-Path $fix '.ctx') ($secretMetaId + '.meta.json')), $secretMeta, (New-Object System.Text.UTF8Encoding($false)))
$listSecret = Invoke-Ctx @('list') $fix
Check 'list sanitizes a credential in the displayed command' (-not $listSecret.out.Contains('abcdefghijklmnopqrstuvwxyz012345')) $listSecret.out

Write-Host "`n[filters, view kinds and original checks]"
$r = Invoke-Ctx (Get-CtxCommand $suitePath) $fix
$sf = $r.out
MustDetect 'a test-suite view keeps the summary and each FAIL line' ($r.exit -eq 1 -and $sf.Contains('fake-suite: 3 passed, 2 failed, 1 must-detect') -and $sf.Contains('FAIL suite-one: expected pass') -and $sf.Contains('FAIL suite-two: expected pass')) $sf
Check 'a test-suite view drops filler lines' (-not $sf.Contains('padding suite line 1')) $sf
$listing = Join-Path $StateRoot 'listing'
$listingItems = Join-Path $listing 'items'
$null = New-Item -ItemType Directory -Path $listingItems -Force
for ($i = 1; $i -le 40; $i++) { $null = New-Item -ItemType File -Path (Join-Path $listingItems ('item-{0:D2}.txt' -f $i)) -Force }
$r = Invoke-Ctx @('run', '--', 'Get-ChildItem', '-Name', '-Path', $listingItems) $listing
MustDetect 'a directory listing shows a count plus the first entries' ($r.exit -eq 0 -and $r.out -match '40 entries' -and $r.out.Contains('item-01.txt')) $r.out
Check 'a directory listing does not print all 40 names' (-not $r.out.Contains('item-40.txt')) $r.out
$r = Invoke-Ctx (Get-CtxCommand $longPath) $fix
Check 'a generic long view shows first 15 and last 15' ($r.out.Contains('--- first 15 ---') -and $r.out.Contains('--- last 15 ---') -and $r.out.Contains('generic long line 1') -and $r.out.Contains('generic long line 80')) $r.out
Check 'the hint names show -Lines and -Grep' ($r.out.Contains('ctx show') -and $r.out.Contains('-Lines a-b') -and $r.out.Contains('-Grep pattern')) $r.out
. $runner
Check 'git status is recognized' ((Get-CtxViewKind 'git -C X status') -eq 'git-status') ''
Check 'git diff --stat is recognized' ((Get-CtxViewKind 'git diff --stat') -eq 'git-diffstat') ''
Check 'git log is recognized' ((Get-CtxViewKind 'git log --oneline -5') -eq 'git-log') ''
Check 'an unknown command is generic' ((Get-CtxViewKind 'npm run build') -eq 'generic') ''
$fake = Join-Path $StateRoot 'fake-git-status.txt'
$fakeLines = @('On branch merge', 'Changes not staged:') + @(1..60 | ForEach-Object { "`tmodified:   file-$_.ps1" })
[IO.File]::WriteAllLines($fake, $fakeLines, (New-Object System.Text.UTF8Encoding($false)))
$v = Get-CtxView -StdoutPath $fake -StderrPath '' -Id '20200101-000000-abcdef' -Command 'git status' -ExitCode 0 -Max 40
Check 'the git status view is compact and keeps the header' ($v.Mode -eq 'view' -and $v.Text -match '--- git status' -and $v.Text -match 'On branch merge') $v.Text

Write-Host "`n[prune is preview-only and never deletes]"
$ctxPath = Join-Path $loc '.ctx'
$oldId = '20200101-000000-abcdef'
[IO.File]::WriteAllText((Join-Path $ctxPath ($oldId + '.out.txt')), 'old text', (New-Object System.Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $ctxPath ($oldId + '.err.txt')), '', (New-Object System.Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $ctxPath ($oldId + '.meta.json')), '{"id":"' + $oldId + '","command":"old","exitCode":0,"startedUtc":"2020-01-01T00:00:00Z","stdoutBytes":8,"stderrBytes":0,"stdoutLines":1,"stderrLines":0,"cwd":"x"}', (New-Object System.Text.UTF8Encoding($false)))
$stamp = (Get-Date).AddDays(-30)
foreach ($n in @(($oldId + '.out.txt'), ($oldId + '.err.txt'), ($oldId + '.meta.json'))) {
    [IO.File]::SetLastWriteTime((Join-Path $ctxPath $n), $stamp)
}
$keep = Join-Path $ctxPath 'keep.txt'
[IO.File]::WriteAllText($keep, 'not ours', (New-Object System.Text.UTF8Encoding($false)))
$prune = Invoke-Ctx @('prune', '-Days', '7') $loc
MustDetect 'prune previews but leaves old own files untouched' ($prune.exit -eq 0 -and $prune.out -match 'preview' -and [IO.File]::Exists((Join-Path $ctxPath ($oldId + '.out.txt'))) -and [IO.File]::Exists((Join-Path $ctxPath ($oldId + '.err.txt'))) -and [IO.File]::Exists((Join-Path $ctxPath ($oldId + '.meta.json')))) $prune.out
Check 'prune leaves a file it did not write' (Test-Path -LiteralPath $keep) $prune.out
$apply = Invoke-Ctx @('prune', '-Apply') $loc
Check 'prune has no apply/confirm path (exit 2, no delete)' ($apply.exit -eq 2 -and [IO.File]::Exists((Join-Path $ctxPath ($oldId + '.out.txt')))) $apply.out

Write-Host "`n[reparse/junction containment]"
$jc = Join-Path $StateRoot 'junction-case'
$target = Join-Path $jc 'target'
$link = Join-Path $jc 'link'
$normal = Join-Path $jc 'normal'
$null = New-Item -ItemType Directory -Path $target -Force
$null = New-Item -ItemType Directory -Path $normal -Force
$mk = cmd /c mklink /J "$link" "$target" 2>&1
Check 'junction fixture was created' ($LASTEXITCODE -eq 0) "$mk"
if ($LASTEXITCODE -eq 0) {
    $pre = @(Get-ChildItem -LiteralPath $target -Force -ErrorAction SilentlyContinue).Count
    $r = Invoke-Ctx @('run', '--', 'powershell', '-NoProfile', '-Command', 'Write-Output hi') $link
    $post = @(Get-ChildItem -LiteralPath $target -Force -ErrorAction SilentlyContinue).Count
    MustDetect 'run refuses a cwd that is a junction' ($r.exit -eq 2 -and $r.err -match 'reparse') ("exit=$($r.exit) err=<$($r.err)>")
    Check 'run wrote nothing through the junction' ($pre -eq $post) "pre=$pre post=$post"
}
$ctxLink = Join-Path $normal '.ctx'
$mk2 = cmd /c mklink /J "$ctxLink" "$target" 2>&1
Check 'store junction fixture was created' ($LASTEXITCODE -eq 0) "$mk2"
if ($LASTEXITCODE -eq 0) {
    $r = Invoke-Ctx @('run', '--', 'powershell', '-NoProfile', '-Command', 'Write-Output hi') $normal
    $l = Invoke-Ctx @('list') $normal
    $s = Invoke-Ctx @('show', '20200101-000000-abcdef') $normal
    MustDetect 'run/list/show refuse a .ctx store that is a junction' ($r.exit -eq 2 -and $l.exit -eq 2 -and $s.exit -eq 2 -and $r.err -match 'reparse' -and $l.err -match 'reparse' -and $s.err -match 'reparse') "run=$($r.exit) list=$($l.exit) show=$($s.exit)"
    Check 'no .ctx was created through the store junction' (-not (Test-Path -LiteralPath (Join-Path $target '20200101-000000-abcdef.out.txt'))) ''
}

Write-Host "`n[no-repeat command sentinel]"
$repeatCount = Join-Path $fix 'repeat-count.txt'
$r = Invoke-Ctx (Get-CtxCommand $repeatPath) $fix
$idRepeat = Get-CtxId $r.out
$idRepeat = Get-CtxEffectiveId $idRepeat (Join-Path $fix '.ctx')
$null = Invoke-Ctx @('show', $idRepeat) $fix
$null = Invoke-Ctx @('show', $idRepeat, '-Grep', 'sentinel-ran') $fix
$null = Invoke-Ctx @('list') $fix
$null = Invoke-Ctx @('prune', '-Days', '7') $fix
$count = 0
if ([IO.File]::Exists($repeatCount)) { $count = [int]([IO.File]::ReadAllText($repeatCount)) }
MustDetect 'show/list/prune never re-execute the recorded command' ($count -eq 1) "count=$count"
. $runner
$repeatStored = Join-Path (Join-Path $fix '.ctx') ($idRepeat + '.out.txt')
$null = Get-CtxView -StdoutPath $repeatStored -StderrPath '' -Id $idRepeat -Command 'no-repeat' -ExitCode 0 -Max 40
$count2 = 0
if ([IO.File]::Exists($repeatCount)) { $count2 = [int]([IO.File]::ReadAllText($repeatCount)) }
Check 'the view builder never re-executes the recorded command' ($count2 -eq 1) "count=$count2"

Write-Host "`n[prompt helper: exact prefix, marker, idempotence, no append on bad policy]"
. $promptHelper
$agentsRoot = Join-Path $labRoot 'scripts\agents'
$original = "TASK LINE 1`r`n  keep trailing spaces  `r`n"
$pathBefore = $env:PATH
$guided = Add-CtxPromptGuidance -Text $original -AgentsRoot $agentsRoot
MustDetect 'the original TaskText prefix (including whitespace) stays byte-exact' ($guided.Length -gt $original.Length -and $guided.Substring(0, $original.Length) -ceq $original) ''
Check 'the guidance block carries the begin/end marker contract' ($guided.Contains('<!-- ctx-guidance:v1:begin -->') -and $guided.Contains('<!-- ctx-guidance:v1:end -->')) ''
Check 'the guidance block keeps AGENTS/user gates and grants no permissions' ($guided -match 'grants no permissions' -and $guided -match 'AGENTS\.md') ''
Check 'the guidance block does not force coding/testing on analysis' ($guided -match 'analysis task') ''
$ctxCmdPath = Join-Path $agentsRoot 'ctx\ctx.cmd'
Check 'guidance embeds the absolute ctx.cmd path (no PATH install)' ($guided.Contains($ctxCmdPath) -and $guided -match 'no PATH install needed') $ctxCmdPath
$guidedOverhead = [Text.Encoding]::UTF8.GetByteCount($guided) - [Text.Encoding]::UTF8.GetByteCount($original)
Check 'prompt overhead includes the absolute path bytes' ($guidedOverhead -gt [Text.Encoding]::UTF8.GetByteCount($ctxCmdPath)) "overhead=$guidedOverhead path=$ctxCmdPath"
$guided2 = Add-CtxPromptGuidance -Text $guided -AgentsRoot $agentsRoot
MustDetect 'prompt guidance is idempotent' ($guided2 -ceq $guided) ''
$missingRoot = Join-Path $StateRoot 'missing-agents'
$missing = Add-CtxPromptGuidance -Text $original -AgentsRoot $missingRoot
MustDetect 'a missing policy appends nothing' ($missing -ceq $original) ''
$badRoot = Join-Path $StateRoot 'bad-agents'
$null = New-Item -ItemType Directory -Path (Join-Path $badRoot 'prompts') -Force
[IO.File]::WriteAllText((Join-Path $badRoot 'prompts\ctx.md'), ('x' * 9000), (New-Object System.Text.UTF8Encoding($false)))
$bad = Add-CtxPromptGuidance -Text $original -AgentsRoot $badRoot
Check 'an oversized policy appends nothing' ($bad -ceq $original) ''
[IO.File]::WriteAllText((Join-Path $badRoot 'prompts\ctx.md'), '', (New-Object System.Text.UTF8Encoding($false)))
$empty = Add-CtxPromptGuidance -Text $original -AgentsRoot $badRoot
Check 'an empty policy appends nothing' ($empty -ceq $original) ''
Check 'prompt assembly did not mutate PATH or the cwd store' (($env:PATH -ceq $pathBefore) -and -not (Test-Path -LiteralPath (Join-Path $StateRoot '.ctx'))) ''
$promptSource = Get-Content -LiteralPath $promptHelper -Raw
Check 'prompt helper has no executable call/store/PATH mutation' (-not ($promptSource -match '(?i)Invoke-Expression|Start-Process|Set-Content|Out-File|Remove-Item|New-Item|\$env:PATH')) ''

Write-Host "`n[negative controls]"
$noCmd = Invoke-Ctx @('run') $fix
Check 'run without a command exits 2' ($noCmd.exit -eq 2) $noCmd.out
$badMax = Invoke-Ctx @('run', '-Max', '0', '--', 'powershell', '-NoProfile', '-Command', 'Write-Output hi') $fix
Check 'run -Max 0 exits 2' ($badMax.exit -eq 2) $badMax.out
$badId = Invoke-Ctx @('show', '..\..\etc') $fix
Check 'show refuses a path-shaped id' ($badId.exit -eq 2) $badId.out
$badLines = Invoke-Ctx @('show', $idNeedle, '-Lines', '9-2') $fix
Check 'show refuses a reversed -Lines range' ($badLines.exit -eq 2) $badLines.out
$badGrep = Invoke-Ctx @('show', $idNeedle, '-Grep', '[') $fix
Check 'show refuses an invalid -Grep pattern' ($badGrep.exit -eq 2) $badGrep.out
$badPrune = Invoke-Ctx @('prune', '-Days', '-1') $fix
Check 'prune refuses a negative -Days' ($badPrune.exit -eq 2) $badPrune.out
$missingShow = Invoke-Ctx @('show', 'nope') $fix
Check 'show of an unknown id exits 2' ($missingShow.exit -eq 2) "exit=$($missingShow.exit)"
$noStore = Join-Path $StateRoot 'no-store'
$null = New-Item -ItemType Directory -Path $noStore -Force
$listEmpty = Invoke-Ctx @('list') $noStore
Check 'list without a store exits 0' ($listEmpty.exit -eq 0 -and $listEmpty.out -match 'no ctx files') $listEmpty.out
$showNoStore = Invoke-Ctx @('show', '20200101-000000-abcdef') $noStore
Check 'show without a store exits 2' ($showNoStore.exit -eq 2) $showNoStore.out
. (Join-Path $PSScriptRoot 'Test-CtxRedactionBoundary.ps1')
Check 'secret scrub leaves ordinary text unchanged' ((Get-CtxSafeText 'ordinary text') -ceq 'ordinary text') ''
Check 'secret scrub leaves a short non-token unchanged' ((Get-CtxSafeText 'Bearer short') -ceq 'Bearer short') ''

Write-Host "`n[shim]"
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $shim
$psi.Arguments = 'run -- powershell -NoProfile -ExecutionPolicy Bypass -File "' + $shortPath + '"'
$psi.WorkingDirectory = $loc
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)
$psi.StandardErrorEncoding = New-Object System.Text.UTF8Encoding($false)
$sp = New-Object System.Diagnostics.Process
$sp.StartInfo = $psi
$null = $sp.Start()
$spOut = $sp.StandardOutput.ReadToEnd()
$spErr = $sp.StandardError.ReadToEnd()
$sp.WaitForExit()
Check 'ctx.cmd shim runs a short command byte-identically' ($sp.HasExited -and $sp.ExitCode -eq 0 -and $spOut -ceq $direct.out) ("exit=$($sp.ExitCode) out=<$spOut> err=<$spErr>")
$sp.Dispose()
Write-Host ''
Write-Host "ctx: $script:passes passed, $script:failures failed, $script:mustDetects must-detects. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
