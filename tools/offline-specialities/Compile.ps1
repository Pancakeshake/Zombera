#requires -Version 5.1
<#
    Entry point for the full offline compile: Zombera.Core, Zombera.Gameplay and every downstream
    assembly, test assemblies and Assembly-CSharp-Editor included, built from THIS worktree's sources
    in a generated overlay under tools\offline-specialities\compile\.

    Never reads A:\Zombera\Library\ScriptAssemblies directly: Snapshot-Refs.ps1 copies it into
    compile\refs first. Never runs Unity.

    Usage:
        powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-specialities\Compile.ps1
        ... -NoFreshRefs    reuse the newest snapshot
        ... -NoBaseline     never run the pre-image comparison
#>
[CmdletBinding()]
param(
    [switch]$NoFreshRefs,
    [switch]$NoBaseline
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$builder = Join-Path $root 'compile\Build-Specialities.ps1'

$arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $builder)
if ($NoFreshRefs) { $arguments += '-NoFreshRefs' }
if ($NoBaseline) { $arguments += '-NoBaseline' }

& powershell @arguments
exit $LASTEXITCODE
