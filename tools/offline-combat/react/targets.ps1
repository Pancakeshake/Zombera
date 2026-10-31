# Repo-root target for every product file in react\src (leaf name -> repo-root path).
# make-diff.ps1, check-diff.ps1 and Build-React.ps1 all read this map, so a file in react\src
# cannot be left out of react.diff unnoticed.
$TargetMap = @{
    'ZombieAnimationController.CombatEvents.cs' = 'Assets/01_Game/00_Framework/AI/Scripts/ZombieAnimationController.CombatEvents.cs'
    'ZombieAnimationController.HitReaction.cs' = 'Assets/01_Game/00_Framework/AI/Scripts/ZombieAnimationController.HitReaction.cs'
    'PlayerAnimationController.CombatTriggers.cs' = 'Assets/01_Game/03_Characters/Animation/PlayerAnimationController.CombatTriggers.cs'
}
