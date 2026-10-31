# Repo-root target for every product file in f7\src (leaf name -> repo-root path).
# make-diff.ps1 and check-diff.ps1 both read this map, so a file in f7\src cannot be
# left out of f7.diff unnoticed.
$TargetMap = @{
    'CombatSwingCatalog.cs'                           = 'Assets/01_Game/05_Combat/Management/CombatSwingCatalog.cs'
    'CombatSwingCatalogAsset.cs'                      = 'Assets/01_Game/05_Combat/Management/CombatSwingCatalogAsset.cs'
    'CombatEncounterManager.Resolution.cs'            = 'Assets/01_Game/05_Combat/Management/CombatEncounterManager.Resolution.cs'
    'CombatSwingAnimator.cs'                          = 'Assets/01_Game/05_Combat/Visuals/CombatSwingAnimator.cs'
    'PlayerAnimationController.cs'                    = 'Assets/01_Game/03_Characters/Animation/PlayerAnimationController.cs'
    'PlayerAnimationController.CombatFacing.cs'       = 'Assets/01_Game/03_Characters/Animation/PlayerAnimationController.CombatFacing.cs'
    'PlayerAnimationController.CombatTriggers.cs'     = 'Assets/01_Game/03_Characters/Animation/PlayerAnimationController.CombatTriggers.cs'
    'PlayerAnimationController.Helpers.cs'            = 'Assets/01_Game/03_Characters/Animation/PlayerAnimationController.Helpers.cs'
    'PlayerAnimationController.Lifecycle.cs'          = 'Assets/01_Game/03_Characters/Animation/PlayerAnimationController.Lifecycle.cs'
    'PlayerAnimationController.CombatStateEyeFocus.cs' = 'Assets/01_Game/03_Characters/Animation/PlayerAnimationController.CombatStateEyeFocus.cs'
    'PlayerAnimationController.Variants.cs'           = 'Assets/01_Game/03_Characters/Animation/PlayerAnimationController.Variants.cs'
    'ZombieAnimationController.cs'                    = 'Assets/01_Game/00_Framework/AI/Scripts/ZombieAnimationController.cs'
    'ZombieAnimationController.CombatEvents.cs'       = 'Assets/01_Game/00_Framework/AI/Scripts/ZombieAnimationController.CombatEvents.cs'
}
