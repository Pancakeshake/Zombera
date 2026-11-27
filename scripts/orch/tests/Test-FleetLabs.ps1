# Test-FleetLabs.ps1 - lab/ownership/ownership-fail cases for Test-Fleet.ps1.
# Dot-sourced by Test-Fleet.ps1, which owns the helper functions and the failure count.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
function Test-LabNew {
    $src = New-FakeSource
    $c = New-Case 'lab-new'
    $r = New-Lab $c.State $c.Fleet 'area-a' $src 'src'
    Check 'lab new exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    $lab = Join-Path $c.Fleet 'area-a'
    Check 'the lab folder exists' (Test-Path -LiteralPath $lab) $r.err
    $top = ''
    if (Test-Path -LiteralPath $lab) { $top = ((Invoke-Git $lab @('rev-parse', '--show-toplevel')).out.Trim()) -replace '/', '\' }
    Check 'the lab is its own git repo, not a worktree' ($top -eq [IO.Path]::GetFullPath($lab).TrimEnd('\')) $top
    Check 'only the named paths were copied' ((Test-Path (Join-Path $lab 'src\a.txt')) -and (Test-Path (Join-Path $lab 'src\b.txt')) -and -not (Test-Path (Join-Path $lab 'docs\readme.md')))
    $info = $null
    try { $info = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText((Join-Path $lab 'lab.json'))) -ErrorAction Stop } catch { }
    $head = (Invoke-Git $src @('rev-parse', 'HEAD')).out.Trim()
    Check 'lab.json records area, sourceHead, paths and created' ($null -ne $info -and [string]$info.area -eq 'area-a' -and [string]$info.sourceHead -eq $head -and @($info.paths).Count -ge 1 -and -not [string]::IsNullOrWhiteSpace([string]$info.created)) ($info | ConvertTo-Json -Compress)
    Check 'the lab tree has no reparse points' (Test-NoReparse $lab)
    $list = Invoke-Orch $c.State @('lab', 'list', '-FleetRoot', $c.Fleet)
    Check 'lab list shows the area and source head' ($list.exit -eq 0 -and $list.out -match 'area-a' -and $list.out -match [regex]::Escape($head)) "exit=$($list.exit) $($list.out) $($list.err)"
}

function Test-Refresh {
    $src = New-FakeSource
    $c = New-Case 'refresh'
    $new = New-Lab $c.State $c.Fleet 'area-r' $src 'src'
    if ($new.exit -ne 0) { Check 'refresh setup: lab new exits 0' $false "$($new.out) $($new.err)"; return }
    $lab = Join-Path $c.Fleet 'area-r'
    Write-Text (Join-Path $lab 'src\b.txt') 'lab keeps this'
    Write-Text (Join-Path $src 'src\a.txt') 'a1 upstream'
    Write-Text (Join-Path $src 'src\b.txt') 'b1 upstream'
    $null = Invoke-Git $src @('add', '-A')
    $null = Invoke-Git $src @('commit', '-q', '-m', 'upstream two')
    $r = Invoke-Orch $c.State @('lab', 'refresh', '-Area', 'area-r', '-FleetRoot', $c.Fleet)
    $a = ''; $b = ''
    if (Test-Path (Join-Path $lab 'src\a.txt')) { $a = [IO.File]::ReadAllText((Join-Path $lab 'src\a.txt')) }
    if (Test-Path (Join-Path $lab 'src\b.txt')) { $b = [IO.File]::ReadAllText((Join-Path $lab 'src\b.txt')) }
    Check 'refresh exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'an upstream-only change is brought in' ($a -eq 'a1 upstream') "a=$a"
    Check 'a lab change is not overwritten' ($b -eq 'lab keeps this') "b=$b"
    Check 'the conflict is listed by path' (($r.out + "`n" + $r.err) -match 'src[\\/]b\.txt') "out=$($r.out) err=$($r.err)"
}

function Test-Remove {
    $src = New-FakeSource
    $c = New-Case 'remove'
    $clean = New-Lab $c.State $c.Fleet 'area-clean' $src 'src'
    if ($clean.exit -eq 0) {
        $r = Invoke-Orch $c.State @('lab', 'remove', '-Area', 'area-clean', '-FleetRoot', $c.Fleet)
        Check 'remove deletes a clean lab after printing the path' ($r.exit -eq 0 -and -not (Test-Path (Join-Path $c.Fleet 'area-clean')) -and $r.out -match 'area-clean') "exit=$($r.exit) $($r.out) $($r.err)"
    } else { Check 'remove setup: clean lab created' $false "$($clean.out) $($clean.err)" }

    $j = New-Lab $c.State $c.Fleet 'area-junction' $src 'src'
    if ($j.exit -eq 0) {
        $lab = Join-Path $c.Fleet 'area-junction'
        $null = & cmd /c mklink /J "$lab\link" "$lab\src" 2>&1
        $made = Test-Path -LiteralPath (Join-Path $lab 'link')
        $r = Invoke-Orch $c.State @('lab', 'remove', '-Area', 'area-junction', '-FleetRoot', $c.Fleet)
        Check 'remove refuses a lab with a junction and leaves it in place' ($made -and $r.exit -ne 0 -and (Test-Path $lab) -and (($r.out + $r.err) -match '(?i)reparse|junction')) "made=$made exit=$($r.exit) $($r.out) $($r.err)"
        $null = & cmd /c rmdir "$lab\link" 2>&1
        $null = Invoke-Orch $c.State @('lab', 'remove', '-Area', 'area-junction', '-FleetRoot', $c.Fleet)
    } else { Check 'remove setup: junction lab created' $false "$($j.out) $($j.err)" }

    $live = New-Lab $c.State $c.Fleet 'area-live' $src 'src'
    if ($live.exit -eq 0) {
        Set-Config $c.State 10 3 0 100
        $brief = New-Brief $c.Root
        $null = Enqueue $c.State 'area-live' $brief
        $vars = @{ FAKE_DSH_MODE = 'quiet-long'; FAKE_DSH_QUIET_MS = '120000' }
        $null = Invoke-Orch $c.State @('fleet', 'tick') $vars
        $running = @(Get-RunningJobs $c.State)
        $r = Invoke-Orch $c.State @('lab', 'remove', '-Area', 'area-live', '-FleetRoot', $c.Fleet)
        Check 'remove refuses while a run is alive in it' ($running.Count -eq 1 -and $r.exit -ne 0 -and (Test-Path (Join-Path $c.Fleet 'area-live')) -and (($r.out + $r.err) -match '(?i)run|alive|busy')) "running=$($running.Count) exit=$($r.exit) $($r.out) $($r.err)"
        $null = Invoke-Orch $c.State @('fleet', 'cancel', '-Area', 'area-live')
    } else { Check 'remove setup: live lab created' $false "$($live.out) $($live.err)" }
}

function Test-Owners {
    $c = New-Case 'owners'
    $a = Set-Owners $c.State 'area-a' 'src/a/**,docs/a.md'
    $b = Set-Owners $c.State 'area-b' 'src/b/**'
    Check 'owners set exits 0 for two areas' ($a.exit -eq 0 -and $b.exit -eq 0) "$($a.out) $($a.err) $($b.out) $($b.err)"
    $own = Invoke-Orch $c.State @('owners', 'check', '-Area', 'area-a', '-Paths', 'src/a/x.cs')
    $other = Invoke-Orch $c.State @('owners', 'check', '-Area', 'area-a', '-Paths', 'src/b/x.cs')
    $none = Invoke-Orch $c.State @('owners', 'check', '-Area', 'area-a', '-Paths', 'misc/x.cs')
    Check 'own path passes' ($own.exit -eq 0) "exit=$($own.exit) $($own.out) $($own.err)"
    Check 'another area''s path fails and names that area' ($other.exit -ne 0 -and (($other.out + $other.err) -match 'area-b')) "exit=$($other.exit) $($other.out) $($other.err)"
    Check 'an unowned path fails' ($none.exit -ne 0) "exit=$($none.exit) $($none.out) $($none.err)"
    $show = Invoke-Orch $c.State @('owners', 'show', '-Area', 'area-a')
    Check 'owners show returns the globs' ($show.exit -eq 0 -and $show.out -match 'src/a') $show.out
}

function Test-OwnershipFail {
    $src = New-FakeSource
    $c = New-Case 'ownership-fail'
    $new = New-Lab $c.State $c.Fleet 'area-own' $src 'src'
    if ($new.exit -ne 0) { Check 'ownership-fail setup: lab created' $false "$($new.out) $($new.err)"; return }
    $null = Set-Owners $c.State 'area-own' 'src/**'
    Set-Config $c.State 10 3 0 100
    $brief = New-Brief $c.Root
    $e = Enqueue $c.State 'area-own' $brief
    $vars = @{ FAKE_DSH_MODE = 'guard-relative'; FAKE_DSH_QUIET_MS = '200' }
    $null = Invoke-Orch $c.State @('fleet', 'tick') $vars
    for ($i = 0; $i -lt 80; $i++) {
        $job = @(Get-Jobs $c.State | Where-Object { [string]$_.id -ne '' })[0]
        if ($null -ne $job -and [string]$job.state -eq 'finished') { break }
        Start-Sleep -Milliseconds 200
        $null = Invoke-Orch $c.State @('fleet', 'tick') $vars
    }
    $jobs = @(Get-Jobs $c.State)
    $job = $null
    if ($jobs.Count -gt 0) { $job = $jobs[0] }
    $finished = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'fleet.finished' })
    Check 'an out-of-glob change finishes the run as ownership-fail' ($null -ne $job -and [string]$job.result -eq 'ownership-fail') ($job | ConvertTo-Json -Compress)
    Check 'an ownership-fail result is not offered for landing' ($null -ne $job -and -not [bool]$job.offeredForLanding)
    Check 'a fleet.finished event records the result' ($finished.Count -eq 1 -and [string]$finished[0].result -eq 'ownership-fail') ($finished | ConvertTo-Json -Compress)
}
