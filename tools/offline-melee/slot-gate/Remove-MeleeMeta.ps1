# Remove the Unity-generated .meta files for the sources p0-new/p1/p2 added, after `git apply -R`.
# Exact paths only; never touches tracked files. Missing paths are skipped.
$ErrorActionPreference = 'Stop'
$live = 'A:\Zombera'

$files = @(
    'Assets/01_Game/05_Combat/Core/Melee/IMeleeBlockState.cs',
    'Assets/01_Game/05_Combat/Core/Melee/MeleeAccuracyModel.cs',
    'Assets/01_Game/05_Combat/Core/Melee/MeleeClass.cs',
    'Assets/01_Game/05_Combat/Core/Melee/MeleeClassProfile.cs',
    'Assets/01_Game/05_Combat/Core/Melee/MeleeDamageModel.cs',
    'Assets/01_Game/05_Combat/Core/Melee/MeleeDefenseRules.cs',
    'Assets/01_Game/05_Combat/Core/Melee/MeleeStrengthModel.cs',
    'Assets/01_Game/05_Combat/Core/Melee/MeleeTakedownModel.cs',
    'Assets/01_Game/05_Combat/Core/Melee/MeleeXpAwards.cs',
    'Assets/01_Game/05_Combat/Core/Melee/MeleeWeaponDefaults.cs',
    'Assets/01_Game/00_Framework/Core/Skills/SkillXpCost.cs',
    'Assets/01_Game/00_Framework/Core/Skills/TargetXpFalloff.cs',
    'Assets/01_Game/00_Framework/Core/Skills/SkillProgressionCurve.cs',
    'Assets/01_Game/00_Framework/Core/Random/IRandomSource.cs',
    'Assets/01_Game/00_Framework/Core/Random/SystemRandomSource.cs',
    'Assets/01_Game/00_Framework/Data/Scripts/MeleeWeaponData.cs',
    'Assets/01_Game/05_Combat/Management/CombatSwingCatalog.Melee.cs',
    'Assets/01_Game/05_Combat/Management/CombatSwingProfile.cs',
    'Assets/01_Game/03_Characters/Stats/UnitStats.Melee.cs',
    'Assets/01_Game/05_Combat/Core/UnitKnockout.cs',
    'Assets/01_Game/05_Combat/Management/CombatEncounterManager.Melee.cs',
    'Assets/01_Game/05_Combat/Management/CombatEncounterManager.Takedown.cs'
)
foreach ($file in $files) {
    $meta = Join-Path $live ($file.Replace('/', '\') + '.meta')
    if ($meta.StartsWith($live, [System.StringComparison]::OrdinalIgnoreCase) -and (Test-Path $meta)) {
        Remove-Item -LiteralPath $meta -Force
        Write-Host ("deleted " + $meta)
    }
}

$folders = @(
    'Assets\01_Game\05_Combat\Core\Melee',
    'Assets\01_Game\00_Framework\Core\Skills',
    'Assets\01_Game\00_Framework\Core\Random'
)
foreach ($folder in $folders) {
    $dir = Join-Path $live $folder
    if ((Test-Path $dir) -and @(Get-ChildItem $dir -Force).Count -eq 0) {
        Remove-Item -LiteralPath $dir -Force
        Write-Host ("removed empty " + $dir)
    }
    $folderMeta = $dir + '.meta'
    if (Test-Path $folderMeta) { Remove-Item -LiteralPath $folderMeta -Force; Write-Host ("deleted " + $folderMeta) }
}
Write-Host 'META CLEANUP DONE'
