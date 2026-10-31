# Repo-root target for every product file in bow\src (leaf name -> repo-root path).
# make-diff.ps1, check-diff.ps1 and Build-Bow.ps1 all read this map, so a file in bow\src
# cannot be left out of bow.diff unnoticed.
$TargetMap = @{
    'BowShotTiming.cs'             = 'Assets/01_Game/05_Combat/Weapons_System/BowShotTiming.cs'
    'BowShotPending.cs'            = 'Assets/01_Game/05_Combat/Weapons_System/BowShotPending.cs'
    'WeaponSystem.BowTiming.cs'    = 'Assets/01_Game/05_Combat/Weapons_System/WeaponSystem.BowTiming.cs'
    'BowWeaponData.cs'             = 'Assets/01_Game/00_Framework/Data/Scripts/BowWeaponData.cs'
    'WeaponSystem.AttackFlow.cs'   = 'Assets/01_Game/05_Combat/Weapons_System/WeaponSystem.AttackFlow.cs'
    'WeaponSystem.cs'              = 'Assets/01_Game/05_Combat/Weapons_System/WeaponSystem.cs'
    'Projectile.cs'                = 'Assets/01_Game/05_Combat/Projectiles/Projectile.cs'
    'PlayerInputController.Bow.cs' = 'Assets/01_Game/02_World/Bootstrap/Input/PlayerInputController.Bow.cs'
}
