<#
.SYNOPSIS
    Offline tests for T2b failure classification: parsers, systems, dedupe, known issues.
.DESCRIPTION
    A fixture repo with two asmdefs and real-shape log text under
    A:\ZomberaTemp\orch-lab\test-state. The guard throws before any write leaves it.
    Exit 0 only when every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('classify-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    $null = New-Item -ItemType Directory -Path $dir -Force
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}

function New-Log([string] $Name, [string] $Text) {
    $path = Assert-TestPath (Join-Path (Join-Path $StateRoot 'logs') ($Name + '.log'))
    Write-Text $path $Text
    return $path
}

function Read-Log([string] $Path) {
    return [IO.File]::ReadAllText((Assert-TestPath $Path), [Text.Encoding]::UTF8)
}

function First([object[]] $Items) {
    if (@($Items).Count -eq 0) { return $null }
    return @($Items)[0]
}

function Classify([string] $Text, [string] $KnownIssuesPath = '') {
    $params = @{ LogText = $Text; Repo = $Fixture }
    if (-not [string]::IsNullOrWhiteSpace($KnownIssuesPath)) { $params.KnownIssuesPath = $KnownIssuesPath }
    return (Get-OrchFailureErrors @params)
}

# Fixture repo: two asmdefs, a Combat folder without one, and files outside Assets.
$Fixture = Assert-TestPath (Join-Path $StateRoot 'repo')
$null = New-Item -ItemType Directory -Path $Fixture -Force
Write-Text (Join-Path $Fixture 'Assets\01_Game\Combat\Damage\Combat.asmdef') '{"name":"Zombera.Combat"}'
Write-Text (Join-Path $Fixture 'Assets\01_Game\World\World.asmdef') '{"name":"Zombera.World"}'
Write-Text (Join-Path $Fixture 'Assets\01_Game\Combat\Damage\DamageMath.cs') 'namespace Zombera.Combat { internal static class DamageMath { } }'
Write-Text (Join-Path $Fixture 'Assets\01_Game\Combat\Damage\DamageTests.cs') 'namespace Zombera.Combat.Tests { internal static class DamageTests { } }'
Write-Text (Join-Path $Fixture 'Assets\01_Game\Combat\Uncovered\Thing.cs') 'namespace Zombera.Combat { internal static class Thing { } }'
Write-Text (Join-Path $Fixture 'Assets\01_Game\Combat\Shaders\Test.shader') 'Shader "Test/Unused" { }'
Write-Text (Join-Path $Fixture 'Assets\01_Game\World\Bar.cs') 'namespace Zombera.World { internal static class Bar { } }'
Write-Text (Join-Path $Fixture 'scripts\agents\SlotRules.ps1') '# fixture'
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchClassify.ps1')

function Test-Compile {
    Write-Host 'compile: Unity and dotnet shapes, csproj suffix stripped, system from asmdef'
    $dotnet = '{0}\Assets\01_Game\World\Bar.cs(9,3): error CS0246: The type or namespace name ''Baz'' could not be found [C:\build\Zombera.World.csproj]' -f $Fixture
    $text = @"
Assets/01_Game/Combat/Damage/DamageMath.cs(142,17): error CS0103: The name 'Missing' does not exist in the current context
$dotnet
Assets/01_Game/Combat/Damage/DamageMath.cs(20,5): error CS0117: 'DamageMath' does not contain a definition for 'Old'
"@
    $log = New-Log 'compile' $text
    $result = Classify (Read-Log $log)
    Check 'three compile errors' (@($result.errors).Count -eq 3 -and [int]$result.errorsTotal -eq 3) ($result | ConvertTo-Json -Depth 6)
    $unity = @($result.errors | Where-Object { $_.line -eq 142 })[0]
    Check 'Unity shape: file, line, CS code, system' ($null -ne $unity -and $unity.file -eq 'Assets/01_Game/Combat/Damage/DamageMath.cs' -and [int]$unity.line -eq 142 -and $unity.code -eq 'CS0103' -and $unity.system -eq 'Zombera.Combat') ($unity | ConvertTo-Json -Depth 4)
    $dot = @($result.errors | Where-Object { $_.line -eq 9 })[0]
    Check 'dotnet shape: absolute path and suffix stripped' ($null -ne $dot -and $dot.file -eq 'Assets/01_Game/World/Bar.cs' -and $dot.code -eq 'CS0246' -and $dot.system -eq 'Zombera.World' -and $dot.message -notmatch '\.csproj') ($dot | ConvertTo-Json -Depth 4)
    $relative = @($result.errors | Where-Object { $_.line -eq 20 })[0]
    Check 'dotnet relative shape without suffix' ($null -ne $relative -and $relative.file -eq 'Assets/01_Game/Combat/Damage/DamageMath.cs' -and $relative.code -eq 'CS0117') ($relative | ConvertTo-Json -Depth 4)

    $long = 'x' * 260
    $result = Classify ("Assets/01_Game/Combat/Damage/DamageMath.cs(1,1): error CS0103: $long")
    Check 'message is capped at 200 characters' ($null -ne $result.errors[0] -and ([string]$result.errors[0].message).Length -le 200) ([string]$result.errors[0].message)
}

function Test-Dedupe {
    Write-Host 'dedupe: Unity printing the same compile error twice is one error with count=2'
    $line = "Assets/01_Game/World/Bar.cs(7,9): error CS0103: The name 'Twice' does not exist in the current context"
    $log = New-Log 'duplicate' ($line + "`n" + $line + "`n")
    $result = Classify (Read-Log $log)
    Check 'one error' (@($result.errors).Count -eq 1) ($result | ConvertTo-Json -Depth 5)
    Check 'count is 2' ([int]$result.errors[0].count -eq 2) ($result | ConvertTo-Json -Depth 5)
    Check 'errorsTotal counts distinct errors' ([int]$result.errorsTotal -eq 1) ([string]$result.errorsTotal)
}

function Test-TestParser {
    Write-Host 'test: failed NUnit block keeps test name, message and first in-repo frame; passed block is quiet'
    $text = @'
  Failed Zombera.Tests.DamageTests.AppliesCritMultiplier [12 ms]
  Error Message:
   Expected: 3
     But was:  2

  Stack Trace:
     at Zombera.Tests.DamageTests.AppliesCritMultiplier() in {repo}\Assets\01_Game\Combat\Damage\DamageTests.cs:line 87
     at System.RuntimeMethodHandle.InvokeMethod(System.Object& target, System.Object[] arguments, Boolean s, Boolean wrapExceptions) in <0000000000000000>:line 0
  Passed Zombera.Tests.DamageTests.Passes [1 ms]
  Error Message:
   this passed block must not become an error
  Stack Trace:
     at Zombera.Tests.DamageTests.Passes() in {repo}\Assets\01_Game\Combat\Damage\DamageTests.cs:line 10
Failed!  - Failed:     1, Passed:     1, Skipped:     0, Total:     2, Duration: 1 s
'@
    $log = New-Log 'test' ($text.Replace('{repo}', $Fixture))
    $result = Classify (Read-Log $log)
    Check 'exactly one failed test error' (@($result.errors).Count -eq 1) ($result | ConvertTo-Json -Depth 6)
    $err = First @($result.errors)
    Check 'test name is the code' ($null -ne $err -and $err.code -eq 'Zombera.Tests.DamageTests.AppliesCritMultiplier') ($err | ConvertTo-Json -Depth 4)
    Check 'message contains the assertion text' ($null -ne $err -and $err.message -match 'Expected: 3') ([string]$err.message)
    Check 'in-repo frame supplies file and line' ($null -ne $err -and $err.file -eq 'Assets/01_Game/Combat/Damage/DamageTests.cs' -and [int]$err.line -eq 87) ($err | ConvertTo-Json -Depth 4)
    Check 'test frame system is the Damage asmdef' ($null -ne $err -and $err.system -eq 'Zombera.Combat') ([string]$err.system)

    $passed = @'
  Passed Zombera.Tests.DamageTests.Passes [1 ms]
  Error Message:
   passed block text is not a failure
  Stack Trace:
     at Zombera.Tests.DamageTests.Passes() in {repo}\Assets\01_Game\Combat\Damage\DamageTests.cs:line 10
Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1, Duration: 1 s
'@
    $result = Classify ($passed.Replace('{repo}', $Fixture))
    Check 'a passed-only block produces nothing' (@($result.errors).Count -eq 0 -and $result.unclassified) ($result | ConvertTo-Json -Depth 4)
}

function Test-Exception {
    Write-Host 'exception: outside frames are skipped, the first Assets frame is used'
    $text = @'
NullReferenceException: Object reference not set to an instance of an object
  at UnityEngine.Object.get_name () [0x00000] in <0000000000000000>:0
  at Zombera.World.Bar.Update () (at ./Library/PackageCache/com.unity.x@1/Editor/X.cs:362)
  at Zombera.World.Bar.Tick () (at Assets/01_Game/World/Bar.cs:55)
'@
    $result = Classify (New-Log 'exception' $text | ForEach-Object { Read-Log $_ })
    Check 'one exception error' (@($result.errors).Count -eq 1) ($result | ConvertTo-Json -Depth 5)
    $err = First @($result.errors)
    Check 'exception type is the code' ($null -ne $err -and $err.code -eq 'NullReferenceException') ($err | ConvertTo-Json -Depth 4)
    Check 'inside Assets frame is selected' ($null -ne $err -and $err.file -eq 'Assets/01_Game/World/Bar.cs' -and [int]$err.line -eq 55) ($err | ConvertTo-Json -Depth 4)
    Check 'exception system is the World asmdef' ($null -ne $err -and $err.system -eq 'Zombera.World') ([string]$err.system)
}

function Test-Lint {
    Write-Host 'lint: BUG and RISK are errors, NOTE and LEGACY are not'
    $text = @'
  BUG file-length - Assets/01_Game/Combat/Damage/DamageMath.cs:500  [501 lines]
    | file has 501 lines
    > new/changed .cs file must stay below 500 lines
  RISK private-field-naming - Assets/01_Game/World/Bar.cs:7  [Bar.badName]
  NOTE private-field-naming - Assets/01_Game/World/Bar.cs:8  [Bar.Style]
  LEGACY file-length - Assets/01_Game/World/Bar.cs:500  [old]
'@
    $result = Classify (New-Log 'lint' $text | ForEach-Object { Read-Log $_ })
    Check 'two lint errors (BUG, RISK)' (@($result.errors).Count -eq 2) ($result | ConvertTo-Json -Depth 5)
    $codes = @($result.errors | ForEach-Object { [string]$_.code })
    Check 'BUG and RISK rule names are the codes' (($codes -join ',') -eq 'file-length,private-field-naming') ($codes -join ',')
    Check 'NOTE and LEGACY are absent' (@($result.errors | Where-Object { $_.code -eq 'private-field-naming' -and [int]$_.line -eq 8 }).Count -eq 0 -and @($result.errors | Where-Object { [int]$_.line -eq 500 -and $_.code -eq 'file-length' }).Count -eq 1) ($result | ConvertTo-Json -Depth 4)
    Check 'lint system comes from the asmdef' ($result.errors[0].system -eq 'Zombera.Combat') ($result | ConvertTo-Json -Depth 4)
}

function Test-EditorCall {
    Write-Host 'editor-call: FINDING becomes a located error under scripts'
    $text = "FINDING $Fixture\scripts\agents\SlotRules.ps1:12 direct editor CLI invocation`n"
    $result = Classify (New-Log 'editor-call' $text | ForEach-Object { Read-Log $_ })
    Check 'one editor-call error' (@($result.errors).Count -eq 1) ($result | ConvertTo-Json -Depth 5)
    $err = First @($result.errors)
    Check 'kind/code/file/line' ($null -ne $err -and $err.kind -eq 'editor-call' -and $err.code -eq 'editor-call' -and $err.file -eq 'scripts/agents/SlotRules.ps1' -and [int]$err.line -eq 12) ($err | ConvertTo-Json -Depth 4)
    Check 'system is scripts' ($null -ne $err -and $err.system -eq 'scripts') ([string]$err.system)
}

function Test-KnownIssue {
    Write-Host 'known issues: the shipped shader entry is counted under known and not in errors'
    $knownPath = Join-Path $labRoot 'scripts\orch\known-issues.json'
    $json = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($knownPath, [Text.Encoding]::UTF8))
    $issue = @($json.issues)[0]
    Check 'shipped entry has id, kind, pattern and note' ($null -ne $issue -and -not [string]::IsNullOrWhiteSpace([string]$issue.id) -and -not [string]::IsNullOrWhiteSpace([string]$issue.kind) -and -not [string]::IsNullOrWhiteSpace([string]$issue.pattern) -and -not [string]::IsNullOrWhiteSpace([string]$issue.note)) ($json | ConvertTo-Json -Depth 4)
    $text = "Shader error in 'Vefects/SH_Vefects_URP_VFX_Sprite_Debris': 'OUTPUT_SH4': Too few arguments to a macro call. at Assets/01_Game/Combat/Shaders/Test.shader(405)`n"
    Check 'shipped pattern matches the real shader message' ([regex]::IsMatch($text, [string]$issue.pattern)) ([string]$issue.pattern)
    $result = Classify (New-Log 'known' $text | ForEach-Object { Read-Log $_ })
    Check 'known shader is not in errors' (@($result.errors).Count -eq 0 -and [int]$result.errorsTotal -eq 0) ($result | ConvertTo-Json -Depth 5)
    Check 'known shader is counted under known[id]' ($result.known.Contains([string]$issue.id) -and [int]$result.known[[string]$issue.id] -ge 1) ($result | ConvertTo-Json -Depth 5)
    Check 'a known match is classified, not unclassified' (-not $result.unclassified) ([string]$result.unclassified)
}

function Test-LimitsAndUnclassified {
    Write-Host 'limits: 15 distinct errors -> 10 stored and errorsTotal=15; unknown text is unclassified'
    $sb = New-Object Text.StringBuilder
    for ($i = 1; $i -le 15; $i++) {
        [void]$sb.AppendLine("Assets/01_Game/Combat/Damage/DamageMath.cs($i,1): error CS0103: The name 'Missing$i' does not exist in the current context")
    }
    $result = Classify (New-Log 'fifteen' $sb.ToString() | ForEach-Object { Read-Log $_ })
    Check 'errors holds exactly 10' (@($result.errors).Count -eq 10) ([string]@($result.errors).Count)
    Check 'errorsTotal is 15' ([int]$result.errorsTotal -eq 15) ([string]$result.errorsTotal)
    Check 'order is first appearance' ([int]$result.errors[0].line -eq 1 -and [int]$result.errors[9].line -eq 10) ("$($result.errors[0].line),$($result.errors[9].line)")

    $result = Classify (New-Log 'unparseable' "Build FAILED.`nNo compiler error lines here.`n")
    Check 'unparseable log has no errors' (@($result.errors).Count -eq 0) ($result | ConvertTo-Json -Depth 4)
    Check 'unparseable log is unclassified' ([bool]$result.unclassified) ([string]$result.unclassified)
}

function Test-SystemFallback {
    Write-Host 'system: no asmdef under Assets/01_Game/Combat/ falls back to Combat'
    $text = "Assets/01_Game/Combat/Uncovered/Thing.cs(3,1): error CS0103: The name 'Nope' does not exist in the current context`n"
    $result = Classify (New-Log 'fallback' $text | ForEach-Object { Read-Log $_ })
    Check 'one error' (@($result.errors).Count -eq 1) ($result | ConvertTo-Json -Depth 4)
    Check 'system is Combat' (@($result.errors).Count -gt 0 -and $result.errors[0].system -eq 'Combat') ($result | ConvertTo-Json -Depth 4)
}

function Test-Control {
    Write-Host 'must-detect control: disabling the compile parser under test-state makes the fixture unclassified'
    $text = "Assets/01_Game/World/Bar.cs(4,1): error CS0103: The name 'Control' does not exist in the current context`n"
    $log = New-Log 'control' $text
    $env:ORCH_TEST_CLASSIFY_DISABLE_COMPILE = '1'
    try { $result = Classify (Read-Log $log) }
    finally { Remove-Item Env:\ORCH_TEST_CLASSIFY_DISABLE_COMPILE -ErrorAction SilentlyContinue }
    Check 'must-detect control detected: compile parser off -> unclassified' (@($result.errors).Count -eq 0 -and [bool]$result.unclassified) ($result | ConvertTo-Json -Depth 4)
}

try {
    Test-Compile
    Test-Dedupe
    Test-TestParser
    Test-Exception
    Test-Lint
    Test-EditorCall
    Test-KnownIssue
    Test-LimitsAndUnclassified
    Test-SystemFallback
    Test-Control
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
