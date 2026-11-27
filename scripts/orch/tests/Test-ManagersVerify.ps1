# Test-ManagersVerify.ps1 - tests 6-7: every verifier gate, then reviewer pass/fail/needs-user.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
function Get-VerifyResult([pscustomobject] $Case, [string[]] $Paths, [string] $Id = 'job-0001') {
    $run = Set-ReviewJob $Case.State $Case.Lab '' $Paths $Id
    $cli = Invoke-Orch $Case.State @('review', 'verify', '-Job', $Id)
    return [pscustomobject]@{ Cli = $cli; Verify = (Get-Verify $run); Run = $run }
}

function Test-ManagerVerifier {
    $stale = New-Case 'verify-stale'
    $line = "one`ntwo`nthree`n"
    Write-Text (Join-Path $stale.Source 'src\a.txt') ($line + "FRESH`n")
    $null = Invoke-Git $stale.Source @('add', '-A')
    $null = Invoke-Git $stale.Source @('commit', '-q', '-m', 'upstream fresh')
    Write-Text (Join-Path $stale.Lab 'src\a.txt') ($line + "FRESH`n")
    $null = Invoke-Git $stale.Lab @('add', '-A')
    $null = Invoke-Git $stale.Lab @('commit', '-q', '-m', 'lab fresh')
    Write-Text (Join-Path $stale.Lab 'src\a.txt') $line
    $r = Get-VerifyResult $stale @('src/a.txt')
    $check = Get-Check $r.Verify 'stale-mirror'
    MustDetect 'stale-mirror revert is detected' ($null -ne $check -and -not [bool]$check.ok -and [string]$check.detail -match 'stale-mirror')
    Check 'a stale-mirror revert makes verify.json unclean' ($null -ne $r.Verify -and -not [bool]$r.Verify.clean) "exit=$($r.Cli.exit) $($r.Cli.err)"

    $guid31 = New-Case 'verify-guid31'
    Write-Text (Join-Path $guid31.Lab 'src\bad.meta') "fileFormatVersion: 2`nguid: 0123456789abcdef0123456789abcde`n"
    $r = Get-VerifyResult $guid31 @('src/bad.meta')
    $check = Get-Check $r.Verify 'meta-guids'
    MustDetect 'a fake 31-character GUID is detected' ($null -ne $check -and -not [bool]$check.ok -and [string]$check.detail -match 'not 32 hex')
    Check 'the 31-character .meta GUID fails the verifier' ($null -ne $r.Verify -and -not [bool]$r.Verify.clean)

    $dup = New-Case 'verify-duplicate'
    $same = '0123456789abcdef0123456789abcdef'
    Write-Text (Join-Path $dup.Lab 'src\a.meta') "fileFormatVersion: 2`nguid: $same`n"
    Write-Text (Join-Path $dup.Lab 'src\b.meta') "fileFormatVersion: 2`nguid: $same`n"
    $r = Get-VerifyResult $dup @('src/a.meta', 'src/b.meta')
    $check = Get-Check $r.Verify 'meta-guids'
    MustDetect 'a duplicate GUID across changed .meta files is detected' ($null -ne $check -and -not [bool]$check.ok -and [string]$check.detail -match 'duplicate')
    Check 'duplicate .meta GUIDs fail the verifier' ($null -ne $r.Verify -and -not [bool]$r.Verify.clean)

    $own = New-Case 'verify-ownership'
    Write-Text (Join-Path $own.Lab 'other\new.txt') "not owned`n"
    $r = Get-VerifyResult $own @('other/new.txt')
    $check = Get-Check $r.Verify 'ownership'
    MustDetect 'an out-of-ownership path is detected' ($null -ne $check -and -not [bool]$check.ok -and [string]$check.detail -match 'not owned')
    Check 'an out-of-ownership change fails the verifier' ($null -ne $r.Verify -and -not [bool]$r.Verify.clean)

    $big = New-Case 'verify-oversize'
    $lines = @()
    for ($i = 1; $i -le 501; $i++) { $lines += ('line ' + $i) }
    Write-Text (Join-Path $big.Lab 'src\big.txt') (($lines -join "`n") + "`n")
    $r = Get-VerifyResult $big @('src/big.txt')
    $check = Get-Check $r.Verify 'files-under-500-lines'
    MustDetect 'an oversize file is detected' ($null -ne $check -and -not [bool]$check.ok -and [string]$check.detail -match '501 lines')
    Check 'a file over 500 lines fails the verifier' ($null -ne $r.Verify -and -not [bool]$r.Verify.clean)

    $bad = New-Case 'verify-forbidden'
    Write-Text (Join-Path $bad.Lab 'src\bad.ps1') "Remove-Item C:\Windows\Temp\x -Force`n"
    $r = Get-VerifyResult $bad @('src/bad.ps1')
    $check = Get-Check $r.Verify 'forbidden-shell-words'
    MustDetect 'a forbidden shell word is detected' ($null -ne $check -and -not [bool]$check.ok -and [string]$check.detail -match 'Remove-Item')
    Check 'a forbidden shell word fails the verifier' ($null -ne $r.Verify -and -not [bool]$r.Verify.clean)

    $clean = New-Case 'verify-clean'
    Write-Text (Join-Path $clean.Lab 'src\a.txt') "one`ntwo`nthree`nclean change`n"
    $suiteDir = Join-Path $clean.Lab 'suites'
    $null = New-Item -ItemType Directory -Path $suiteDir -Force
    Write-Text (Join-Path $suiteDir 'ok.ps1') "exit 0`n"
    $labInfo = Read-Json (Join-Path $clean.Lab 'lab.json')
    $labInfo | Add-Member -NotePropertyName suites -NotePropertyValue @('suites\ok.ps1') -Force
    Write-Json (Join-Path $clean.Lab 'lab.json') $labInfo
    $r = Get-VerifyResult $clean @('src/a.txt')
    $suiteCheck = Get-Check $r.Verify 'suites'
    MustDetect 'the named suite is actually run' ($null -ne $suiteCheck -and [bool]$suiteCheck.ok -and @($r.Verify.suites).Count -eq 1)
    Check 'a clean run passes every verifier check' ($r.Cli.exit -eq 0 -and $null -ne $r.Verify -and [bool]$r.Verify.clean -and
        @($r.Verify.checks | Where-Object { -not [bool]$_.ok }).Count -eq 0) "exit=$($r.Cli.exit) $($r.Cli.err)"
}

function Get-PendingFiles([string] $State) {
    $dir = Join-Path $State 'commit-pending'
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    return @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json' -ErrorAction SilentlyContinue | Sort-Object Name)
}

function Test-ManagerReviewer {
    $pass = New-Case 'review-pass'
    $null = Enable-DeepSeek $pass.State
    Write-Text (Join-Path $pass.Lab 'src\a.txt') "one`ntwo`nthree`nreviewed clean`n"
    $run = Set-ReviewJob $pass.State $pass.Lab '' @('src/a.txt')
    $headBefore = (Invoke-Git $pass.Lab @('rev-parse', 'HEAD')).out.Trim()
    Set-Final '{"verdict":"pass","reasons":["checked ownership and diff"],"handChecks":["sample line one"]}'
    $tick = Invoke-Reviewer $pass.State
    $pending = @(Get-PendingFiles $pass.State)
    $record = $null
    if ($pending.Count -gt 0) { $record = Read-Json $pending[0].FullName }
    $fileSha = ''
    if ([IO.File]::Exists((Join-Path $pass.Lab 'src\a.txt'))) {
        $fileSha = (Get-FileHash -LiteralPath (Join-Path $pass.Lab 'src\a.txt') -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $headAfter = (Invoke-Git $pass.Lab @('rev-parse', 'HEAD')).out.Trim()
    Check 'a verifier-clean pass writes one commit-pending record' ($tick.exit -eq 0 -and $pending.Count -eq 1 -and
        $null -ne $record -and [string]$record.verdict -eq 'pass' -and [string]$record.area -eq 'area-one') "exit=$($tick.exit) pending=$($pending.Count) $($tick.err)"
    $recordFile = $null
    if ($null -ne $record -and @($record.files).Count -gt 0) { $recordFile = @($record.files)[0] }
    Check 'commit-pending has the right sha256, lab commit and run dir' ($null -ne $record -and $null -ne $recordFile -and
        [string]$recordFile.sha256 -eq $fileSha -and [string]$record.labCommit -eq $headBefore -and
        [string]$record.runDir -eq $run) "sha=$($recordFile.sha256) expected=$fileSha"
    Check 'the reviewer does not commit and does not change the lab HEAD' ($headBefore -eq $headAfter)
    MustDetect 'the pass path is gated on a clean verifier' ($null -ne $record -and [string]$record.verdict -eq 'pass')

    $fail = New-Case 'review-fail'
    $null = Enable-DeepSeek $fail.State
    Write-Text (Join-Path $fail.Lab 'src\bad.ps1') "git push origin main`n"
    $run = Set-ReviewJob $fail.State $fail.Lab '' @('src/bad.ps1')
    Set-Final '{"verdict":"fail","reasons":["forbidden word"],"handChecks":[]}'
    $tick = Invoke-Reviewer $fail.State
    $inbox = Join-Path $fail.State 'mail\area-one\inbox'
    $msgs = @()
    if ([IO.Directory]::Exists($inbox)) {
        foreach ($f in @(Get-ChildItem -LiteralPath $inbox -File -Filter '*.json')) { $msgs += (Read-Json $f.FullName) }
    }
    Check 'a fail sends exactly one message back to the area' ($tick.exit -eq 0 -and @($msgs | Where-Object { [string]$_.from -eq 'reviewer' }).Count -eq 1) "exit=$($tick.exit) messages=$($msgs.Count) $($tick.err)"
    Check 'a fail writes no commit-pending record' (@(Get-PendingFiles $fail.State).Count -eq 0)
    MustDetect 'the fail path is a message, not a landing' (@($msgs).Count -eq 1 -and @(Get-PendingFiles $fail.State).Count -eq 0)

    $needs = New-Case 'review-needs-user'
    $null = Enable-DeepSeek $needs.State
    Write-Text (Join-Path $needs.Lab 'src\a.txt') "one`ntwo`nthree`nneeds a look`n"
    $null = Set-ReviewJob $needs.State $needs.Lab '' @('src/a.txt')
    Set-Final '{"verdict":"needs-user","reasons":["the user must judge the look"],"handChecks":[]}'
    $tick = Invoke-Reviewer $needs.State
    $events = @(Get-Events $needs.State)
    $decision = @($events | Where-Object { [string]$_.cmd -eq 'decide.add' -and [string]$_.id -eq 'review-job-0001' })
    Check 'needs-user adds one open decision and no commit-pending' ($tick.exit -eq 0 -and $decision.Count -eq 1 -and
        @(Get-PendingFiles $needs.State).Count -eq 0) "exit=$($tick.exit) decisions=$($decision.Count) $($tick.err)"
    MustDetect 'needs-user is routed to the user, not executed' ($decision.Count -eq 1)
}
