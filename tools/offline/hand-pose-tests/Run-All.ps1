<#
  Offline hand-pose gate: regenerate assets, run the NUnit suite, compile the new C#.
  Everything is under A:\ZomberaTemp\hand-pose; the live project is read-only input.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$generator = Join-Path $repoRoot 'tools\handpose\gen_hand_poses.py'
$testProject = Join-Path $PSScriptRoot 'Zombera.HandPoseTests.csproj'
$compileProject = Join-Path $PSScriptRoot 'compile\HandPose.CompileCheck.csproj'

if (-not $generator.StartsWith($repoRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "generator escaped the project root: $generator"
}

Write-Host '== generate =='
python -I $generator
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host '== tests =='
dotnet test $testProject --nologo -v q -c Debug
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host '== compile =='
dotnet build $compileProject --nologo -v q -c Debug
exit $LASTEXITCODE
