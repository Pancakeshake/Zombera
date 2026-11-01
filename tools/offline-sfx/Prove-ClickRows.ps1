# Prove-ClickRows.ps1 -- offline control for the pure click-row verdict in UiLootBuildSfxProbe.cs.
# Extracts the marked C# 5 region, compiles it with Add-Type (Windows PowerShell 5.1), and checks the table.
# -Broken writes a deliberately broken copy under artifacts\sfx\runs\v3o-probe\ (a "later mouse" mismatch is
# treated as VOID) and runs the same table; the measured-later-mouse case must fail and the script must exit 1.
[CmdletBinding()]
param([switch]$Broken)

$ErrorActionPreference = 'Stop'
$probe = 'A:\Zombera\AgentScripts\sfx\UiLootBuildSfxProbe.cs'
$runDir = 'A:\Zombera\artifacts\sfx\runs\v3o-probe'
$begin = '// >>> CLICK-VERDICT-BEGIN'
$end = '// <<< CLICK-VERDICT-END'
$utf8 = New-Object System.Text.UTF8Encoding($false)

$text = [System.IO.File]::ReadAllText($probe)
$start = $text.IndexOf($begin, [System.StringComparison]::Ordinal)
$stop = $text.IndexOf($end, [System.StringComparison]::Ordinal)
if ($start -lt 0 -or $stop -le $start) {
    Write-Host ("EXTRACT-FAIL markers not found in " + $probe) -ForegroundColor Red
    exit 2
}

$code = $text.Substring($start, $stop - $start + $end.Length)
$code = $code.Replace($begin, '').Replace($end, '')
New-Item -ItemType Directory -Force -Path $runDir | Out-Null
[System.IO.File]::WriteAllText((Join-Path $runDir 'ClickRowVerdictExtracted.cs'), $code, $utf8)
Write-Host ("EXTRACT ok chars=" + $code.Length + " file=" + (Join-Path $runDir 'ClickRowVerdictExtracted.cs'))

if ($Broken) {
    $fields = "public static float LaterX;`r`n    public static float LaterY;`r`n    " +
        "public static void SetLater(float x, float y) { LaterX = x; LaterY = y; }`r`n    "
    $brokenCode = $code.Replace('public const float TolerancePixels', $fields + 'public const float TolerancePixels')
    $rule = "if (Moved(cpx, cpy, LaterX, LaterY)) return `"VOID reason=later-mouse-mismatch focused=1`" + p;`r`n        "
    $brokenCode = $brokenCode.Replace('return (played == expected ?', $rule + 'return (played == expected ?')
    if ($brokenCode -eq $code -or $brokenCode.IndexOf('LaterX') -lt 0 -or $brokenCode.IndexOf('later-mouse-mismatch') -lt 0) {
        Write-Host 'BROKEN-FAIL could not inject the later-mouse rule' -ForegroundColor Red
        exit 2
    }

    $code = $brokenCode
    $brokenPath = Join-Path $runDir 'ClickRowVerdictBroken.cs'
    [System.IO.File]::WriteAllText($brokenPath, $code, $utf8)
    Write-Host ("BROKEN-WROTE file=" + $brokenPath + " rule=later-mouse-mismatch->VOID")
}

try {
    Add-Type -TypeDefinition $code -Language CSharp -ErrorAction Stop
}
catch {
    Write-Host ("COMPILE-FAIL " + $_.Exception.Message) -ForegroundColor Red
    exit 2
}

$hasLater = $null -ne [ClickRowVerdict].GetMethod('SetLater')
Write-Host ("COMPILE ok type=ClickRowVerdict hasLater=" + $hasLater)

# Args: expected, played, focused, pressCaptured, releaseCaptured,
#       intendedPressX/Y, intendedReleaseX/Y, capturedPressX/Y, capturedReleaseX/Y.
$cases = @(
    @{ Name = 'measured-later-mouse'; Want = 'PASS'; LaterX = 0.0; LaterY = 0.0;
        Args = @(1, 1, $true, $true, $true, 519.0, 319.0, 519.0, 319.0, 519.0, 319.0, 519.0, 319.0) },
    @{ Name = 'miss-played-zero'; Want = 'PASS'; LaterX = 519.0; LaterY = 319.0;
        Args = @(0, 0, $true, $true, $true, 519.0, 319.0, 679.0, 319.0, 519.0, 319.0, 679.0, 319.0) },
    @{ Name = 'miss-played-one'; Want = 'FAIL'; LaterX = 519.0; LaterY = 319.0;
        Args = @(0, 1, $true, $true, $true, 519.0, 319.0, 679.0, 319.0, 519.0, 319.0, 679.0, 319.0) },
    @{ Name = 'real-played-zero'; Want = 'FAIL'; LaterX = 519.0; LaterY = 319.0;
        Args = @(1, 0, $true, $true, $true, 519.0, 319.0, 519.0, 319.0, 519.0, 319.0, 519.0, 319.0) },
    @{ Name = 'real-played-two'; Want = 'FAIL'; LaterX = 519.0; LaterY = 319.0;
        Args = @(1, 2, $true, $true, $true, 519.0, 319.0, 519.0, 319.0, 519.0, 319.0, 519.0, 319.0) },
    @{ Name = 'press-40px-off'; Want = 'VOID reason=press-drift'; LaterX = 559.0; LaterY = 319.0;
        Args = @(1, 1, $true, $true, $true, 519.0, 319.0, 519.0, 319.0, 559.0, 319.0, 519.0, 319.0) },
    @{ Name = 'press-not-captured'; Want = 'VOID reason=press-not-captured'; LaterX = 519.0; LaterY = 319.0;
        Args = @(1, 0, $true, $false, $true, 519.0, 319.0, 519.0, 319.0, 0.0, 0.0, 519.0, 319.0) },
    @{ Name = 'release-not-captured'; Want = 'VOID reason=release-not-captured'; LaterX = 519.0; LaterY = 319.0;
        Args = @(0, 0, $true, $true, $false, 519.0, 319.0, 679.0, 319.0, 519.0, 319.0, 0.0, 0.0) },
    @{ Name = 'unfocused'; Want = 'VOID reason=focus-lost'; LaterX = 519.0; LaterY = 319.0;
        Args = @(1, 1, $false, $true, $true, 519.0, 319.0, 519.0, 319.0, 519.0, 319.0, 519.0, 319.0) }
)

$failed = 0
foreach ($case in $cases) {
    if ($hasLater) { [ClickRowVerdict]::SetLater([single]$case.LaterX, [single]$case.LaterY) }
    $a = $case.Args
    $actual = [ClickRowVerdict]::Judge(
        [int]$a[0], [int]$a[1], [bool]$a[2], [bool]$a[3], [bool]$a[4],
        [single]$a[5], [single]$a[6], [single]$a[7], [single]$a[8],
        [single]$a[9], [single]$a[10], [single]$a[11], [single]$a[12])
    if ($actual.StartsWith([string]$case.Want, [System.StringComparison]::Ordinal)) {
        Write-Host ("PASS case={0} want={1} actual={2}" -f $case.Name, $case.Want, $actual)
    }
    else {
        Write-Host ("FAIL case={0} want={1} actual={2}" -f $case.Name, $case.Want, $actual) -ForegroundColor Red
        $failed++
    }
}

$mode = 'real'
if ($Broken) { $mode = 'broken-control' }
Write-Host ("SUMMARY mode={0} cases={1} failed={2}" -f $mode, $cases.Count, $failed)
if ($failed -gt 0) { exit 1 }
exit 0
