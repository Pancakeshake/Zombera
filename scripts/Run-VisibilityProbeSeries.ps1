# Run-VisibilityProbeSeries.ps1
# Runs a SEQUENCE of probe measurements against a built player and tabulates the result.
#
# WHY A SEQUENCE RATHER THAN ONE RUN AT A TIME. Two documented hazards make single runs unusable for this
# question, and both are handled here rather than remembered:
#
#   * THE FIRST RUN AFTER A BUILD IS DISCARDED. A freshly written 1.78 GB scene has a cold page cache; the
#     same build measured 34.25 s on its first run against 20.60 s on its second. That difference looks
#     exactly like the change under test.
#   * THE EDITOR (and the machine) DRIFTS SLOWER ACROSS A SESSION, so an A,A,B,B comparison compares the
#     change against the clock. The default sequence INTERLEAVES: A,B,A,B.
#
# Runs are strictly sequential because Run-BuiltPlayer.ps1 writes to a FIXED log path inside the build
# directory - two players at once would clobber each other's log and the numbers would be meaningless.
#
# PROBE SYNTAX IS A CONSTRAINT, NOT A STYLE CHOICE. The parser treats the FIRST colon as the only value
# boundary: everything after it is ONE value, and everything before it is a comma-separated list of probe
# NAMES sharing that value. So `pincamera,cheapterrain,farclip:300` applies all three (the first two ignore
# the value), whereas `farclip:300,pincamera` would hand `farclip` the value "300,pincamera" and silently
# drop the camera pin. That failure mode still produces a plausible frame report, which is why it is
# written down here.
#
# EVERY RUN CARRIES `pincamera`. The follow camera lerps toward its target, so the pose at measurement time
# depends on the load's frame-delta history; measured, two poses of one build differed by 3.4 ms of gpuMs,
# which is larger than most effects worth measuring. `pincamera` re-snaps to a pose that is a pure function
# of the deterministic spawn point.

[CmdletBinding()]
param(
    # Build directory holding Zombera.exe, e.g. artifacts/build/player
    [Parameter(Mandatory = $true)][string]$BuildDir,
    # Output folder for the per-run logs and the summary. Defaults under artifacts/.
    [string]$OutDir = '',
    # Seconds of gameplay sampled per run, after the session reaches Playing.
    [int]$RunSeconds = 20,
    # Per-run wall-clock budget handed to Run-BuiltPlayer.ps1.
    [int]$TimeoutSeconds = 600,
    # Skip the first (cold-cache) run.
    [switch]$NoDiscard
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
if (-not $OutDir) {
    $stamp  = Get-Date -Format 'yyyyMMdd-HHmmss'
    $OutDir = Join-Path $repoRoot "artifacts/visibility-series/$stamp"
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$runner = Join-Path $PSScriptRoot 'Run-BuiltPlayer.ps1'
if (-not (Test-Path $runner)) { throw "Missing '$runner'." }

# The sequence. `discard` rows are executed and thrown away; they exist to absorb the cold-cache run.
# A/B pairs are interleaved on purpose - see the header.
$sequence = @(
    @{ label = 'discard-warmup';      probe = 'pincamera';                              discard = $true }
    @{ label = 'A1-baseline';         probe = 'pincamera';                              discard = $false }
    @{ label = 'B1-farclip300';       probe = 'pincamera,farclip:300';                  discard = $false }
    @{ label = 'A2-baseline';         probe = 'pincamera';                              discard = $false }
    @{ label = 'B2-farclip300';       probe = 'pincamera,farclip:300';                  discard = $false }
    @{ label = 'A3-baseline';         probe = 'pincamera';                              discard = $false }
    @{ label = 'C1-farclip300-cheap'; probe = 'pincamera,cheapterrain,farclip:300';     discard = $false }
    @{ label = 'D1-farclip150';       probe = 'pincamera,farclip:150';                  discard = $false }
    @{ label = 'E1-cheapterrain';     probe = 'pincamera,cheapterrain';                 discard = $false }
)

if ($NoDiscard) { $sequence = $sequence | Where-Object { -not $_.discard } }

$index = 0
foreach ($step in $sequence) {
    $index++
    $name    = '{0:D2}-{1}' -f $index, $step.label
    $logPath = Join-Path $OutDir "$name.txt"

    Write-Output ''
    Write-Output "=== [$index/$($sequence.Count)] $($step.label)  probe='$($step.probe)' ==="

    # EVERY STREAM GOES TO THE FILE, and ErrorActionPreference is relaxed for the call. This is not caution:
    # with `$ErrorActionPreference = 'Stop'`, a native/scripted command's STDERR redirected into the success
    # stream (`2>&1`) arrives as an ErrorRecord and TERMINATES the loop - so one noisy run would silently end
    # the series half way, and the summary would look like a short experiment rather than a broken one.
    # A timeout inside Run-BuiltPlayer.ps1 exits non-zero rather than throwing, so `$LASTEXITCODE` is recorded
    # per run instead of being allowed to abort the sequence.
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & $runner -BuildDir $BuildDir -RunSeconds $RunSeconds `
              -TimeoutSeconds $TimeoutSeconds -Probe $step.probe *> $logPath
    $runExit = $LASTEXITCODE
    $ErrorActionPreference = $previousPreference

    Add-Content -Path $logPath -Value ("seriesExitCode=" + $runExit)

    $text   = Get-Content $logPath -Raw
    $report = [regex]::Match($text, '\[BuildReport\] frameTiming frames=[^\r\n]*')
    if ($report.Success) {
        Write-Output ("  " + $report.Value.Trim())
    }
    else {
        Write-Output "  (no frameTiming line - see $logPath)"
    }
    if ($runExit -ne 0) { Write-Output "  WARNING: run exited $runExit (likely a timeout)" }
}

Write-Output ''
Write-Output "=== summary ==="
& (Join-Path $PSScriptRoot 'Read-VisibilityProbeSeries.ps1') -SeriesDir $OutDir
