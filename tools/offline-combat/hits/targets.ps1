# Repo-root target for every product file in hits\src (leaf name -> repo-root path).
# make-diff.ps1, check-diff.ps1 and Build-Hits.ps1 all read this map, so a file in hits\src
# cannot be left out of hits.diff unnoticed.
$TargetMap = @{
    'CombatEncounterManager.cs'            = 'Assets/01_Game/05_Combat/Management/CombatEncounterManager.cs'
    'CombatEncounterManager.Resolution.cs' = 'Assets/01_Game/05_Combat/Management/CombatEncounterManager.Resolution.cs'
    'CombatEncounterManager.Swing.cs'      = 'Assets/01_Game/05_Combat/Management/CombatEncounterManager.Swing.cs'
    'CombatSwingCatalog.cs'                = 'Assets/01_Game/05_Combat/Management/CombatSwingCatalog.cs'
    'CombatSwingProfile.cs'                = 'Assets/01_Game/05_Combat/Management/CombatSwingProfile.cs'
    'CombatAttackPresentationRegistry.cs'  = 'Assets/01_Game/05_Combat/Visuals/CombatAttackPresentationRegistry.cs'
    'CombatSwingCatalog.asset'             = 'Assets/01_Game/05_Combat/Resources/CombatSwingCatalog.asset'
}
