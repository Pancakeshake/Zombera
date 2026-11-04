# Restore the melee P4 asset edits from A:\Zombera\artifacts\melee\backup and delete the five created
# MeleeWeaponData assets (+ .meta). Run AFTER `git apply -R p2`, `p1`, `p0-new`. Never touches scenes.
$ErrorActionPreference = 'Stop'
$live = 'A:\Zombera'
$backup = Join-Path $live 'artifacts\melee\backup'
$weapons = @('Katana', 'Fire_Axe', 'SledgeHammer', 'FryingPan', 'Pool_cue')

$pairs = @(
    @{ Source = 'Player_Default.controller'; Target = 'Assets\02_Shared\Animations\Players\Player_Default.controller' },
    @{ Source = 'CombatSwingCatalog.asset'; Target = 'Assets\01_Game\05_Combat\Resources\CombatSwingCatalog.asset' }
)
foreach ($weapon in $weapons) {
    $pairs += @{ Source = ($weapon + '_WeaponData.asset'); Target = ('Assets\01_Game\05_Combat\Weapons\Melee\' + $weapon + '\Data\' + $weapon + '_WeaponData.asset') }
}

foreach ($pair in $pairs) {
    $source = Join-Path $backup $pair.Source
    $target = Join-Path $live $pair.Target
    if (-not (Test-Path $source)) { throw "missing backup: $source" }
    if (-not $target.StartsWith($live, [System.StringComparison]::OrdinalIgnoreCase)) { throw "target escaped LIVE: $target" }
    Copy-Item -LiteralPath $source -Destination $target -Force
    Write-Host ("restored " + $pair.Target)
}

foreach ($weapon in $weapons) {
    foreach ($suffix in @('', '.meta')) {
        $path = Join-Path $live ('Assets\01_Game\05_Combat\Weapons\Melee\' + $weapon + '\Data\' + $weapon + '_MeleeWeaponData.asset' + $suffix)
        if (-not $path.StartsWith($live, [System.StringComparison]::OrdinalIgnoreCase)) { throw "path escaped LIVE: $path" }
        if (Test-Path $path) { Remove-Item -LiteralPath $path -Force; Write-Host ("deleted " + $path) }
    }
}
Write-Host 'ROLLBACK FILES DONE'
