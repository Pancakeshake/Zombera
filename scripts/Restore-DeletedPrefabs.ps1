# Restores the hand-corrected Residential prefabs this session deleted by accident.
#
# Written because two cleanup passes used wildcard deletes and took files the user had
# explicitly named as the reference answer. Nothing here is wildcarded: the exact leaf names
# are listed, and an entry is restored only when its ORIGINAL path matches that name under
# the Residential folder. Run with -WhatIf first to see what it would do.

[CmdletBinding(SupportsShouldProcess = $true)]
param()

$projectRoot = 'A:\Zombera'
$residential = Join-Path $projectRoot 'Assets\02_Shared\Prefabs\Building\Buildings_Modular_Complete\Residential'

# Exact leaf names, as the user named them. No wildcards anywhere.
$wanted = @(
    'Residential_1_Bedroom_6x5_3 1.prefab',
    'Residential_1_Bedroom_5x6 1.prefab',
    'Residential_1_Bedroom_6x4 1.prefab'
)

$shell = New-Object -ComObject Shell.Application
$bin = $shell.Namespace(0xA)

$found = 0
foreach ($item in $bin.Items()) {
    $name = $item.Name
    if ($wanted -notcontains $name) { continue }

    $originalPath = $bin.GetDetailsOf($item, 1)
    if (-not $originalPath) { continue }

    # Only restore something that came from the Residential tree.
    if ($originalPath -notlike "$residential*") {
        Write-Output "SKIP  $name  (original was elsewhere: $originalPath)"
        continue
    }

    $found++
    $directory = Split-Path -Parent $originalPath

    Write-Output "FOUND $name"
    Write-Output "      original: $originalPath"
    Write-Output "      exists now: $(Test-Path -LiteralPath $originalPath)"

    if (-not $PSCmdlet.ShouldProcess($originalPath, 'Restore from Recycle Bin')) { continue }

    if (-not (Test-Path -LiteralPath $directory)) {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
        Write-Output "      created $directory"
    }

    # 0x0 = Do not overwrite, show UI only if needed; 0x10 = respond "Yes to All"; 0x40 = no progress UI.
    $verb = $item.Verbs() | Where-Object { $_.Name -replace '&', '' -eq 'Restore' }
    if ($verb) {
        $verb.DoIt()
        Write-Output "      RESTORED via shell verb"
    }
    else {
        Write-Output "      no 'Restore' verb offered - restore this one by hand from the Recycle Bin"
    }
}

if ($found -eq 0) {
    Write-Output "None of the three files are in the Recycle Bin. They were deleted with -Force,"
    Write-Output "which can bypass the bin, and they are not tracked by git, so they are not recoverable."
}
