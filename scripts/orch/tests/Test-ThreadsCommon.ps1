# Test-ThreadsCommon.ps1 - shared helpers for Test-Threads.ps1. Dot-sourced into its script scope.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Read-Text([string] $Path) { try { if ([IO.File]::Exists($Path)) { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) } } catch { }; return '' }
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n") }
function Read-Json([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path)) -ErrorAction Stop) } catch { return $null }
}
function Quote-Arg([string] $A) { if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }; return $A }
function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-OwnTree $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr }
}
function Stop-OwnTree([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}
function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($orchExe) + $CliArgs + @('-StateRoot', $State)) $Vars
}
function Get-Events([string] $State) {
    $path = Join-Path $State 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    $list = @()
    foreach ($line in [IO.File]::ReadLines($path)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $list += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }
    }
    return @($list)
}
function New-Case([string] $Name) {
    $script:caseSeq++
    $dir = Join-Path $root ('case-' + $script:caseSeq + '-' + $Name)
    $state = Join-Path $dir 'state'; $lab = Join-Path $dir 'lab'; $hand = Join-Path $state 'handoff'
    foreach ($p in @($state, $lab, $hand)) { $null = New-Item -ItemType Directory -Path $p -Force }
    Write-Text (Join-Path $hand 'sys.md') ("## Labs and paths`r`n- lab: $lab`r`n")
    Write-Text (Join-Path $hand 'grandplan.md') ("## Labs and paths`r`n- lab: $lab`r`n")
    $script:Rows = @()
    return [pscustomobject]@{ Root = $dir; State = $state; Lab = $lab; Hand = $hand }
}
function Set-Rows($Rows) { $script:Rows = @($Rows) }
function New-Row([string] $Name, [string] $Title, [string] $Spawned = '', [string] $State = 'idle', [string] $Carrier = 'claude') {
    return [pscustomobject]@{
        name = $Name; title = $Title; state = $State; carrier = $Carrier; spawnedFrom = $Spawned
        cliSessionId = ('cli-' + $Name); transcriptPath = ''; branch = 'main'; cwd = $script:Root
        status = ''; needsAction = ''; lastActivityUtc = ''
    }
}
function Set-Mode([string] $State, [string] $Mode) {
    Write-Json (Join-Path $State 'orchestrator.json') ([ordered]@{ mode = $Mode; since = '2026-01-01T00:00:00.000Z'; by = 'test' })
}
function Set-FakeFinal([string] $Text) { $env:T13_DS_FINAL = $Text }
function Clear-Calls([string] $Path) { try { if ([IO.File]::Exists($Path)) { [IO.File]::Delete($Path) } } catch { } }
function Wait-Path([string] $Path, [int] $Seconds = 20) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) { if ([IO.File]::Exists($Path)) { return $true }; Start-Sleep -Milliseconds 150 }
    return [IO.File]::Exists($Path)
}
function Invoke-BrokenCopy([string] $File, $Mutations, [string] $Probe, [hashtable] $Vars = @{}) {
    $dir = Join-Path $root ('broken-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    $dest = Join-Path $dir 'orch'
    $null = New-Item -ItemType Directory -Path $dir -Force
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\orch') -Destination $dest -Recurse -Force
    $target = Join-Path $dest $File
    $text = Read-Text $target
    foreach ($pair in @($Mutations)) {
        $old = [string]$pair.Old; $new = [string]$pair.New
        if ($text.IndexOf($old, [StringComparison]::Ordinal) -lt 0) { throw "broken copy: text not found in ${File}: $old" }
        $text = $text.Replace($old, $new)
    }
    Write-Text $target $text
    $probePath = Join-Path $dir 'probe.ps1'
    $body = "`$ErrorActionPreference='Stop'`r`n" +
        (". '" + (Join-Path $dest 'OrchThreads.ps1') + "'`r`n") +
        (". '" + (Join-Path $dest 'OrchThreadActions.ps1') + "'`r`n") +
        (". '" + (Join-Path $dest 'OrchThreadGrandPlan.ps1') + "'`r`n") +
        (". '" + (Join-Path $dest 'OrchThreadState.ps1') + "'`r`n") + $Probe
    Write-Text $probePath $body
    $r = Invoke-Host @($probePath) $Vars 120
    return [pscustomobject]@{ Out = ([string]$r.out + "`n" + [string]$r.err); Exit = $r.exit }
}
